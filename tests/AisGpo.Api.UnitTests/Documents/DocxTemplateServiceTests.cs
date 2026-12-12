
using AisGpo.Api.Services.Documents;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Xunit;

namespace AisGpo.Api.UnitTests.Documents;

/// <summary>
/// Модульные тесты сервиса генерации DOCX-документов.
/// </summary>
public sealed class DocxTemplateServiceTests : IDisposable
{
    private readonly DocxTemplateService _service = new();
    private readonly string _directory;
    private readonly string _templatePath;

    public DocxTemplateServiceTests()
    {
        _directory = Path.Combine(
            Path.GetTempPath(),
            "ais-gpo-unit-tests",
            Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(_directory);

        _templatePath = Path.Combine(
            _directory,
            "Template.docx");

        CreateTemplate(_templatePath);
    }

    [Fact]
    public void Generate_ReplacesFieldValue()
    {
        var values = new Dictionary<string, string?>
        {
            ["StudentFullName"] = "Иванов Иван Иванович"
        };

        var result = _service.Generate(
            _templatePath,
            values);

        var fields = ReadFields(
            result,
            "StudentFullName");

        Assert.Single(fields);

        Assert.Equal(
            "Иванов Иван Иванович",
            fields[0]);
    }

    [Fact]
    public void Generate_ReplacesAllRepeatedTags()
    {
        var values = new Dictionary<string, string?>
        {
            ["Department"] = "КСУП"
        };

        var result = _service.Generate(
            _templatePath,
            values);

        var fields = ReadFields(
            result,
            "Department");

        Assert.Equal(2, fields.Length);

        Assert.All(
            fields,
            field => Assert.Equal("КСУП", field));
    }

    [Fact]
    public void Generate_NullValue_PreservesPlaceholder()
    {
        var values = new Dictionary<string, string?>
        {
            ["StudentFullName"] = null
        };

        var result = _service.Generate(
            _templatePath,
            values);

        Assert.Equal(
            "____________________",
            Assert.Single(
                ReadFields(result, "StudentFullName")));
    }

    [Fact]
    public void Generate_EmptyValue_ClearsField()
    {
        var values = new Dictionary<string, string?>
        {
            ["StudentFullName"] = string.Empty
        };

        var result = _service.Generate(
            _templatePath,
            values);

        Assert.Equal(
            string.Empty,
            Assert.Single(
                ReadFields(result, "StudentFullName")));
    }

    [Fact]
    public void Generate_OmittedTag_PreservesPlaceholder()
    {
        var values = new Dictionary<string, string?>
        {
            ["Department"] = "КСУП"
        };

        var result = _service.Generate(
            _templatePath,
            values);

        Assert.Equal(
            "____________________",
            Assert.Single(
                ReadFields(result, "StudentFullName")));
    }

    [Fact]
    public void Generate_UnknownTag_ThrowsException()
    {
        var values = new Dictionary<string, string?>
        {
            ["UnknownField"] = "Value"
        };

        var exception = Assert.Throws<InvalidDataException>(
            () => _service.Generate(
                _templatePath,
                values));

        Assert.Contains(
            "UnknownField",
            exception.Message);
    }

    [Fact]
    public void Generate_MissingTemplate_ThrowsException()
    {
        var missingPath = Path.Combine(
            _directory,
            "Missing.docx");

        Assert.Throws<FileNotFoundException>(
            () => _service.Generate(
                missingPath,
                new Dictionary<string, string?>()));
    }

    [Theory]
    [InlineData("First\nSecond")]
    [InlineData("First\rSecond")]
    [InlineData("First\r\nSecond")]
    [InlineData("First\tSecond")]
    public void Generate_InvalidFieldValue_ThrowsException(
        string value)
    {
        var values = new Dictionary<string, string?>
        {
            ["StudentFullName"] = value
        };

        Assert.Throws<ArgumentException>(
            () => _service.Generate(
                _templatePath,
                values));
    }

    [Fact]
    public void Generate_PreservesFormatting()
    {
        var values = new Dictionary<string, string?>
        {
            ["StudentFullName"] = "Иванов Иван Иванович"
        };

        var result = _service.Generate(
            _templatePath,
            values);

        using var stream = new MemoryStream(result);

        using var document =
            WordprocessingDocument.Open(stream, false);

        var control = Assert.Single(
            document.MainDocumentPart!
                .Document!
                .Descendants<SdtRun>(),
            x => x.SdtProperties?
                .GetFirstChild<Tag>()?
                .Val?
                .Value == "StudentFullName");
        var run = control.Descendants<Run>().First();

        Assert.NotNull(
            run.RunProperties?.GetFirstChild<Bold>());

        Assert.Equal(
            "28",
            run.RunProperties?
                .GetFirstChild<FontSize>()?
                .Val?
                .Value);

        Assert.Equal(
            "Times New Roman",
            run.RunProperties?
                .GetFirstChild<RunFonts>()?
                .Ascii?
                .Value);
    }

    [Fact]
    public void Generate_DoesNotModifyOriginalTemplate()
    {
        var original = File.ReadAllBytes(_templatePath);

        var values = new Dictionary<string, string?>
        {
            ["StudentFullName"] = "Иванов Иван Иванович",
            ["Department"] = "КСУП"
        };

        _service.Generate(_templatePath, values);

        var current = File.ReadAllBytes(_templatePath);

        Assert.Equal(original, current);
    }

    [Fact]
    public void Generate_RemovesRemainingPlaceholderFragments()
    {
        var values = new Dictionary<string, string?>
        {
            ["StudentFullName"] = "Иванов Иван"
        };

        var result = _service.Generate(
            _templatePath,
            values);

        Assert.Equal(
            "Иванов Иван",
            Assert.Single(
                ReadFields(result, "StudentFullName")));
    }

    /// <summary>
    /// Создаёт временный шаблон для тестирования.
    /// </summary>
    private static void CreateTemplate(string path)
    {
        using var document =
            WordprocessingDocument.Create(
                path,
                DocumentFormat.OpenXml
                    .WordprocessingDocumentType.Document);

        var mainPart = document.AddMainDocumentPart();

        mainPart.Document = new Document(
            new Body(
                new Paragraph(
                    CreateControl(
                        "StudentFullName",
                        1,
                        "__________",
                        "__________")),

                new Paragraph(
                    CreateControl(
                        "Department",
                        2,
                        "__________")),

                new Paragraph(
                    CreateControl(
                        "Department",
                        3,
                        "__________")),

                new Paragraph(
                    new Run(
                        new Text("Подпись студента")))
            ));

        mainPart.Document.Save();
    }

    /// <summary>
    /// Создаёт именованное поле DOCX-шаблона.
    /// </summary>
    private static SdtRun CreateControl(
        string tag,
        int id,
        params string[] fragments)
    {
        var content = new SdtContentRun();

        foreach (var fragment in fragments)
        {
            content.Append(
                new Run(
                    new RunProperties(
                        new RunFonts
                        {
                            Ascii = "Times New Roman",
                            HighAnsi = "Times New Roman"
                        },
                        new Bold(),
                        new FontSize
                        {
                            Val = "28"
                        }),

                    new Text(fragment)));
        }

        return new SdtRun(
            new SdtProperties(
                new SdtAlias { Val = tag },
                new Tag { Val = tag },
                new SdtId { Val = id }),

            content);
    }

    /// <summary>
    /// Извлекает значения полей с указанным тегом
    /// из сформированного документа.
    /// </summary>
    private static string[] ReadFields(
        byte[] content,
        string tag)
    {
        using var stream = new MemoryStream(content);

        using var document =
            WordprocessingDocument.Open(stream, false);

        return document.MainDocumentPart!
            .Document!
            .Descendants<SdtRun>()
            .Where(control =>
                control.SdtProperties?
                    .GetFirstChild<Tag>()?
                    .Val?
                    .Value == tag)
            .Select(control =>
                string.Concat(
                    control.Descendants<Text>()
                        .Select(text => text.Text)))
            .ToArray();
    }

    /// <summary>
    /// Удаляет временные файлы после каждого теста.
    /// </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(
                _directory,
                recursive: true);
        }
    }
}
