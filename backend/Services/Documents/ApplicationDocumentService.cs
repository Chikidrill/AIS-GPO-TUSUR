
using AisGpo.Api.Common;
using AisGpo.Api.Data;
using AisGpo.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AisGpo.Api.Services.Documents;

/// <summary>
/// —ервис формировани€ за€влений студентов
/// на основе данных информационной системы.
/// </summary>
public sealed class ApplicationDocumentService(
    AppDbContext db,
    DocxTemplateService templateService)
{
    private static readonly string TemplatesDirectory =
        Path.Combine(
            AppContext.BaseDirectory,
            "Templates",
            "Applications");

    /// <summary>
    /// ‘ормирует за€вление о вступлении в √ѕќ
    /// на основе существующей за€вки студента.
    /// </summary>
    public async Task<byte[]> GenerateParticipationAsync(
        long applicationId,
        long studentId,
        CancellationToken ct)
    {
        var application =
            await db.ParticipationApplications
                .AsNoTracking()
                .Include(x => x.Student)
                .Include(x => x.Project)
                    .ThenInclude(x => x.Supervisor)
                .SingleOrDefaultAsync(
                    x => x.Id == applicationId,
                    ct)
            ?? throw new ApiException(
                StatusCodes.Status404NotFound,
                "APPLICATION_NOT_FOUND",
                "Participation application not found.");

        if (application.StudentId != studentId)
        {
            throw new ApiException(
                StatusCodes.Status403Forbidden,
                "APPLICATION_ACCESS_DENIED",
                "Student can only generate their own application.");
        }

        return await GenerateAsync(
            "Participation.docx",
            application.Student,
            application.Project,
            ct);
    }

    /// <summary>
    /// ‘ормирует за€вление об исключении
    /// из проектной группы на основе за€вки на выход.
    /// </summary>
    public async Task<byte[]> GenerateExclusionAsync(
        long requestId,
        long studentId,
        CancellationToken ct)
    {
        var request =
            await db.ProjectLeaveRequests
                .AsNoTracking()
                .Include(x => x.Student)
                .Include(x => x.Project)
                    .ThenInclude(x => x.Supervisor)
                .SingleOrDefaultAsync(
                    x => x.Id == requestId,
                    ct)
            ?? throw new ApiException(
                StatusCodes.Status404NotFound,
                "LEAVE_REQUEST_NOT_FOUND",
                "Project leave request not found.");

        if (request.StudentId != studentId)
        {
            throw new ApiException(
                StatusCodes.Status403Forbidden,
                "LEAVE_REQUEST_ACCESS_DENIED",
                "Student can only generate their own leave request.");
        }

        return await GenerateAsync(
            "Exclusion.docx",
            request.Student,
            request.Project,
            ct);
    }

    /// <summary>
    /// ‘ормирует за€вление о переводе студента
    /// из текущей проектной группы в другую.
    ///
    /// ‘ормирование документа не измен€ет
    /// состав участников проектов.
    /// </summary>
    public async Task<byte[]> GenerateTransferAsync(
        long studentId,
        long targetProjectId,
        string? reason,
        CancellationToken ct)
    {
        var normalizedReason = NormalizeText(reason);

        if (normalizedReason is null)
        {
            throw new ApiException(
                StatusCodes.Status400BadRequest,
                "TRANSFER_REASON_REQUIRED",
                "Transfer reason is required.");
        }

        if (normalizedReason.Length > 300)
        {
            throw new ApiException(
                StatusCodes.Status400BadRequest,
                "TRANSFER_REASON_TOO_LONG",
                "Transfer reason must not exceed 300 characters.");
        }

        // ѕолучаем данные текущего студента.
        var student = await db.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == studentId &&
                     x.Role == UserRole.STUDENT,
                ct)
            ?? throw new ApiException(
                StatusCodes.Status404NotFound,
                "STUDENT_NOT_FOUND",
                "Student not found.");

        // ќпредел€ем текущий проект студента
        // по активному участию в проектной группе.
        var sourceProjectId =
            await db.ProjectMemberships
                .AsNoTracking()
                .Where(x =>
                    x.StudentId == studentId &&
                    x.Status == MembershipStatus.ACTIVE)
                .Select(x => (long?)x.ProjectId)
                .SingleOrDefaultAsync(ct);

        if (sourceProjectId is null)
        {
            throw new ApiException(
                StatusCodes.Status409Conflict,
                "ACTIVE_MEMBERSHIP_REQUIRED",
                "Student must be an active project participant.");
        }

        // ѕеревод в собственный проект
        // не имеет смысла.
        if (sourceProjectId.Value == targetProjectId)
        {
            throw new ApiException(
                StatusCodes.Status400BadRequest,
                "SAME_TRANSFER_PROJECT",
                "Source and target projects must be different.");
        }

        var sourceProject = await db.Projects
            .AsNoTracking()
            .Include(x => x.Supervisor)
            .SingleOrDefaultAsync(
                x => x.Id == sourceProjectId.Value,
                ct)
            ?? throw new ApiException(
                StatusCodes.Status404NotFound,
                "SOURCE_PROJECT_NOT_FOUND",
                "Source project not found.");

        // ÷елевой проект должен быть доступен
        // студенту в каталоге проектов.
        var targetProject = await db.Projects
            .AsNoTracking()
            .Include(x => x.Supervisor)
            .SingleOrDefaultAsync(
                x => x.Id == targetProjectId &&
                     (x.Status == ProjectStatus.OPEN ||
                      x.Status == ProjectStatus.IN_PROGRESS),
                ct)
            ?? throw new ApiException(
                StatusCodes.Status404NotFound,
                "TARGET_PROJECT_NOT_FOUND",
                "Target project is not available.");

        var groupNumber = await db.StudentProfiles
            .AsNoTracking()
            .Where(x => x.UserId == studentId)
            .Select(x => x.GroupNumber)
            .SingleOrDefaultAsync(ct);

        // ѕодготавливаем значени€ полей
        // шаблона за€влени€ о переводе.
        var values = new Dictionary<string, string?>
        {
            ["SourceDepartment"] =
                NormalizeText(sourceProject.Department),

            ["TargetDepartment"] =
                NormalizeText(targetProject.Department),

            ["GroupNumber"] =
                NormalizeText(groupNumber),

            ["SourceSupervisorFullName"] =
                NormalizeText(
                    sourceProject.Supervisor?.FullName),

            ["TargetSupervisorFullName"] =
                NormalizeText(
                    targetProject.Supervisor?.FullName)
        };

        FillLines(
            values,
            "StudentFullName",
            student.FullName,
            2,
            35);

        FillLines(
            values,
            "SourceProject",
            $"{sourceProject.Code} {sourceProject.Name}",
            2,
            30);

        FillLines(
            values,
            "TargetProject",
            $"{targetProject.Code} {targetProject.Name}",
            2,
            45);

        FillLines(
            values,
            "Reason",
            normalizedReason,
            2,
            45);

        var templatePath = Path.Combine(
            TemplatesDirectory,
            "Transfer.docx");

        ct.ThrowIfCancellationRequested();

        return templateService.Generate(
            templatePath,
            values);
    }

    /// <summary>
    /// ѕолучает дополнительные сведени€ о студенте,
    /// подготавливает значени€ полей и формирует документ.
    /// </summary>
    private async Task<byte[]> GenerateAsync(
        string templateName,
        User student,
        Project project,
        CancellationToken ct)
    {
        var groupNumber = await db.StudentProfiles
            .AsNoTracking()
            .Where(x => x.UserId == student.Id)
            .Select(x => x.GroupNumber)
            .SingleOrDefaultAsync(ct);

        var values = CreateValues(
            student,
            project,
            groupNumber);

        var templatePath = Path.Combine(
            TemplatesDirectory,
            templateName);

        ct.ThrowIfCancellationRequested();

        return templateService.Generate(
            templatePath,
            values);
    }

    /// <summary>
    /// ѕодготавливает общие пол€ за€влений
    /// о вступлении и исключении.
    /// </summary>
    private static Dictionary<string, string?> CreateValues(
        User student,
        Project project,
        string? groupNumber)
    {
        var values = new Dictionary<string, string?>
        {
            ["Department"] =
                NormalizeText(project.Department),

            ["GroupNumber"] =
                NormalizeText(groupNumber),

            ["ProjectCode"] =
                NormalizeText(project.Code)
        };

        FillLines(
            values,
            "StudentFullName",
            student.FullName,
            2,
            35);

        FillLines(
            values,
            "SupervisorFullName",
            project.Supervisor?.FullName,
            2,
            45);

        FillLines(
            values,
            "ProjectName",
            project.Name,
            3,
            45);

        return values;
    }

    /// <summary>
    /// –аспредел€ет текст между строками шаблона
    /// с учЄтом границ слов.
    ///
    /// ќграничение длины €вл€етс€ ориентировочным.
    /// ќстаток текста сохран€етс€ в последней строке
    /// без обрезани€ данных.
    /// </summary>
    private static void FillLines(
        IDictionary<string, string?> values,
        string tagPrefix,
        string? text,
        int lineCount,
        int preferredLength)
    {
        var normalized = NormalizeText(text);

        // ≈сли данные отсутствуют, оставл€ем
        // исходные пол€ дл€ ручного заполнени€.
        if (normalized is null)
        {
            for (var i = 1; i <= lineCount; i++)
            {
                values[$"{tagPrefix}.{i}"] = null;
            }

            return;
        }

        var words = normalized.Split(
            ' ',
            StringSplitOptions.RemoveEmptyEntries);

        var wordIndex = 0;

        for (var line = 1; line <= lineCount; line++)
        {
            var tag = $"{tagPrefix}.{line}";

            if (wordIndex >= words.Length)
            {
                values[tag] = string.Empty;
                continue;
            }

            // ¬ последнюю строку помещаем весь
            // оставшийс€ текст без потери информации.
            if (line == lineCount)
            {
                values[tag] = string.Join(
                    " ",
                    words.Skip(wordIndex));

                break;
            }

            var current = words[wordIndex++];

            while (wordIndex < words.Length)
            {
                var nextWord = words[wordIndex];

                if (current.Length + 1 + nextWord.Length
                    > preferredLength)
                {
                    break;
                }

                current += " " + nextWord;
                wordIndex++;
            }

            values[tag] = current;
        }
    }

    /// <summary>
    /// ”дал€ет лишние пробельные символы,
    /// табул€ции и переносы строк.
    /// </summary>
    private static string? NormalizeText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return string.Join(
            " ",
            value.Split(
                (char[]?)null,
                StringSplitOptions.RemoveEmptyEntries));
    }
}
