using Microsoft.EntityFrameworkCore;
using Memorandum.Application.Abstractions;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;

namespace Memorandum.Infrastructure.Persistence.Repositories;

public sealed class SchemaVersionRepository(AppDbContext db)
    : EfRepository<SchemaVersion>(db), ISchemaVersionRepository
{
    /// <summary>Встроенные виды в порядке перечня.</summary>
    private static readonly string[] BuiltInKinds =
        [DocumentKinds.ExplanatoryNote, DocumentKinds.Conclusion, DocumentKinds.Assignment];

    public Task<SchemaVersion?> GetByCodeAsync(
        string kind,
        string code,
        CancellationToken cancellationToken = default) =>
        Set.Include(version => version.Fields)
            .Include(version => version.Sections)
            .FirstOrDefaultAsync(version => version.Kind == kind && version.Code == code, cancellationToken);

    /// <summary>Версия с полями и файлами комплекта: нужна и проверке документа, и каталогу.</summary>
    public Task<SchemaVersion?> GetWithPackageAsync(
        string kind,
        string code,
        CancellationToken cancellationToken = default) =>
        Set.Include(version => version.Fields)
            .Include(version => version.Sections)
            .Include(version => version.PackageFiles)
            .FirstOrDefaultAsync(version => version.Kind == kind && version.Code == code, cancellationToken);

    /// <summary>Активные версии вместе с полями: импорт XML сверяет пути каталога.</summary>
    public async Task<IReadOnlyList<SchemaVersion>> GetActiveAsync(
        string? kind = null,
        CancellationToken cancellationToken = default) =>
        await Set.AsNoTracking()
            .Include(version => version.Fields)
            .Include(version => version.Sections)
            .Where(version => version.IsActive)
            .Where(version => kind == null || version.Kind == kind)
            .OrderByDescending(version => version.EffectiveFrom)
            .ThenByDescending(version => version.Code)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<SchemaVersion>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await Set.AsNoTracking()
            .OrderBy(version => version.Kind)
            .ThenByDescending(version => version.EffectiveFrom)
            .ThenBy(version => version.Code)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Виды активных версий: встроенные первыми, дальше по коду. Название берётся
    /// у версии, а если его не задавали — из домена.
    /// </summary>
    public async Task<IReadOnlyList<DocumentKindItem>> GetKindsAsync(
        CancellationToken cancellationToken = default,
        bool includePrivate = true)
    {
        // [fix(audit-2026-12-26-v2)] Скрываем виды, у которых есть только приватные схемы, от обычных пользователей.
        var rows = await Set.AsNoTracking()
            .Where(version => version.IsActive && (includePrivate || version.IsPublic))
            .Select(version => new { version.Kind, version.KindTitle })
            .Distinct()
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(row => row.Kind, StringComparer.OrdinalIgnoreCase)
            .Select(group => new DocumentKindItem(
                group.Key,
                group.Select(row => row.KindTitle).FirstOrDefault(title => !string.IsNullOrWhiteSpace(title))
                ?? DocumentKinds.ToTitle(group.Key)
                ?? group.Key))
            .OrderBy(item => BuiltInRank(item.Code))
            .ThenBy(item => item.Code, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Порядок встроенных видов: в перечне они идут первыми, загруженные — по коду.</summary>
    private static int BuiltInRank(string code)
    {
        var index = Array.FindIndex(
            BuiltInKinds,
            kind => string.Equals(kind, code, StringComparison.OrdinalIgnoreCase));

        return index >= 0 ? index : int.MaxValue;
    }

    public Task<SchemaVersion?> GetDefaultAsync(
        string kind,
        CancellationToken cancellationToken = default) =>
        Set.Include(version => version.Fields)
            .Include(version => version.Sections)
            .FirstOrDefaultAsync(
                version => version.Kind == kind && version.IsDefault && version.IsActive,
                cancellationToken);

    // [fix(audit-2026-12-26)] Проверяет, есть ли у активных (неудалённых) документов проверки/XML-артефакты по этой версии схемы.
    public Task<bool> HasActiveDocumentChecksAsync(long schemaVersionId, CancellationToken cancellationToken = default) =>
        Db.DocumentChecks
            .AsNoTracking()
            .AnyAsync(check => check.SchemaVersionId == schemaVersionId && check.Document.DeletedAt == null, cancellationToken);

    // [fix(backend-schema-delete)] + [fix(audit-2026-12-26)] Удаляет историю проверок (document_checks) ТОЛЬКО для soft-deleted
    // документов и сами soft-deleted документы удаляемой версии схемы, не затрагивая историю и артефакты активных документов.
    public async Task PurgeDeletedReferencesAsync(long schemaVersionId, CancellationToken cancellationToken = default)
    {
        await Db.DocumentChecks
            .Where(check => check.SchemaVersionId == schemaVersionId && check.Document.DeletedAt != null)
            .ExecuteDeleteAsync(cancellationToken);

        await Db.Documents
            .Where(document => document.SchemaVersionId == schemaVersionId && document.DeletedAt != null)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
