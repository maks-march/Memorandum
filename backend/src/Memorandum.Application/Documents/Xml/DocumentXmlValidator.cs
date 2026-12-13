using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents.Xml;

/// <summary>Итог проверки XML по XSD комплекта.</summary>
/// <param name="Xml">Собранный XML; <c>null</c>, если собрать не удалось.</param>
/// <param name="Issues">Замечания XSD-валидации.</param>
/// <param name="Error">Почему XML не собрался: комплект не компилировался или пустой.</param>
public sealed record XmlValidationResult(
    string? Xml,
    IReadOnlyCollection<DocumentCheckIssue> Issues,
    string? Error)
{
    public bool IsBuilt => Xml is not null && Error is null;
}

/// <summary>
/// Сборка XML по документу и проверка его по XSD из комплекта версии схемы.
/// </summary>
/// <remarks>
/// Комплект берётся из базы (файлы хранятся вместе с версией) и компилируется
/// без обращения к сети. Ошибка схемы — замечание <c>XML_GENERATION_FAILED</c>:
/// документ нельзя выгрузить, но и падать проверкой он не должен.
/// </remarks>
public static class DocumentXmlValidator
{
    /// <summary>Собирает XML и проверяет его по комплекту схемы версии.</summary>
    public static XmlValidationResult Validate(string? dataJson, SchemaVersion? schema)
    {
        if (schema is null)
            return new XmlValidationResult(null, [], "У документа нет версии схемы.");

        var xsd = schema.PackageFiles
            .Where(file => file.Kind == SchemaFileKind.Xsd)
            .ToArray();

        if (xsd.Length == 0)
            return new XmlValidationResult(null, [], $"Комплект схемы {schema.Code} не загружен: проверка по XSD невозможна.");

        XDocument document;

        try
        {
            document = DocumentXmlBuilder.Build(dataJson, schema);
        }
        catch (ArgumentException exception)
        {
            return new XmlValidationResult(null, [], $"XML не собирается по каталогу полей: {exception.Message}");
        }

        var issues = new List<DocumentCheckIssue>();

        try
        {
            var set = new XmlSchemaSet { XmlResolver = null };

            foreach (var file in xsd)
            {
                using var stream = new MemoryStream(file.Content);
                using var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                });

                set.Add(null, reader);
            }

            set.Compile();

            document.Validate(
                set,
                (_, args) => issues.Add(new DocumentCheckIssue(
                    DocumentIssueSeverity.Error,
                    Domain.Common.ErrorCodes.ValidationFailed,
                    $"XML не соответствует схеме {schema.Code}: {args.Message}")));
        }
        catch (Exception exception) when (exception is XmlSchemaException or XmlException)
        {
            return new XmlValidationResult(
                document.ToString(SaveOptions.DisableFormatting),
                issues,
                $"Комплект схемы {schema.Code} не компилируется: {exception.Message}");
        }

        return new XmlValidationResult(document.ToString(SaveOptions.DisableFormatting), issues, null);
    }
}
