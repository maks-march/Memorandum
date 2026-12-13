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

    public Task<SchemaVersion?> GetWithPackageAsync(
        string code,
        CancellationToken cancellationToken = default) =>
        Set.Include(version => version.PackageFiles)
            .FirstOrDefaultAsync(version => version.Code == code, cancellationToken);

    public async Task<IReadOnlyList<SchemaVersion>> GetActiveAsync(CancellationToken cancellationToken = default) =>
        await Set.AsNoTracking()
            .Where(version => version.IsActive)
            .OrderByDescending(version => version.EffectiveFrom)
            .ThenByDescending(version => version.Code)
            .ToListAsync(cancellationToken);
}
