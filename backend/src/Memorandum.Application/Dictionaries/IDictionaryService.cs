using Memorandum.Application.Common;
using Memorandum.Domain.Dictionaries;

namespace Memorandum.Application.Dictionaries;

/// <summary>Элемент справочника в ответе сценария.</summary>
/// <param name="Code">Код элемента: код региона, ОКТМО, обозначение единицы.</param>
/// <param name="Name">Наименование для подписи.</param>
/// <param name="ParentCode">Вышестоящий элемент: регион для ОКТМО, тип объекта для ТЭП.</param>
public sealed record DictionaryItemDto(string Code, string Name, string? ParentCode);

/// <summary>
/// Справочники, которые подставляются в форму: регионы, ОКТМО, единицы, каталог ТЭП.
/// </summary>
/// <remarks>
/// Только чтение: справочники наполняются загрузкой файлов, а не через API.
/// Пустая таблица справочника — не ошибка: экран покажет пустой список.
/// </remarks>
public interface IDictionaryService
{
    Task<Result<IReadOnlyList<DictionaryItemDto>>> GetAsync(
        DictionaryKind kind,
        string? query = null,
        string? parentCode = null,
        CancellationToken cancellationToken = default);
}
