using Memorandum.Domain.Common;

namespace Memorandum.Domain.Schemas;

/// <summary>Тип поля формы: от него зависит виджет редактора.</summary>
public enum FieldKind
{
    String = 1,

    Text = 2,

    Number = 3,

    Date = 4,

    Boolean = 5,

    /// <summary>Выбор из справочника.</summary>
    Reference = 6,

    /// <summary>Таблица повторяющихся строк (ТЭП, состав документации).</summary>
    Table = 7,
}

/// <summary>
/// Поле формы: строка каталога, из которого строятся manifest, прогресс заполнения
/// и дифф версий. Не сущность: часть агрегата <see cref="SchemaVersion"/>.
/// </summary>
public sealed class SchemaField
{
    public const int FieldIdMaxLength = 100;
    public const int SectionMaxLength = 50;
    public const int LabelMaxLength = 300;
    public const int DictionaryMaxLength = 50;
    public const int FormatMaxLength = 50;
    public const int HintMaxLength = 500;
    public const int GroupMaxLength = 100;
    public const int XmlPathMaxLength = 500;
    public const int RulesMaxLength = 2000;

    private SchemaField()
    {
    }

    internal SchemaField(
        string? fieldId,
        string? section,
        string? label,
        FieldKind kind,
        bool required,
        int sortOrder,
        string? dictionary = null,
        string? format = null,
        string? hint = null,
        string? group = null,
        string? xmlPath = null,
        string? rules = null,
        decimal? min = null,
        decimal? max = null,
        int? maxLength = null)
    {
        FieldId = Guard.Required(fieldId, "Идентификатор поля", FieldIdMaxLength);
        Section = Guard.Required(section, "Раздел", SectionMaxLength);
        Label = Guard.Required(label, "Название поля", LabelMaxLength);
        Kind = kind;
        Required = required;
        SortOrder = sortOrder;
        Dictionary = Guard.Optional(dictionary, "Справочник", DictionaryMaxLength);
        Format = Guard.Optional(format, "Формат", FormatMaxLength);
        Hint = Guard.Optional(hint, "Подсказка", HintMaxLength);
        Group = Guard.Optional(group, "Группа", GroupMaxLength);
        XmlPath = Guard.Optional(xmlPath, "Путь в XML", XmlPathMaxLength);
        Rules = Guard.Optional(rules, "Правила поля", RulesMaxLength);
        Min = min;
        Max = max;
        MaxLength = maxLength;
    }

    /// <summary>
    /// Поле из объявления схемы: строка каталога приходит в <c>manifest.json</c> комплекта.
    /// </summary>
    /// <remarks>Конструктор закрыт доменом: каталог публикуется только публикацией версии.</remarks>
    public static SchemaField Define(
        string? fieldId,
        string? section,
        string? label,
        FieldKind kind,
        bool required,
        int sortOrder = 0,
        string? dictionary = null,
        string? format = null,
        string? hint = null,
        string? group = null,
        string? xmlPath = null,
        string? rules = null,
        decimal? min = null,
        decimal? max = null,
        int? maxLength = null) =>
        new(
            fieldId,
            section,
            label,
            kind,
            required,
            sortOrder,
            dictionary,
            format,
            hint,
            group,
            xmlPath,
            rules,
            min,
            max,
            maxLength);

    /// <summary>Стабильный идентификатор поля: по нему сохраняются значения и строится дифф.</summary>
    public string FieldId { get; private set; } = null!;

    /// <summary>Код раздела документа, к которому относится поле.</summary>
    public string Section { get; private set; } = null!;

    public string Label { get; private set; } = null!;

    public FieldKind Kind { get; private set; }

    public bool Required { get; private set; }

    /// <summary>Справочник для выбора значения (regions, oktmo, units, tep-catalog).</summary>
    public string? Dictionary { get; private set; }

    public string? Format { get; private set; }

    public string? Hint { get; private set; }

    /// <summary>Группа полей внутри раздела: подзаголовок формы.</summary>
    public string? Group { get; private set; }

    /// <summary>Путь в XML, куда попадает значение: нужен для ошибок валидации.</summary>
    public string? XmlPath { get; private set; }

    public int SortOrder { get; private set; }

    /// <summary>
    /// Условные правила поля из манифеста: JSON-массив
    /// <c>[{ "when": "object.objectKind == 'Linear'", "required": true, "message": "…" }]</c>.
    /// Проверяются контуром <c>rules</c>, а не полевой проверкой.
    /// </summary>
    public string? Rules { get; private set; }

    /// <summary>Нижняя граница числа из манифеста: <c>min</c>.</summary>
    public decimal? Min { get; private set; }

    /// <summary>Верхняя граница числа из манифеста: <c>max</c>.</summary>
    public decimal? Max { get; private set; }

    /// <summary>Предел длины строки из манифеста: <c>maxLength</c>.</summary>
    public int? MaxLength { get; private set; }
}
