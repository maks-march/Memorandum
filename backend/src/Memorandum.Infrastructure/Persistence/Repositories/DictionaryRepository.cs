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

    public async Task<IReadOnlyList<Dictionary>> GetReferencesAsync(CancellationToken cancellationToken = default) =>
        await db.Dictionaries
            // [fix(audit-2026-12-26-v2)] Списки справочников читаются без изменений — отключаем change tracking.
            .AsNoTracking()
            .Where(item => item.ReferenceCode != null)
            .OrderBy(item => item.ReferenceCode)
            .ThenBy(item => item.SortOrder)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Dictionary>> GetReferencesAsync(
        string? version = null,
        CancellationToken cancellationToken = default)
    {
        var items = db.Dictionaries
            .AsNoTracking()
            .Where(item => item.ReferenceCode != null);

        if (!string.IsNullOrWhiteSpace(version))
            items = items.Where(item => item.Version == version);

        return await items
            .OrderBy(item => item.ReferenceCode)
            .ThenBy(item => item.SortOrder)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Dictionary>> GetByReferenceAsync(
        string referenceCode,
        string? version = null,
        CancellationToken cancellationToken = default)
    {
        var items = db.Dictionaries.Where(item => item.ReferenceCode == referenceCode);

        if (!string.IsNullOrWhiteSpace(version))
            items = items.Where(item => item.Version == version);

        return await items
            .OrderBy(item => item.SortOrder)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(Dictionary item, CancellationToken cancellationToken = default) =>
        await db.Dictionaries.AddAsync(item, cancellationToken);

    public void Remove(Dictionary item) => db.Dictionaries.Remove(item);

    // ILIKE считает «%» и «_» шаблонами: введённые пользователем символы ищутся буквально.
    private static string Escape(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
