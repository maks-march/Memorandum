using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;

namespace Memorandum.Application.Dictionaries;

/// <summary>Чтение справочников: активные элементы, по порядку сортировки.</summary>
public sealed class DictionaryService(IDictionaryRepository dictionaries) : IDictionaryService
{
    public async Task<Result<IReadOnlyList<DictionaryItemDto>>> GetAsync(
        Domain.Dictionaries.DictionaryKind kind,
        string? query = null,
        string? parentCode = null,
        CancellationToken cancellationToken = default)
    {
        var items = await dictionaries.GetActiveAsync(kind, query, parentCode, cancellationToken);

        return Result<IReadOnlyList<DictionaryItemDto>>.Success(
            items
                .Select(item => new DictionaryItemDto(item.Code, item.Name, item.ParentCode))
                .ToArray());
    }
}
