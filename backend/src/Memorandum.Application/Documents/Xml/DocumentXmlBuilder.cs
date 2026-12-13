using System.Xml.Linq;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents.Xml;

/// <summary>
/// Сборка XML пояснительной записки по каталогу полей версии схемы.
/// </summary>
/// <remarks>
/// Структура берётся из <see cref="SchemaField.XmlPath"/>: путь «/Документ/ТЭП/Площадь»
/// задаёт корень и вложенность элементов. Поля без пути в XML не попадают.
/// Пространство имён — <see cref="SchemaVersion.TargetNamespace"/> корневого XSD,
/// иначе выгрузка не пройдёт проверку по схеме.
/// </remarks>
public static class DocumentXmlBuilder
{
    /// <summary>XML документа: значения из разделов, разложенные по путям каталога.</summary>
    public static XDocument Build(string? dataJson, SchemaVersion schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        var sections = DocumentFields.Sections(dataJson);
        var rootName = string.Empty;
        var paths = new List<string[]>();

        foreach (var field in schema.Fields.OrderBy(field => field.SortOrder))
        {
            if (string.IsNullOrWhiteSpace(field.XmlPath))
                continue;

            var segments = PathSegments(field.XmlPath);

            if (segments.Length < 2)
                continue;

            rootName = rootName.Length == 0 ? segments[0] : rootName;

            if (!string.Equals(segments[0], rootName, StringComparison.Ordinal))
                continue;

            paths.Add(segments);
        }

        if (rootName.Length == 0)
            rootName = "Документ";

        var root = new XElement(Name(rootName, schema.TargetNamespace));

        foreach (var field in schema.Fields.OrderBy(field => field.SortOrder))
        {
            if (string.IsNullOrWhiteSpace(field.XmlPath))
                continue;

            var segments = PathSegments(field.XmlPath);

            if (segments.Length < 2 || !string.Equals(segments[0], rootName, StringComparison.Ordinal))
                continue;

            var section = DocumentSections.ParseCode(field.Section);

            if (section is null)
                continue;

            sections.TryGetValue(DocumentSections.ToCode(section.Value), out var data);

            if (!DocumentFields.TryGetText(data, DocumentSections.ToCode(section.Value), field.FieldId, out var value))
                continue;

            Add(root, segments[1..], Normalize(value, field.Kind), schema.TargetNamespace);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    /// <summary>XML строкой: так его хешируют, сохраняют и отдают клиенту.</summary>
    public static string BuildString(string? dataJson, SchemaVersion schema) =>
        Build(dataJson, schema).ToString(SaveOptions.DisableFormatting);

    private static void Add(XElement root, string[] segments, string value, string? targetNamespace)
    {
        var current = root;

        foreach (var segment in segments[..^1])
        {
            var next = current.Element(Name(segment, targetNamespace));

            if (next is null)
            {
                next = new XElement(Name(segment, targetNamespace));
                current.Add(next);
            }

            current = next;
        }

        var leaf = Name(segments[^1], targetNamespace);

        // Повторяющиеся пути (таблицы) дают несколько элементов с одним именем.
        current.Add(new XElement(leaf, value));
    }

    /// <summary>
    /// Значение в виде, который принимает XSD: числа пишутся с точкой и без разделителей
    /// разрядов, флаги — как <c>true</c>/<c>false</c>. В форме допустима запись «1 200,5».
    /// </summary>
    private static string Normalize(string value, FieldKind kind) => kind switch
    {
        FieldKind.Number => decimal
            .TryParse(
                value.Replace(" ", string.Empty).Replace(',', '.'),
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture,
                out var number)
            ? number.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : value,
        FieldKind.Boolean => value.Equals("да", StringComparison.OrdinalIgnoreCase)
            || value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value == "1"
                ? "true"
                : "false",
        _ => value,
    };

    private static string[] PathSegments(string xmlPath) =>
        xmlPath.Trim().Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static XName Name(string localName, string? targetNamespace) =>
        string.IsNullOrWhiteSpace(targetNamespace) ? localName : XName.Get(localName, targetNamespace);
}
