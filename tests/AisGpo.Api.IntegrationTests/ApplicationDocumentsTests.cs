
using System.Net;
using System.Text.Json;
using AisGpo.Api.Data;
using AisGpo.Api.Domain;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Microsoft.EntityFrameworkCore;

namespace AisGpo.Api.IntegrationTests;

/// <summary>
/// Интеграционные тесты формирования
/// и скачивания заявлений студентов.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public sealed class ApplicationDocumentsTests(
    IntegrationTestFactory factory)
{
    private const string DocxContentType =
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    /// <summary>
    /// Студент получает заполненный документ
    /// на основании собственной заявки.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Download_OwnApplication_ReturnsDocx(
        bool exclusion)
    {
        var data = await CreateTestDataAsync(exclusion);

        using var client =
            factory.CreateAuthenticatedClient(
                data.StudentId,
                UserRole.STUDENT);

        using var response = await client.GetAsync(
            GetEndpoint(exclusion, data.RequestId));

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

        var fileName =
            disposition.FileNameStar ??
            disposition.FileName ??
            string.Empty;

        Assert.EndsWith(
            ".docx",
            fileName.Trim('"'));

        // Документ содержит персональные данные
        // и не должен кешироваться.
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

        // Проверяем реальные данные из PostgreSQL.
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
            "ProjectCode",
            data.ProjectCode);

        AssertField(
            body,
            "Department",
            "КСУП");

        AssertField(
            body,
            "SupervisorFullName.1",
            "Петров Пётр Петрович");

        AssertField(
            body,
            "ProjectName.1",
            "Разработка информационной системы");

        // Проверяем, что возвращён нужный вид заявления.
        var staticText = string.Concat(
            body.Descendants<Text>()
                .Where(x =>
                    !x.Ancestors<SdtRun>().Any())
                .Select(x => x.Text));

        if (exclusion)
        {
            Assert.Contains(
                "Прошу исключить",
                staticText);
        }
        else
        {
            Assert.Contains(
                "Прошу зачислить",
                staticText);
        }
    }

    /// <summary>
    /// Проверяет сохранение длинных значений
    /// при формировании заявления.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Download_LongValues_PreservesText(
        bool exclusion)
    {
        var data = await CreateTestDataAsync(exclusion);

        const string fullName =
            "Александров-Константинопольский Александр Александрович";

        const string projectName =
            "Разработка автоматизированной информационной системы " +
            "управления групповой проектной деятельностью студентов " +
            "с интеграцией сервисов образовательной организации " +
            "и инструментов анализа результатов обучения";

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

            var project = await db.Projects
                .SingleAsync(x => x.Code == data.ProjectCode);

            project.Name = projectName;

            await db.SaveChangesAsync();
        }

        using var client =
            factory.CreateAuthenticatedClient(
                data.StudentId,
                UserRole.STUDENT);

        using var response = await client.GetAsync(
            GetEndpoint(exclusion, data.RequestId));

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

        Assert.Equal(
            fullName,
            ReadLines("StudentFullName", 2));

        Assert.Equal(
            projectName,
            ReadLines("ProjectName", 3));

        var previewDirectory =
            Environment.GetEnvironmentVariable(
                "AIS_GPO_DOCX_PREVIEW_DIR");

        if (!string.IsNullOrWhiteSpace(previewDirectory))
        {
            Directory.CreateDirectory(previewDirectory);

            var fileName = exclusion
                ? "Long_Exclusion.docx"
                : "Long_Participation.docx";

            File.WriteAllBytes(
                Path.Combine(previewDirectory, fileName),
                content);
        }

        string ReadLines(string prefix, int count)
        {
            var lines = new List<string>();

            for (var i = 1; i <= count; i++)
            {
                var tag = $"{prefix}.{i}";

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

            return string.Join(" ", lines);
        }
    }

    /// <summary>
    /// Студент не может скачать чужое заявление.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Download_ForeignApplication_ReturnsForbidden(
        bool exclusion)
    {
        var data = await CreateTestDataAsync(exclusion);

        using var client =
            factory.CreateAuthenticatedClient(
                data.OtherStudentId,
                UserRole.STUDENT);

        using var response = await client.GetAsync(
            GetEndpoint(exclusion, data.RequestId));

        Assert.Equal(
            HttpStatusCode.Forbidden,
            response.StatusCode);

        await AssertErrorCodeAsync(
            response,
            exclusion
                ? "LEAVE_REQUEST_ACCESS_DENIED"
                : "APPLICATION_ACCESS_DENIED");
    }

    /// <summary>
    /// Неавторизованный пользователь
    /// не может скачать заявление.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Download_WithoutToken_ReturnsUnauthorized(
        bool exclusion)
    {
        var data = await CreateTestDataAsync(exclusion);

        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            GetEndpoint(exclusion, data.RequestId));

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    /// <summary>
    /// Скачивание студенческих заявлений
    /// через данный API доступно только студентам.
    /// </summary>
    [Theory]
    [InlineData(false, UserRole.ADMIN)]
    [InlineData(false, UserRole.TEACHER)]
    [InlineData(true, UserRole.ADMIN)]
    [InlineData(true, UserRole.TEACHER)]
    public async Task Download_WrongRole_ReturnsForbidden(
        bool exclusion,
        UserRole role)
    {
        var data = await CreateTestDataAsync(exclusion);

        var userId = role == UserRole.ADMIN
            ? data.AdminId
            : data.TeacherId;

        using var client =
            factory.CreateAuthenticatedClient(
                userId,
                role);

        using var response = await client.GetAsync(
            GetEndpoint(exclusion, data.RequestId));

        Assert.Equal(
            HttpStatusCode.Forbidden,
            response.StatusCode);
    }

    /// <summary>
    /// Для несуществующей заявки
    /// возвращается ошибка 404.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Download_MissingApplication_ReturnsNotFound(
        bool exclusion)
    {
        var data = await CreateTestDataAsync(exclusion);

        using var client =
            factory.CreateAuthenticatedClient(
                data.StudentId,
                UserRole.STUDENT);

        using var response = await client.GetAsync(
            GetEndpoint(exclusion, long.MaxValue));

        Assert.Equal(
            HttpStatusCode.NotFound,
            response.StatusCode);

        await AssertErrorCodeAsync(
            response,
            exclusion
                ? "LEAVE_REQUEST_NOT_FOUND"
                : "APPLICATION_NOT_FOUND");
    }

    /// <summary>
    /// Формирует адрес скачивания
    /// в зависимости от вида заявления.
    /// </summary>
    private static string GetEndpoint(
        bool exclusion,
        long requestId)
    {
        return exclusion
            ? $"/api/v1/me/project/leave-requests/{requestId}/document"
            : $"/api/v1/applications/{requestId}/document";
    }

    /// <summary>
    /// Проверяет содержимое всех полей
    /// документа с указанным тегом.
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

            Assert.Equal(expectedValue, value);
        });
    }

    /// <summary>
    /// Проверяет код ошибки стандартного
    /// ответа информационной системы.
    /// </summary>
    private static async Task AssertErrorCodeAsync(
        HttpResponseMessage response,
        string expectedCode)
    {
        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            expectedCode,
            json.RootElement
                .GetProperty("code")
                .GetString());
    }

    /// <summary>
    /// Создаёт изолированный набор тестовых данных
    /// в PostgreSQL.
    /// </summary>
    private async Task<TestData> CreateTestDataAsync(
        bool exclusion)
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

        var teacher = CreateUser(
            UserRole.TEACHER,
            "Петров",
            "Пётр",
            "Петрович");

        var student = CreateUser(
            UserRole.STUDENT,
            "Иванов",
            "Иван",
            "Иванович");

        var otherStudent = CreateUser(
            UserRole.STUDENT,
            "Сидоров",
            "Алексей");

        db.Users.AddRange(
            admin,
            teacher,
            student,
            otherStudent);

        await db.SaveChangesAsync();

        var profile = new StudentProfile
        {
            UserId = student.Id,
            GroupNumber = "573",
            CreatedAt = now,
            UpdatedAt = now
        };

        db.StudentProfiles.Add(profile);

        var project = new Project
        {
            Code = $"GPO-{Guid.NewGuid():N}"[..12],
            Name = "Разработка информационной системы",
            Department = "КСУП",
            SupervisorId = teacher.Id,
            CreatedById = admin.Id,
            Status = exclusion
                ? ProjectStatus.IN_PROGRESS
                : ProjectStatus.OPEN,
            TotalPlaces = 10,
            CreatedAt = now,
            UpdatedAt = now
        };

        db.Projects.Add(project);

        await db.SaveChangesAsync();

        long requestId;

        if (exclusion)
        {
            var membership = new ProjectMembership
            {
                StudentId = student.Id,
                ProjectId = project.Id,
                Status = MembershipStatus.ACTIVE,
                JoinedAt = now
            };

            var request = new ProjectLeaveRequest
            {
                StudentId = student.Id,
                ProjectId = project.Id,
                Status = LeaveRequestStatus.CREATED,
                Reason = "Тестовая причина",
                CreatedAt = now
            };

            db.ProjectMemberships.Add(membership);
            db.ProjectLeaveRequests.Add(request);

            await db.SaveChangesAsync();

            requestId = request.Id;
        }
        else
        {
            var application = new ParticipationApplication
            {
                StudentId = student.Id,
                ProjectId = project.Id,
                Status = ApplicationStatus.CREATED,
                CreatedAt = now
            };

            db.ParticipationApplications.Add(application);

            await db.SaveChangesAsync();

            requestId = application.Id;
        }

        return new TestData(
            admin.Id,
            teacher.Id,
            student.Id,
            otherStudent.Id,
            requestId,
            project.Code!);
    }

    /// <summary>
    /// Создаёт тестового пользователя
    /// с уникальным адресом электронной почты.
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
    /// Идентификаторы созданных тестовых сущностей.
    /// </summary>
    private sealed record TestData(
        long AdminId,
        long TeacherId,
        long StudentId,
        long OtherStudentId,
        long RequestId,
        string ProjectCode);
}
