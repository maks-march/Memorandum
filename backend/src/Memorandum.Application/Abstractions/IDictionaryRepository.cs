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

    /// <summary>Все значения справочников схемы: по ним считается каталог словарей.</summary>
    Task<IReadOnlyList<Dictionary>> GetReferencesAsync(CancellationToken cancellationToken = default);

    /// <summary>Значения одного справочника схемы: без фильтра активности — синхронизация видит все.</summary>
    Task<IReadOnlyList<Dictionary>> GetByReferenceAsync(
        string referenceCode,
        string? version = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Значения справочников схемы одной версии: по ним считается каталог и набор
    /// значений при миграции. Без активного фильтра — выключенные тоже в счёте.
    /// </summary>
    Task<IReadOnlyList<Dictionary>> GetReferencesAsync(
        string? version = null,
        CancellationToken cancellationToken = default);

    Task AddAsync(Dictionary item, CancellationToken cancellationToken = default);

    /// <summary>Удаление значения: устаревшие значения справочника схемы не хранятся.</summary>
    void Remove(Dictionary item);
}
