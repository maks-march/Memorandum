using Microsoft.EntityFrameworkCore;
using Memorandum.Application.Abstractions;
using Memorandum.Domain.Schemas;

namespace Memorandum.Infrastructure.Persistence.Repositories;

public sealed class SchemaVersionRepository(AppDbContext db)
    : EfRepository<SchemaVersion>(db), ISchemaVersionRepository
{
    public Task<SchemaVersion?> GetByCodeAsync(
        string code,
        CancellationToken cancellationToken = default) =>
        Set.Include(version => version.Fields)
            .FirstOrDefaultAsync(version => version.Code == code, cancellationToken);

    /// <summary>Версия с полями и файлами комплекта: нужна и проверке документа, и каталогу.</summary>
    public Task<SchemaVersion?> GetWithPackageAsync(
        string code,
        CancellationToken cancellationToken = default) =>
        Set.Include(version => version.Fields)
            .Include(version => version.PackageFiles)
            .FirstOrDefaultAsync(version => version.Code == code, cancellationToken);

    /// <summary>Активные версии вместе с полями: импорт XML сверяет пути каталога.</summary>
    public async Task<IReadOnlyList<SchemaVersion>> GetActiveAsync(CancellationToken cancellationToken = default) =>
        await Set.AsNoTracking()
            .Include(version => version.Fields)
            .Where(version => version.IsActive)
            .OrderByDescending(version => version.EffectiveFrom)
            .ThenByDescending(version => version.Code)
            .ToListAsync(cancellationToken);
}
