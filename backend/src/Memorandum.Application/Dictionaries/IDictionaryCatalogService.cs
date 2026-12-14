using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Domain.Common;
using Memorandum.Domain.Dictionaries;

namespace Memorandum.Application.Dictionaries;

/// <summary>Словарь в каталоге: код, подпись и количество значений.</summary>
/// <param name="Code">Код словаря: <c>land-categories</c>, <c>regions</c>.</param>
/// <param name="Name">Наименование для подписи группы в форме.</param>
/// <param name="Source">Источник: <c>xsd</c> — из версии схемы, <c>domain</c> — из кода, <c>service</c> — таблица сервиса.</param>
/// <param name="ItemsCount">Сколько значений сейчас доступно.</param>
public sealed record DictionaryCatalogItemDto(string Code, string Name, string Source, int ItemsCount);

/// <summary>Значение словаря в ответе: код, подпись, вышестоящий элемент и порядок.</summary>
/// <param name="Code">Код значения: он попадает в документ.</param>
/// <param name="Name">Подпись значения в списке.</param>
/// <param name="ParentCode">Вышестоящее значение: регион для ОКТМО, тип объекта для ТЭП.</param>
/// <param name="SortOrder">Порядок в списке.</param>
public sealed record DictionaryValueDto(string Code, string Name, string? ParentCode, int SortOrder);

/// <summary>
/// Единый каталог словарей формы: общие справочники сервиса, словари домена
/// и значения, которые приносит версия схемы.
/// </summary>
/// <remarks>
/// Словари <c>xsd</c> привязаны к версии схемы: у 01.06 и 01.07 значения отличаются,
/// поэтому запрос принимает <c>schemaCode</c>, а <c>ETag</c> считается по составу
/// значений — при перезагрузке комплекта клиент получит новый список.
/// </remarks>
public interface IDictionaryCatalogService
{
    Task<Result<IReadOnlyList<DictionaryCatalogItemDto>>> GetCatalogAsync(
        CancellationToken cancellationToken = default);

    Task<Result<(IReadOnlyList<DictionaryValueDto> Items, string ETag)>> GetValuesAsync(
        string code,
        string? schemaCode = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Синхронизация значений XSD с версией схемы: выполняется при загрузке комплекта.
    /// Возвращает число значений, которые попали в справочник.
    /// </summary>
    Task<int> SyncAsync(
        string schemaCode,
        IReadOnlyList<Schemas.SchemaDictionaryValue> values,
        string? updatedBy,
        CancellationToken cancellationToken = default);
}
