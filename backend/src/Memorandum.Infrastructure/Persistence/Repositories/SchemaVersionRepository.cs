using Microsoft.EntityFrameworkCore;
using Memorandum.Application.Abstractions;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;

namespace Memorandum.Infrastructure.Persistence.Repositories;

public sealed class SchemaVersionRepository(AppDbContext db)
    : EfRepository<SchemaVersion>(db), ISchemaVersionRepository
{
    public Task<SchemaVersion?> GetByCodeAsync(
        DocumentKind kind,
        string code,
        CancellationToken cancellationToken = default) =>
        Set.Include(version => version.Fields)
            .Include(version => version.Sections)
            .FirstOrDefaultAsync(version => version.Kind == kind && version.Code == code, cancellationToken);

    /// <summary>Версия с полями и файлами комплекта: нужна и проверке документа, и каталогу.</summary>
    public Task<SchemaVersion?> GetWithPackageAsync(
        DocumentKind kind,
        string code,
        CancellationToken cancellationToken = default) =>
        Set.Include(version => version.Fields)
            .Include(version => version.Sections)
            .Include(version => version.PackageFiles)
            .FirstOrDefaultAsync(version => version.Kind == kind && version.Code == code, cancellationToken);

    /// <summary>Активные версии вместе с полями: импорт XML сверяет пути каталога.</summary>
    public async Task<IReadOnlyList<SchemaVersion>> GetActiveAsync(
        DocumentKind? kind = null,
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

    public Task<SchemaVersion?> GetDefaultAsync(
        DocumentKind kind,
        CancellationToken cancellationToken = default) =>
        Set.Include(version => version.Fields)
            .Include(version => version.Sections)
            .FirstOrDefaultAsync(
                version => version.Kind == kind && version.IsDefault && version.IsActive,
                cancellationToken);
}
