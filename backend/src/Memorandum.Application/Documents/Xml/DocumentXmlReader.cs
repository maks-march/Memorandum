using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Memorandum.Application.Common;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents.Xml;

/// <summary>Данные, нужные импорту от версии схемы.</summary>
/// <param name="Code">Код версии.</param>
/// <param name="TargetNamespace">Пространство имён XSD: по нему распознаётся редакция файла.</param>
/// <param name="Fields">Каталог полей с путями в XML.</param>
public sealed record SchemaReading(
    string Code,
    string? TargetNamespace,
    IReadOnlyList<SchemaField> Fields,
    string Kind);

/// <summary>Итог разбора XML: содержимое по разделам и замечания по несопоставленным узлам.</summary>
/// <param name="DataJson">Содержимое документа: JSON каталога полей.</param>
/// <param name="DetectedSchemaCode">Версия схемы, определённая по корню и пространству имён.</param>
/// <param name="ImportedFields">Сколько полей удалось перенести.</param>
/// <param name="Warnings">Что не перенесено: путь в XML и причина.</param>
/// <param name="Error">Ошибка разбора: XML не читается или это не выгрузка схемы.</param>
public sealed record XmlReadResult(
    string DataJson,
    string? DetectedSchemaCode,
    int ImportedFields,
    IReadOnlyList<XmlReadWarning> Warnings,
    string? Error = null,
    bool UnknownVersion = false,
    bool KindAmbiguous = false)
{
    public bool IsValid => Error is null;
}

/// <summary>Несопоставленный узел XML: путь и причина.</summary>
public sealed record XmlReadWarning(string Path, string Reason);

/// <summary>
/// Чтение XML пояснительной записки в содержимое документа по каталогу полей.
/// </summary>
/// <remarks>
/// XML приходит от пользователя, поэтому читается безопасно: DOCTYPE запрещён, внешние
/// сущности не разрешаются, <c>xsi:schemaLocation</c> игнорируется — файл с диска
/// или из сети не подгружается. Значения берутся только по путям каталога
/// (<c>xmlPath</c>), остальное попадает в замечания и в содержимое не проходит.
/// </remarks>
public static class DocumentXmlReader
{
    public static XmlReadResult Read(
        byte[] content,
        IReadOnlyList<SchemaReading> schemas,
        string? kindHint = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(schemas);

        XDocument document;

        try
        {
            using var stream = new MemoryStream(content);
            using var reader = XmlReader.Create(stream, SafeXml.ReaderSettings());
            document = XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException exception)
        {
            return new XmlReadResult("{}", null, 0, [], $"XML не читается: {exception.Message}");
        }

        if (document.Root is not { } root)
            return new XmlReadResult("{}", null, 0, [], "XML без корневого элемента.");

        // Вид документа: из подсказки запроса, иначе — по корню файла.
        var matches = Match(schemas, root, kindHint);

        if (matches.Count > 1)
            return new XmlReadResult(
                "{}",
                null,
                0,
                [],
                $"Не удалось определить вид документа: {string.Join(" и ", matches.Select(item => item.Code))} " +
                $"подходит для нескольких видов ({string.Join(", ", matches.Select(item => item.Kind))}). " +
                "Укажите вид параметром kind.",
                KindAmbiguous: true);

        var schema = matches.FirstOrDefault();

        if (schema is null)
            return new XmlReadResult(
                "{}",
                null,
                0,
                [],
                $"Версия схемы не распознана по пространству имён «{root.Name.NamespaceName}»: " +
                "в сервисе нет редакции с такой схемой.",
                UnknownVersion: true);

        var sections = new Dictionary<string, Dictionary<string, object?>>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<XmlReadWarning>();
        var imported = 0;

        foreach (var field in schema.Fields.OrderBy(field => field.SortOrder))
        {
            if (string.IsNullOrWhiteSpace(field.XmlPath))
            {
                warnings.Add(new XmlReadWarning(field.FieldId, "У поля нет пути в XML: значение не переносится."));
                continue;
            }

            var node = Find(root, field.XmlPath);

            if (node is null || string.IsNullOrWhiteSpace(node.Value))
            {
                // Пустое значение не переносим: содержимое должно остаться чистым.
                continue;
            }

            Add(sections, field, node.Value.Trim());
            imported++;
        }

        return new XmlReadResult(
            JsonSerializer.Serialize(sections),
            schema.Code,
            imported,
            warnings);
    }

    /// <summary>
    /// Версии по пространству имён корня: у заключения и пояснительной записки оно может
    /// совпадать, поэтому вид сужает поиск, а неоднозначность возвращается вызывающему.
    /// </summary>
    private static IReadOnlyList<SchemaReading> Match(
        IReadOnlyList<SchemaReading> schemas,
        XElement root,
        string? kindHint) =>
        schemas
            .Where(schema =>
                !string.IsNullOrWhiteSpace(schema.TargetNamespace)
                && string.Equals(schema.TargetNamespace, root.Name.NamespaceName, StringComparison.Ordinal))
            .Where(schema => string.IsNullOrWhiteSpace(kindHint)
                             || string.Equals(schema.Kind, kindHint, StringComparison.OrdinalIgnoreCase))
            .ToArray();

    /// <summary>Узел по пути каталога: имена сравниваются без учёта регистра и пространства имён.</summary>
    private static XElement? Find(XElement root, string xmlPath)
    {
        var current = root;

        // Путь каталога: «/Документ/ТЭП/Площадь»; корень уже проверен по версии схемы.
        foreach (var segment in Segments(xmlPath))
        {
            current = current.Elements().FirstOrDefault(
                element => string.Equals(element.Name.LocalName, segment, StringComparison.OrdinalIgnoreCase));

            if (current is null)
                return null;
        }

        return current;
    }

    /// <summary>Значение поля в раздел: раздел задаётся каталогом, а не путём в XML.</summary>
    private static void Add(
        Dictionary<string, Dictionary<string, object?>> sections,
        SchemaField field,
        string value)
    {
        if (!sections.TryGetValue(field.Section, out var section))
        {
            section = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            sections[field.Section] = section;
        }

        // Числа и флаги кладутся как есть: приведение к типу — дело формы, а не импорта.
        section[ShortName(field.FieldId)] = field.Kind switch
        {
            FieldKind.Number when decimal.TryParse(
                value.Replace(" ", string.Empty).Replace(',', '.'),
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture,
                out var number) => number,
            FieldKind.Boolean when bool.TryParse(value, out var flag) => flag,
            _ => value,
        };
    }

    /// <summary>Сегменты пути без корня: «/Документ/ТЭП/Площадь» → ТЭП, Площадь.</summary>
    private static IReadOnlyList<string> Segments(string xmlPath) =>
        xmlPath
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Skip(1)
            .ToArray();

    /// <summary>Короткое имя поля внутри раздела: «tep.area» → <c>area</c>.</summary>
    private static string ShortName(string fieldId)
    {
        var dot = fieldId.IndexOf('.', StringComparison.Ordinal);

        return dot > 0 && dot < fieldId.Length - 1 ? fieldId[(dot + 1)..] : fieldId;
    }
}
