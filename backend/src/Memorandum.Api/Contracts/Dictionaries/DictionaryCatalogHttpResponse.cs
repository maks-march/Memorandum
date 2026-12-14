namespace Memorandum.Api.Contracts.Dictionaries;

/// <summary>Словарь в каталоге: код, подпись, источник значений и количество.</summary>
/// <param name="Code">Код словаря: <c>land-categories</c>, <c>regions</c>.</param>
/// <param name="Name">Наименование для подписи.</param>
/// <param name="Source">Источник: <c>xsd</c>, <c>domain</c> или <c>service</c>.</param>
/// <param name="ItemsCount">Сколько значений доступно.</param>
public sealed record DictionaryCatalogItemHttpResponse(string Code, string Name, string Source, int ItemsCount)
{
    public static DictionaryCatalogItemHttpResponse From(
        Application.Dictionaries.DictionaryCatalogItemDto dto) =>
        new(dto.Code, dto.Name, dto.Source, dto.ItemsCount);
}

/// <summary>Значение словаря: код, подпись, вышестоящий элемент и порядок.</summary>
/// <param name="Code">Код значения.</param>
/// <param name="Name">Подпись значения.</param>
/// <param name="ParentCode">Вышестоящее значение: регион для ОКТМО, тип объекта для ТЭП.</param>
/// <param name="SortOrder">Порядок в списке.</param>
public sealed record DictionaryValueHttpResponse(string Code, string Name, string? ParentCode, int SortOrder)
{
    public static DictionaryValueHttpResponse From(Application.Dictionaries.DictionaryValueDto dto) =>
        new(dto.Code, dto.Name, dto.ParentCode, dto.SortOrder);
}
