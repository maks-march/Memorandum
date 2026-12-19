using System.Text.Json;

namespace Memorandum.Domain.Documents;

/// <summary>Уровень замечания проверки.</summary>
public enum DocumentIssueSeverity
{
    /// <summary>Ошибка: XML не выгружается.</summary>
    Error = 1,

    /// <summary>Предупреждение: выгрузка возможна, но замечание сохраняется.</summary>
    Warning = 2,
}

/// <summary>Контур проверки: от него зависит иконка, сортировка и «Перейти» на фронте.</summary>
public enum DocumentContour
{
    /// <summary>Каталог полей: обязательность, формат, тип, диапазон, длина.</summary>
    Fields = 1,

    /// <summary>Правила: условия, связи полей, словари, суммы, взаимоисключения.</summary>
    Rules = 2,

    /// <summary>Схема: собранный XML против XSD комплекта.</summary>
    Xsd = 3,
}

/// <summary>Коды замечаний проверки — стабильная часть контракта.</summary>
/// <remarks>
/// Фронт показывает по коду иконку и текст, аналитика считает по нему статистику.
/// Коды контура <c>fields</c> и <c>rules</c> — нижним регистром, как в контракте
/// дополнения; коды схемы и служебные — заглавными, как было в прежнем контракте.
/// </remarks>
public static class DocumentIssueCodes
{
    // контур fields
    public const string RequiredMissing = "required_missing";
    public const string FormatInvalid = "format_invalid";
    public const string KindInvalid = "kind_invalid";
    public const string ValueOutOfRange = "value_out_of_range";
    public const string MaxLength = "max_length";

    // контур rules
    public const string ConditionalRequired = "conditional_required";
    public const string CrossField = "cross_field";
    public const string DictionaryValue = "dictionary_value";
    public const string MutuallyExclusive = "mutually_exclusive";
    public const string SumMismatch = "sum_mismatch";

    /// <summary>К обязательному полю-файлу не приложен документ.</summary>
    public const string AttachedFileMissing = "attached_file_missing";

    // контур xsd
    public const string XsdIncomplete = "xsd_incomplete";
    public const string XsdUnexpected = "xsd_unexpected";
    public const string XsdPattern = "xsd_pattern";
    public const string XsdEnum = "xsd_enum";
    public const string XsdOrder = "xsd_order";
    public const string XsdType = "xsd_type";
    public const string XsdTimeout = "xsd_timeout";

    // служебные
    public const string PartialCheck = "PARTIAL_CHECK";
    public const string XmlGenerationFailed = "XML_GENERATION_FAILED";
    public const string SchemaUnavailable = "SCHEMA_UNAVAILABLE";
}

/// <summary>
/// Замечание проверки: контур, стабильный код, адрес поля и адрес в XML.
/// </summary>
/// <remarks>
/// <see cref="XmlPath"/> нужен кнопке «Перейти» и подсветке узла: полевое замечание
/// берёт путь из каталога, XSD-замечание — из позиции ошибки валидатора.
/// </remarks>
public sealed class DocumentCheckIssue
{
    private DocumentCheckIssue()
    {
    }

    public DocumentCheckIssue(
        DocumentIssueSeverity severity,
        string? code,
        string? message,
        DocumentSectionCode? section = null,
        string? field = null,
        DocumentContour contour = DocumentContour.Fields,
        string? xmlPath = null,
        string? sectionCode = null)
    {
        Severity = severity;
        Code = Common.Guard.Required(code, "Код замечания", 50);
        Message = Common.Guard.Required(message, "Текст замечания", 500);
        Section = section;
        SectionCode = Common.Guard.Optional(sectionCode, "Код раздела", 50);
        Field = Common.Guard.Optional(field, "Поле", 100);
        Contour = contour;
        XmlPath = Common.Guard.Optional(xmlPath, "Путь в XML", 500);
    }

    public DocumentIssueSeverity Severity { get; private set; }

    /// <summary>Код правила проверки: по нему фронт подсвечивает поле.</summary>
    public string Code { get; private set; } = null!;

    public string Message { get; private set; } = null!;

    public DocumentSectionCode? Section { get; private set; }

    /// <summary>
    /// Код раздела из манифеста версии: у комплектов второго вида документа разделы
    /// свои, и перечислением они не описываются.
    /// </summary>
    public string? SectionCode { get; private set; }

    /// <summary>Путь к полю внутри раздела, например <c>items[0].power</c>.</summary>
    public string? Field { get; private set; }

    /// <summary>Контур, которым найдено замечание.</summary>
    public DocumentContour Contour { get; private set; }

    /// <summary>Путь в XML, куда попадает значение: <c>/ExplanatoryNote/Object/LandCategories</c>.</summary>
    public string? XmlPath { get; private set; }

    public bool IsError => Severity == DocumentIssueSeverity.Error;

    /// <summary>Порядок вывода: сначала каталог, затем правила, затем схема.</summary>
    public int ContourOrder => (int)Contour;
}

/// <summary>Разбор и сериализация списка замечаний в JSON-массив.</summary>
public static class DocumentCheckIssues
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Ошибки и предупреждения одним списком: замечания всегда приходят из одной проверки.</summary>
    public static IReadOnlyCollection<DocumentCheckIssue> Parse(string? issuesJson)
    {
        if (string.IsNullOrWhiteSpace(issuesJson))
            return [];

        try
        {
            return JsonSerializer.Deserialize<DocumentCheckIssue[]>(issuesJson, Options) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string Serialize(IReadOnlyCollection<DocumentCheckIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);

        // Порядок контуров фиксирован контрактом: клиент не сортирует ответ сам.
        var ordered = issues
            .OrderBy(issue => issue.ContourOrder)
            .ToArray();

        return JsonSerializer.Serialize(ordered, Options);
    }
}
