
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace AisGpo.Api.Services.Documents;

/// <summary>
/// Универсальный сервис заполнения DOCX-шаблонов
/// с использованием именованных Content Controls.
/// </summary>
public sealed class DocxTemplateService
{
    /// <summary>
    /// Формирует заполненный DOCX-документ,
    /// не изменяя исходный шаблон.
    /// </summary>
    /// <param name="templatePath">
    /// Путь к исходному DOCX-шаблону.
    /// </param>
    /// <param name="values">
    /// Словарь тегов и соответствующих значений.
    /// </param>
    /// <returns>
    /// Содержимое сформированного DOCX-файла.
    /// </returns>
    public byte[] Generate(
        string templatePath,
        IReadOnlyDictionary<string, string?> values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templatePath);
        ArgumentNullException.ThrowIfNull(values);

        if (!File.Exists(templatePath))
        {
            throw new FileNotFoundException(
                "Document template not found.",
                templatePath);
        }

        // Используем расширяемый поток в памяти,
        // чтобы не изменять исходный шаблон.
        using var stream = new MemoryStream();

        using (var templateStream = File.OpenRead(templatePath))
        {
            templateStream.CopyTo(stream);
        }

        stream.Position = 0;

        using (var document =
            WordprocessingDocument.Open(stream, true))
        {
            var mainPart = document.MainDocumentPart
                ?? throw new InvalidDataException(
                    "Template has no main document part.");

            var documentRoot = mainPart.Document
                ?? throw new InvalidDataException(
                    "Template has no document root.");

            var body = documentRoot.Body
                ?? throw new InvalidDataException(
                    "Template has no document body.");

            var matchedTags =
                new HashSet<string>(StringComparer.Ordinal);

            // Находим все текстовые Content Controls.
            var controls = body
                .Descendants<SdtRun>()
                .ToList();

            foreach (var control in controls)
            {
                var tag = control.SdtProperties?
                    .GetFirstChild<Tag>()?
                    .Val?
                    .Value;

                if (string.IsNullOrWhiteSpace(tag))
                {
                    continue;
                }

                matchedTags.Add(tag);

                if (!values.TryGetValue(tag, out var value))
                {
                    continue;
                }

                // null означает, что исходное поле
                // необходимо оставить незаполненным.
                if (value is null)
                {
                    continue;
                }

                ReplaceText(control, value);
            }

            // Обнаруживаем ошибки в названиях тегов.
            var unknownTags = values.Keys
                .Where(tag => !matchedTags.Contains(tag))
                .ToArray();

            if (unknownTags.Length > 0)
            {
                throw new InvalidDataException(
                    $"Template tags not found: " +
                    string.Join(", ", unknownTags));
            }

            documentRoot.Save();
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Заменяет текст внутри Content Control,
    /// сохраняя исходные текстовые элементы
    /// и их параметры форматирования.
    /// </summary>
    private static void ReplaceText(
        SdtRun control,
        string value)
    {
        // Каждое поле шаблона соответствует
        // одной строке документа.
        if (value.Contains('\r') ||
            value.Contains('\n') ||
            value.Contains('\t'))
        {
            throw new ArgumentException(
                "Template field must contain single-line text.",
                nameof(value));
        }

        var content = control.GetFirstChild<SdtContentRun>()
            ?? throw new InvalidDataException(
                "Content control has no content.");

        var textNodes = content
            .Descendants<Text>()
            .ToList();

        if (textNodes.Count == 0)
        {
            throw new InvalidDataException(
                "Content control has no text elements.");
        }

        // Сохраняем форматирование первого
        // текстового фрагмента.
        textNodes[0].Text = value;
        textNodes[0].Space =
            SpaceProcessingModeValues.Preserve;

        // Удаляем остатки исходного заполнителя
        // из остальных текстовых фрагментов.
        for (var i = 1; i < textNodes.Count; i++)
        {
            textNodes[i].Text = string.Empty;
        }
    }
}
