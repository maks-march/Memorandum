using System.Text;
using System.Xml;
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
/// Порядок элементов задаёт <c>xs:sequence</c> скомпилированной схемы: порядок каталога
/// описывает форму, а не выгрузку, и на полной схеме расходится с ней.
/// Пространство имён — <see cref="SchemaVersion.TargetNamespace"/> корневого XSD,
/// иначе выгрузка не пройдёт проверку по схеме.
/// </remarks>
public static class DocumentXmlBuilder
{
    /// <summary>
    /// Версия правил сериализации: растёт при любом изменении выгрузки, чтобы
    /// сохранённый артефакт можно было отличить от собранного по новым правилам.
    /// </summary>
    public const int SerializerVersion = 2;

    /// <summary>XML документа: значения из разделов, разложенные по путям каталога.</summary>
    public static XDocument Build(string? dataJson, SchemaVersion schema, CompiledSchema? compiled = null)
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

        // Атрибутов в корне нет: комплект Минстроя их не объявляет, а лишний атрибут —
        // ошибка XSD. Версия схемы уходит в заголовки ответа и в артефакт.
        var root = new XElement(Name(rootName, schema.TargetNamespace));

        foreach (var field in schema.Fields.OrderBy(field => field.SortOrder))
        {
            if (string.IsNullOrWhiteSpace(field.XmlPath))
                continue;

            var segments = PathSegments(field.XmlPath);

            if (segments.Length < 2 || !string.Equals(segments[0], rootName, StringComparison.Ordinal))
                continue;

            // SectionCode схемы — произвольная строка из её манифеста; enum
            // применяется только к доменным разделам, а не к схемным разделам.
            sections.TryGetValue(field.Section, out var data);

            if (!DocumentFields.TryGetValues(data, field.Section, field.FieldId, out var values))
                continue;

            foreach (var value in values)
                Add(root, segments[1..], Normalize(value, field.Kind), schema.TargetNamespace);
        }

        // Порядок схемы применяется после сборки: элементы уже на месте,
        // и менять их местами дешевле, чем выстраивать обход каталога.
        if (compiled is not null)
            Sort(root, compiled);

        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    /// <summary>
    /// XML строкой: так его хешируют, сохраняют и отдают клиенту.
    /// </summary>
    /// <remarks>
    /// Формат фиксирован контрактом: декларация без BOM, отступ в два пробела,
    /// перевод строки <c>\n</c>, даты и числа — в инвариантной культуре. Тот же
    /// <c>data</c> с той же версией сериализатора даёт тот же <c>sha256</c>.
    /// </remarks>
    public static string BuildString(string? dataJson, SchemaVersion schema, CompiledSchema? compiled = null) =>
        Format(Build(dataJson, schema, compiled));

    /// <summary>Сериализация документа с настройками выгрузки: отступы и перевод строки.</summary>
    public static string Format(XDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var settings = new XmlWriterSettings
        {
            // Декларация пишется без BOM: файл уходит в экспертизу как есть.
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            IndentChars = "  ",
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.Replace,
            OmitXmlDeclaration = false,
        };

        using var writer = new Utf8StringWriter();
        using (var xml = XmlWriter.Create(writer, settings))
            document.Save(xml);

        return writer.ToString();
    }

    /// <summary>Писатель строки в UTF-8: декларация должна получить нужную кодировку.</summary>
    private sealed class Utf8StringWriter : StringWriter
    {
        public Utf8StringWriter() : base(System.Globalization.CultureInfo.InvariantCulture)
        {
        }

        public override Encoding Encoding => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    }

    /// <summary>
    /// Порядок потомков по <c>xs:sequence</c>. Элементы, которых в схеме нет, остаются
    /// в конце: их отсутствие — дело XSD-контура, а не сборки.
    /// </summary>
    private static void Sort(XElement element, CompiledSchema compiled)
    {
        var path = PathOf(element);
        var children = element.Elements().ToArray();

        if (children.Length > 1)
        {
            var ordered = children
                .Select((child, index) => new
                {
                    Child = child,
                    Position = compiled.Position(path, child.Name.LocalName),
                    Index = index,
                })
                .OrderBy(item => item.Position < 0 ? int.MaxValue : item.Position)
                .ThenBy(item => item.Index)
                .ToArray();

            if (!ordered.Select(item => item.Child).SequenceEqual(children))
            {
                element.RemoveNodes();

                foreach (var item in ordered)
                    element.Add(item.Child);
            }
        }

        foreach (var child in element.Elements().ToArray())
            Sort(child, compiled);
    }

    /// <summary>Путь элемента в терминах схемы: без пространства имён и индексов.</summary>
    private static string PathOf(XElement element) =>
        string.Concat(element.AncestorsAndSelf().Reverse().Select(node => $"/{node.Name.LocalName}"));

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
