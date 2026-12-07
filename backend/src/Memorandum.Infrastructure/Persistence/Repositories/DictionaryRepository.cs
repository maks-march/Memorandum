using Microsoft.EntityFrameworkCore;
using Memorandum.Application.Abstractions;
using Memorandum.Domain.Dictionaries;

namespace Memorandum.Infrastructure.Persistence.Repositories;

public sealed class DictionaryRepository(AppDbContext db) : IDictionaryRepository
{
    public async Task<IReadOnlyList<Dictionary>> GetActiveAsync(
        DictionaryKind kind,
        string? query = null,
        string? parentCode = null,
        CancellationToken cancellationToken = default)
    {
        var items = db.Dictionaries
            .AsNoTracking()
            .Where(item => item.Kind == kind && item.IsActive);

        if (!string.IsNullOrWhiteSpace(parentCode))
            items = items.Where(item => item.ParentCode == parentCode);

        if (!string.IsNullOrWhiteSpace(query))
        {
            var pattern = $"%{Escape(query.Trim())}%";
            items = items.Where(item =>
                EF.Functions.ILike(item.Code, pattern) || EF.Functions.ILike(item.Name, pattern));
        }

        return await items
            .OrderBy(item => item.SortOrder)
            .ThenBy(item => item.Name)
            .ToListAsync(cancellationToken);
    }

    // ILIKE считает «%» и «_» шаблонами: введённые пользователем символы ищутся буквально.
    private static string Escape(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
