using Memorandum.Domain.Dictionaries;

namespace Memorandum.Application.Abstractions;

/// <summary>Чтение справочников: только активные элементы.</summary>
public interface IDictionaryRepository
{
    /// <summary>
    /// Элементы вида справочника по порядку сортировки.
    /// </summary>
    /// <param name="kind">Вид справочника.</param>
    /// <param name="query">Поиск по коду или наименованию (без учёта регистра).</param>
    /// <param name="parentCode">Фильтр по вышестоящему элементу: регион для ОКТМО.</param>
    Task<IReadOnlyList<Dictionary>> GetActiveAsync(
        DictionaryKind kind,
        string? query = null,
        string? parentCode = null,
        CancellationToken cancellationToken = default);
}
