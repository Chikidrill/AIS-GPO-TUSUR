
using AisGpo.Api.Common;
using AisGpo.Api.Data;
using AisGpo.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AisGpo.Api.Services.Documents;

/// <summary>
/// Сервис формирования заявлений студентов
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
    /// Формирует заявление о вступлении в ГПО
    /// на основе существующей заявки студента.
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
    /// Формирует заявление об исключении
    /// из проектной группы на основе заявки на выход.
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
    /// Получает дополнительные сведения о студенте,
    /// подготавливает значения полей и формирует документ.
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
    /// Подготавливает общие поля заявлений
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
    /// Распределяет текст между строками шаблона
    /// с учётом границ слов.
    ///
    /// Ограничение длины является ориентировочным.
    /// Остаток текста сохраняется в последней строке
    /// без обрезания данных.
    /// </summary>
    private static void FillLines(
        IDictionary<string, string?> values,
        string tagPrefix,
        string? text,
        int lineCount,
        int preferredLength)
    {
        var normalized = NormalizeText(text);

        // Если данные отсутствуют, оставляем
        // исходные поля для ручного заполнения.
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

            // В последнюю строку помещаем весь
            // оставшийся текст без потери информации.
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
    /// Удаляет лишние пробельные символы,
    /// табуляции и переносы строк.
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
