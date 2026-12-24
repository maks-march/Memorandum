namespace Memorandum.Api.Contracts.Schemas;

/// <summary>Поле формы из каталога версии схемы.</summary>
/// <param name="FieldId">Идентификатор поля внутри раздела.</param>
/// <param name="Section">Код раздела: object, tep, composition и т. д.</param>
/// <param name="Label">Подпись поля.</param>
/// <param name="Kind">Виджет: String, Text, Number, Date, Boolean, Reference, Table.</param>
/// <param name="Required">Поле обязательное для проверки.</param>
/// <param name="Dictionary">Справочник для Reference и Table.</param>
/// <param name="Format">Формат значения: digits, inn, snils, date.</param>
/// <param name="Hint">Подсказка под полем.</param>
/// <param name="Group">Группа полей внутри раздела.</param>
/// <param name="XmlPath">Куда значение попадает в XML.</param>
/// <param name="SortOrder">Порядок поля в разделе.</param>
/// <param name="Min">Нижняя граница числового поля.</param>
/// <param name="Max">Верхняя граница числового поля.</param>
/// <param name="MaxLength">Максимальная длина строки.</param>
/// <param name="Rules">Условные правила поля из манифеста.</param>
// [fix(form-validation)] Пробрасываем Min, Max, MaxLength и Rules на клиент для валидации диапазонов (координаты, годы, длины).
public sealed record SchemaFieldHttpResponse(
    string FieldId,
    string Section,
    string Label,
    string Kind,
    bool Required,
    string? Dictionary,
    string? Format,
    string? Hint,
    string? Group,
    string? XmlPath,
    int SortOrder,
    decimal? Min = null,
    decimal? Max = null,
    int? MaxLength = null,
    string? Rules = null)
{
    public static SchemaFieldHttpResponse From(
        Memorandum.Application.Schemas.SchemaFieldDto dto) =>
        new(
            dto.FieldId,
            dto.Section,
            dto.Label,
            dto.Kind,
            dto.Required,
            dto.Dictionary,
            dto.Format,
            dto.Hint,
            dto.Group,
            dto.XmlPath,
            dto.SortOrder,
            dto.Min,
            dto.Max,
            dto.MaxLength,
            dto.Rules);

    /// <summary>Моковый каталог полей.</summary>
    public static SchemaFieldHttpResponse Mock(string fieldId = "objectName", string section = "object") =>
        new(
            fieldId,
            section,
            "Наименование объекта",
            "String",
            Required: true,
            Dictionary: null,
            Format: null,
            Hint: null,
            Group: null,
            XmlPath: "/Документ/Объект/Наименование",
            SortOrder: 1);

    /// <summary>Моковый список полей трёх разделов.</summary>
    public static IReadOnlyList<SchemaFieldHttpResponse> MockList() =>
        [
            Mock(),
            Mock("oktmoCode", "object") with { Label = "Код ОКТМО", Dictionary = "oktmo" },
            Mock("rows", "tep") with { Label = "Показатели", Kind = "Table", Dictionary = "tep-catalog" },
            Mock("documents", "composition") with { Label = "Состав документации", Kind = "Table" },
        ];
}
