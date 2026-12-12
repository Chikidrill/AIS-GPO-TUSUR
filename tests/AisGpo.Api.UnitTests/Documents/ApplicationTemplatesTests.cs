
using AisGpo.Api.Services.Documents;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Xunit;

namespace AisGpo.Api.UnitTests.Documents;

/// <summary>
/// Проверяет генерацию документов на основе
/// реальных шаблонов заявлений ГПО.
/// </summary>
public sealed class ApplicationTemplatesTests
{
    private readonly DocxTemplateService _service = new();

    [Theory]
    [InlineData("Participation.docx")]
    [InlineData("Exclusion.docx")]
    [InlineData("Transfer.docx")]
    public void Generate_RealTemplate_FillsAllFields(
        string templateName)
    {
        var templatePath = Path.Combine(
            AppContext.BaseDirectory,
            "Templates",
            "Applications",
            templateName);

        Assert.True(
            File.Exists(templatePath),
            $"Template not found: {templatePath}");

        var original = File.ReadAllBytes(templatePath);

        var values = templateName == "Transfer.docx"
            ? CreateTransferValues()
            : CreateParticipationValues();

        var result = _service.Generate(
            templatePath,
            values);

        Assert.NotEmpty(result);

        using var stream = new MemoryStream(result);

        using var document =
            WordprocessingDocument.Open(stream, false);

        var body = document.MainDocumentPart!
            .Document!
            .Body!;

        var controls = body
            .Descendants<SdtRun>()
            .ToList();

        Assert.NotEmpty(controls);

        var actualTags = new HashSet<string>(
            StringComparer.Ordinal);

        foreach (var control in controls)
        {
            var tag = control.SdtProperties?
                .GetFirstChild<Tag>()?
                .Val?
                .Value;

            Assert.False(string.IsNullOrWhiteSpace(tag));

            actualTags.Add(tag!);

            Assert.True(
                values.ContainsKey(tag!),
                $"Unexpected template tag: {tag}");

            var actualValue = string.Concat(
                control.Descendants<Text>()
                    .Select(x => x.Text));

            Assert.Equal(
                values[tag!],
                actualValue);
        }

        // Проверяем соответствие всех тегов
        // переданному набору данных.
        Assert.True(
            actualTags.SetEquals(values.Keys));

        // Проверяем сохранность текста документа,
        // находящегося вне заполняемых полей.
        Assert.Equal(
            ReadStaticText(original),
            ReadStaticText(result));

        // Исходный шаблон не должен изменяться.
        Assert.Equal(
            original,
            File.ReadAllBytes(templatePath));

        SavePreview(templateName, result);
    }

    /// <summary>
    /// Тестовые данные для вступления
    /// и исключения из проектной группы.
    /// </summary>
    private static Dictionary<string, string?>
        CreateParticipationValues()
    {
        return new Dictionary<string, string?>
        {
            ["Department"] = "КСУП",
            ["GroupNumber"] = "573",

            ["StudentFullName.1"] = "Иванов Иван",
            ["StudentFullName.2"] = "Иванович",

            ["ProjectCode"] = "ГПО-01",

            ["SupervisorFullName.1"] =
                "Петров Пётр Петрович",
            ["SupervisorFullName.2"] = "",

            ["ProjectName.1"] = "Разработка",
            ["ProjectName.2"] =
                "автоматизированной информационной",
            ["ProjectName.3"] =
                "системы управления ГПО"
        };
    }

    /// <summary>
    /// Тестовые данные для перевода
    /// между проектными группами.
    /// </summary>
    private static Dictionary<string, string?>
        CreateTransferValues()
    {
        return new Dictionary<string, string?>
        {
            ["TargetDepartment"] = "КСУП",
            ["SourceDepartment"] = "АСУ",
            ["GroupNumber"] = "573",

            ["StudentFullName.1"] = "Иванов Иван",
            ["StudentFullName.2"] = "Иванович",

            ["SourceProject.1"] = "ГПО-01",
            ["SourceProject.2"] =
                "Разработка информационной системы",

            ["SourceSupervisorFullName"] =
                "Петров Пётр Петрович",

            ["TargetProject.1"] =
                "ГПО-02 Разработка веб-приложения",
            ["TargetProject.2"] =
                "для управления проектной деятельностью",

            ["TargetSupervisorFullName"] =
                "Сидоров Алексей Сергеевич",

            ["Reason.1"] =
                "Изменение направления проектной деятельности",
            ["Reason.2"] = ""
        };
    }

    /// <summary>
    /// Извлекает текст, который не относится
    /// к заполняемым Content Controls.
    /// </summary>
    private static string[] ReadStaticText(
        byte[] content)
    {
        using var stream = new MemoryStream(content);

        using var document =
            WordprocessingDocument.Open(stream, false);

        return document.MainDocumentPart!
            .Document!
            .Body!
            .Descendants<Text>()
            .Where(x => !x.Ancestors<SdtRun>().Any())
            .Select(x => x.Text)
            .ToArray();
    }

    /// <summary>
    /// Сохраняет сформированный документ
    /// для ручной проверки оформления.
    /// По умолчанию файлы не сохраняются.
    /// </summary>
    private static void SavePreview(
        string templateName,
        byte[] content)
    {
        var outputDirectory =
            Environment.GetEnvironmentVariable(
                "AIS_GPO_DOCX_PREVIEW_DIR");

        if (string.IsNullOrWhiteSpace(outputDirectory))
        {
            return;
        }

        Directory.CreateDirectory(outputDirectory);

        var fileName =
            $"Generated_{templateName}";

        var outputPath = Path.Combine(
            outputDirectory,
            fileName);

        File.WriteAllBytes(outputPath, content);
    }
}
