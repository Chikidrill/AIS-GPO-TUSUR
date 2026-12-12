
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AisGpo.Api.Data;
using AisGpo.Api.Domain;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AisGpo.Api.IntegrationTests;

/// <summary>
/// Интеграционные тесты формирования
/// заявления о переводе между проектами.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public sealed class TransferDocumentTests(
    IntegrationTestFactory factory)
{
    private const string Endpoint =
        "/api/v1/me/project/transfer-document";

    private const string DocxContentType =
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    private const string ValidReason =
        "Изменение направления проектной деятельности";

    /// <summary>
    /// Проверяет генерацию документа и сохранение
    /// текущего состояния участия студента.
    /// </summary>
    [Theory]
    [InlineData(ProjectStatus.OPEN)]
    [InlineData(ProjectStatus.IN_PROGRESS)]
    public async Task Download_ValidRequest_ReturnsDocx(
        ProjectStatus targetStatus)
    {
        var data = await CreateTestDataAsync(
            targetStatus: targetStatus);

        using var client =
            factory.CreateAuthenticatedClient(
                data.StudentId,
                UserRole.STUDENT);

        using var response = await client.PostAsJsonAsync(
            Endpoint,
            new
            {
                targetProjectId = data.TargetProjectId,
                reason = ValidReason
            });

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        Assert.Equal(
            DocxContentType,
            response.Content.Headers.ContentType?.MediaType);

        var disposition =
            response.Content.Headers.ContentDisposition;

        Assert.NotNull(disposition);

        Assert.Equal(
            "attachment",
            disposition.DispositionType);

        Assert.EndsWith(
            ".docx",
            (disposition.FileNameStar ??
             disposition.FileName ??
             string.Empty).Trim('"'));

        Assert.True(
            response.Headers.CacheControl?.NoStore == true);

        var content =
            await response.Content.ReadAsByteArrayAsync();

        Assert.NotEmpty(content);

        using var stream = new MemoryStream(content);

        using var document =
            WordprocessingDocument.Open(stream, false);

        var body = document.MainDocumentPart!
            .Document!
            .Body!;

        AssertField(
            body,
            "StudentFullName.1",
            "Иванов Иван Иванович");

        AssertField(
            body,
            "StudentFullName.2",
            string.Empty);

        AssertField(
            body,
            "GroupNumber",
            "573");

        AssertField(
            body,
            "SourceDepartment",
            "АСУ");

        AssertField(
            body,
            "TargetDepartment",
            "КСУП");

        AssertField(
            body,
            "SourceSupervisorFullName",
            "Петров Пётр Петрович");

        AssertField(
            body,
            "TargetSupervisorFullName",
            "Сидоров Алексей Сергеевич");

        AssertLines(
            body,
            "SourceProject",
            2,
            $"{data.SourceProjectCode} " +
            "Разработка информационной системы ГПО");

        AssertLines(
            body,
            "TargetProject",
            2,
            $"{data.TargetProjectCode} " +
            "Разработка веб-приложения для ГПО");

        AssertLines(
            body,
            "Reason",
            2,
            ValidReason);

        var staticText = string.Concat(
            body.Descendants<Text>()
                .Where(x =>
                    !x.Ancestors<SdtRun>().Any())
                .Select(x => x.Text));

        Assert.Contains(
            "Прошу перевести",
            staticText);

        // Генерация документа не должна
        // фактически переводить студента.
        await AssertMembershipUnchangedAsync(data);
    }

    /// <summary>
    /// Студент должен иметь активное участие
    /// в исходном проекте.
    /// </summary>
    [Fact]
    public async Task Download_WithoutMembership_ReturnsConflict()
    {
        var data = await CreateTestDataAsync(
            hasMembership: false);

        await AssertRequestErrorAsync(
            data,
            data.TargetProjectId,
            ValidReason,
            HttpStatusCode.Conflict,
            "ACTIVE_MEMBERSHIP_REQUIRED");
    }

    /// <summary>
    /// Нельзя формировать заявление
    /// о переводе в текущий проект.
    /// </summary>
    [Fact]
    public async Task Download_SameProject_ReturnsBadRequest()
    {
        var data = await CreateTestDataAsync();

        await AssertRequestErrorAsync(
            data,
            data.SourceProjectId,
            ValidReason,
            HttpStatusCode.BadRequest,
            "SAME_TRANSFER_PROJECT");
    }

    /// <summary>
    /// Целевой проект должен существовать.
    /// </summary>
    [Fact]
    public async Task Download_MissingProject_ReturnsNotFound()
    {
        var data = await CreateTestDataAsync();

        await AssertRequestErrorAsync(
            data,
            long.MaxValue,
            ValidReason,
            HttpStatusCode.NotFound,
            "TARGET_PROJECT_NOT_FOUND");
    }

    /// <summary>
    /// Недоступные проекты нельзя выбирать
    /// для формирования заявления.
    /// </summary>
    [Theory]
    [InlineData(ProjectStatus.DRAFT)]
    [InlineData(ProjectStatus.COMPLETED)]
    [InlineData(ProjectStatus.ARCHIVED)]
    public async Task Download_UnavailableProject_ReturnsNotFound(
        ProjectStatus targetStatus)
    {
        var data = await CreateTestDataAsync(
            targetStatus: targetStatus);

        await AssertRequestErrorAsync(
            data,
            data.TargetProjectId,
            ValidReason,
            HttpStatusCode.NotFound,
            "TARGET_PROJECT_NOT_FOUND");
    }

    /// <summary>
    /// Причина перевода обязательна.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\r\n ")]
    public async Task Download_EmptyReason_ReturnsBadRequest(
        string? reason)
    {
        var data = await CreateTestDataAsync();

        await AssertRequestErrorAsync(
            data,
            data.TargetProjectId,
            reason,
            HttpStatusCode.BadRequest,
            "TRANSFER_REASON_REQUIRED");
    }

    /// <summary>
    /// Причина перевода ограничена 300 символами.
    /// </summary>
    [Fact]
    public async Task Download_LongReason_ReturnsBadRequest()
    {
        var data = await CreateTestDataAsync();

        await AssertRequestErrorAsync(
            data,
            data.TargetProjectId,
            new string('А', 301),
            HttpStatusCode.BadRequest,
            "TRANSFER_REASON_TOO_LONG");
    }

    /// <summary>
    /// Идентификатор проекта должен быть положительным.
    /// </summary>
    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public async Task Download_InvalidProjectId_ReturnsBadRequest(
        long targetProjectId)
    {
        var data = await CreateTestDataAsync();

        await AssertRequestErrorAsync(
            data,
            targetProjectId,
            ValidReason,
            HttpStatusCode.BadRequest,
            "INVALID_TARGET_PROJECT_ID");
    }

    /// <summary>
    /// Запрос без JWT-токена запрещён.
    /// </summary>
    [Fact]
    public async Task Download_WithoutToken_ReturnsUnauthorized()
    {
        var data = await CreateTestDataAsync();

        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            Endpoint,
            new
            {
                targetProjectId = data.TargetProjectId,
                reason = ValidReason
            });

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    /// <summary>
    /// Формировать заявление может только студент.
    /// </summary>
    [Theory]
    [InlineData(UserRole.ADMIN)]
    [InlineData(UserRole.TEACHER)]
    public async Task Download_WrongRole_ReturnsForbidden(
        UserRole role)
    {
        var data = await CreateTestDataAsync();

        var userId = role == UserRole.ADMIN
            ? data.AdminId
            : data.TeacherId;

        using var client =
            factory.CreateAuthenticatedClient(
                userId,
                role);

        using var response = await client.PostAsJsonAsync(
            Endpoint,
            new
            {
                targetProjectId = data.TargetProjectId,
                reason = ValidReason
            });

        Assert.Equal(
            HttpStatusCode.Forbidden,
            response.StatusCode);
    }

    /// <summary>
    /// Проверяет HTTP-статус и код ошибки API.
    /// </summary>
    private async Task AssertRequestErrorAsync(
        TestData data,
        long targetProjectId,
        string? reason,
        HttpStatusCode expectedStatus,
        string expectedCode)
    {
        using var client =
            factory.CreateAuthenticatedClient(
                data.StudentId,
                UserRole.STUDENT);

        using var response = await client.PostAsJsonAsync(
            Endpoint,
            new
            {
                targetProjectId,
                reason
            });

        Assert.Equal(
            expectedStatus,
            response.StatusCode);

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            expectedCode,
            json.RootElement
                .GetProperty("code")
                .GetString());
    }

    /// <summary>
    /// Проверяет все поля с указанным тегом.
    /// </summary>
    private static void AssertField(
        Body body,
        string tag,
        string expectedValue)
    {
        var controls = body
            .Descendants<SdtRun>()
            .Where(x =>
                x.SdtProperties?
                    .GetFirstChild<Tag>()?
                    .Val?
                    .Value == tag)
            .ToList();

        Assert.NotEmpty(controls);

        Assert.All(controls, control =>
        {
            var value = string.Concat(
                control.Descendants<Text>()
                    .Select(x => x.Text));

            Assert.Equal(
                expectedValue,
                value);
        });
    }

    /// <summary>
    /// Проверяет текст, распределённый
    /// между несколькими строками шаблона.
    /// </summary>
    private static void AssertLines(
        Body body,
        string tagPrefix,
        int lineCount,
        string expectedValue)
    {
        var lines = new List<string>();

        for (var i = 1; i <= lineCount; i++)
        {
            var tag = $"{tagPrefix}.{i}";

            var control = Assert.Single(
                body.Descendants<SdtRun>(),
                x => x.SdtProperties?
                    .GetFirstChild<Tag>()?
                    .Val?
                    .Value == tag);

            var value = string.Concat(
                control.Descendants<Text>()
                    .Select(x => x.Text));

            if (!string.IsNullOrWhiteSpace(value))
            {
                lines.Add(value);
            }
        }

        Assert.Equal(
            expectedValue,
            string.Join(" ", lines));
    }

    /// <summary>
    /// Проверяет, что после генерации заявления
    /// студент остаётся участником исходного проекта,
    /// а новые заявки не создаются.
    /// </summary>
    private async Task AssertMembershipUnchangedAsync(
        TestData data)
    {
        await using var scope =
            factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var memberships =
            await db.ProjectMemberships
                .AsNoTracking()
                .Where(x =>
                    x.StudentId == data.StudentId)
                .ToListAsync();

        var membership = Assert.Single(memberships);

        Assert.Equal(
            data.SourceProjectId,
            membership.ProjectId);

        Assert.Equal(
            MembershipStatus.ACTIVE,
            membership.Status);

        Assert.False(
            await db.ParticipationApplications
                .AnyAsync(x =>
                    x.StudentId == data.StudentId));

        Assert.False(
            await db.ProjectLeaveRequests
                .AnyAsync(x =>
                    x.StudentId == data.StudentId));
    }

    /// <summary>
    /// Создаёт независимый набор тестовых данных.
    /// </summary>
    private async Task<TestData> CreateTestDataAsync(
        bool hasMembership = true,
        ProjectStatus targetStatus = ProjectStatus.OPEN)
    {
        await using var scope =
            factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var now = DateTimeOffset.UtcNow;

        var admin = CreateUser(
            UserRole.ADMIN,
            "Администратор",
            "Тестовый");

        var student = CreateUser(
            UserRole.STUDENT,
            "Иванов",
            "Иван",
            "Иванович");

        var sourceSupervisor = CreateUser(
            UserRole.TEACHER,
            "Петров",
            "Пётр",
            "Петрович");

        var targetSupervisor = CreateUser(
            UserRole.TEACHER,
            "Сидоров",
            "Алексей",
            "Сергеевич");

        db.Users.AddRange(
            admin,
            student,
            sourceSupervisor,
            targetSupervisor);

        await db.SaveChangesAsync();

        db.StudentProfiles.Add(new StudentProfile
        {
            UserId = student.Id,
            GroupNumber = "573",
            CreatedAt = now,
            UpdatedAt = now
        });

        var sourceProject = new Project
        {
            Code = $"GPO-{Guid.NewGuid():N}"[..12],
            Name = "Разработка информационной системы ГПО",
            Department = "АСУ",
            SupervisorId = sourceSupervisor.Id,
            CreatedById = admin.Id,
            Status = ProjectStatus.IN_PROGRESS,
            TotalPlaces = 10,
            CreatedAt = now,
            UpdatedAt = now
        };

        var targetProject = new Project
        {
            Code = $"GPO-{Guid.NewGuid():N}"[..12],
            Name = "Разработка веб-приложения для ГПО",
            Department = "КСУП",
            SupervisorId = targetSupervisor.Id,
            CreatedById = admin.Id,
            Status = targetStatus,
            TotalPlaces = 10,
            CreatedAt = now,
            UpdatedAt = now
        };

        db.Projects.AddRange(
            sourceProject,
            targetProject);

        await db.SaveChangesAsync();

        if (hasMembership)
        {
            db.ProjectMemberships.Add(
                new ProjectMembership
                {
                    StudentId = student.Id,
                    ProjectId = sourceProject.Id,
                    Status = MembershipStatus.ACTIVE,
                    JoinedAt = now
                });

            await db.SaveChangesAsync();
        }

        return new TestData(
            admin.Id,
            student.Id,
            sourceSupervisor.Id,
            sourceProject.Id,
            targetProject.Id,
            sourceProject.Code!,
            targetProject.Code!);
    }

    /// <summary>
    /// Создаёт пользователя с уникальным email.
    /// </summary>
    private static User CreateUser(
        UserRole role,
        string lastName,
        string firstName,
        string? middleName = null)
    {
        var now = DateTimeOffset.UtcNow;

        return new User
        {
            Email = $"{Guid.NewGuid():N}@tests.local",
            PasswordHash = "not-used",
            FirstName = firstName,
            LastName = lastName,
            MiddleName = middleName,
            Role = role,
            CreatedAt = now,
            UpdatedAt = now
        };
    }


    /// <summary>
    /// Проверяет сохранение длинных названий проектов,
    /// ФИО студента и причины перевода.
    /// </summary>
    [Fact]
    public async Task Download_LongValues_PreservesText()
    {
        var data = await CreateTestDataAsync();

        const string fullName =
            "Александров-Константинопольский Александр Александрович";

        const string sourceName =
            "Разработка автоматизированной информационной системы " +
            "управления групповой проектной деятельностью студентов " +
            "в образовательной организации";

        const string targetName =
            "Разработка программного комплекса для анализа " +
            "результатов проектной деятельности обучающихся " +
            "и автоматизации взаимодействия участников " +
            "образовательного процесса";

        const string reason =
            "Необходимость изменения направления проектной " +
            "деятельности в связи с изменением профессиональных " +
            "интересов, получением новых компетенций в области " +
            "разработки программного обеспечения и желанием " +
            "продолжить обучение в рамках другого проекта " +
            "группового проектного обучения.";

        await using (var scope =
            factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            var student = await db.Users
                .SingleAsync(x => x.Id == data.StudentId);

            student.LastName =
                "Александров-Константинопольский";

            student.FirstName = "Александр";
            student.MiddleName = "Александрович";

            var sourceProject = await db.Projects
                .SingleAsync(
                    x => x.Id == data.SourceProjectId);

            var targetProject = await db.Projects
                .SingleAsync(
                    x => x.Id == data.TargetProjectId);

            sourceProject.Name = sourceName;
            targetProject.Name = targetName;

            await db.SaveChangesAsync();
        }

        using var client =
            factory.CreateAuthenticatedClient(
                data.StudentId,
                UserRole.STUDENT);

        using var response = await client.PostAsJsonAsync(
            Endpoint,
            new
            {
                targetProjectId = data.TargetProjectId,
                reason
            });

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        var content =
            await response.Content.ReadAsByteArrayAsync();

        using var stream = new MemoryStream(content);

        using var document =
            WordprocessingDocument.Open(stream, false);

        var body = document.MainDocumentPart!
            .Document!
            .Body!;

        AssertLines(
            body,
            "StudentFullName",
            2,
            fullName);

        AssertLines(
            body,
            "SourceProject",
            2,
            $"{data.SourceProjectCode} {sourceName}");

        AssertLines(
            body,
            "TargetProject",
            2,
            $"{data.TargetProjectCode} {targetName}");

        AssertLines(
            body,
            "Reason",
            2,
            reason);

        await AssertMembershipUnchangedAsync(data);

        var previewDirectory =
            Environment.GetEnvironmentVariable(
                "AIS_GPO_DOCX_PREVIEW_DIR");

        if (!string.IsNullOrWhiteSpace(previewDirectory))
        {
            Directory.CreateDirectory(previewDirectory);

            File.WriteAllBytes(
                Path.Combine(
                    previewDirectory,
                    "Long_Transfer.docx"),
                content);
        }
    }


    private sealed record TestData(
        long AdminId,
        long StudentId,
        long TeacherId,
        long SourceProjectId,
        long TargetProjectId,
        string SourceProjectCode,
        string TargetProjectCode);
}
