using Microsoft.EntityFrameworkCore;
using Memorandum.Application.Abstractions;
using Memorandum.Domain.Organizations;
using Memorandum.Domain.Users;

namespace Memorandum.Infrastructure.Persistence.Repositories;

public sealed class UserRepository(AppDbContext db) : EfRepository<User>(db), IUserRepository
{
    public Task<bool> ExistsByNormalizedEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        Set.AnyAsync(user => user.NormalizedEmail == normalizedEmail, cancellationToken);

    /// <summary>Отслеживаемый: сценарий входа может менять состояние пользователя.</summary>
    public Task<User?> GetByNormalizedEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        Set.FirstOrDefaultAsync(user => user.NormalizedEmail == normalizedEmail, cancellationToken);

    /// <summary>Отслеживаемый пользователь для сценариев, которые меняют состояние.</summary>
    public Task<User?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default) =>
        Set.FirstOrDefaultAsync(user => user.Id == id, cancellationToken);

    /// <summary>Отслеживаемый пользователь по идентификатору: админка сервиса меняет признак роли.</summary>
    public Task<User?> GetTrackedAsync(long id, CancellationToken cancellationToken = default) =>
        Set.FirstOrDefaultAsync(user => user.Id == id, cancellationToken);

    /// <summary>Профиль на показ: без попадания в change tracker.</summary>
    public async Task<IReadOnlyDictionary<long, string>> GetFullNamesAsync(
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken = default) =>
        await Set.AsNoTracking()
            .Where(user => ids.Contains(user.Id))
            .Select(user => new { user.Id, user.FullName })
            .ToDictionaryAsync(item => item.Id, item => item.FullName, cancellationToken);

    /// <summary>
    /// Перечень пользователей с участием: организация берётся та, что выбрана
    /// пользователем, — её же показывает шапка сервиса.
    /// </summary>
    public async Task<IReadOnlyList<UserAdminItem>> GetAdminListAsync(
        string? search,
        long? organizationId,
        string? role,
        bool? isActive,
        CancellationToken cancellationToken = default)
    {
        var query = Set.AsNoTracking();

        if (search is { Length: > 0 } needle)
        {
            // [fix(audit-2026-12-26-v2)] Экранируем спецсимволы ILIKE (%, _, \) так же, как в DocumentRepository.
            var escaped = needle.Trim()
                .Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal);
            var pattern = $"%{escaped}%";
            query = query.Where(user =>
                EF.Functions.ILike(user.FullName, pattern) || EF.Functions.ILike(user.Email, pattern));
        }

        if (isActive is { } active)
            query = query.Where(user => user.IsActive == active);

        // Роль и организация — свойства участия, поэтому фильтры применяются к нему.
        var memberships = Db.Memberships.AsNoTracking().Where(membership => membership.IsActive);

        if (organizationId is { } selected)
            query = query.Where(user => user.ActiveOrganizationId == selected);

        if (role is { Length: > 0 })
        {
            if (!Enum.TryParse<OrganizationRole>(role, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
                return [];

            query = query.Where(user => memberships.Any(membership =>
                membership.UserId == user.Id
                && membership.OrganizationId == user.ActiveOrganizationId
                && membership.Role == parsed));
        }

        return await query
            .OrderBy(user => user.FullName)
            .Select(user => new UserAdminItem(
                user.Id,
                user.FullName,
                user.Email,
                user.ActiveOrganizationId,
                Db.Organizations
                    .Where(organization => organization.Id == user.ActiveOrganizationId)
                    .Select(organization => organization.Name)
                    .FirstOrDefault(),
                memberships
                    .Where(membership => membership.UserId == user.Id
                                         && membership.OrganizationId == user.ActiveOrganizationId)
                    .Select(membership => membership.Role.ToString())
                    .FirstOrDefault(),
                user.IsActive,
                user.IsServiceAdmin,
                user.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public override Task<User?> GetByIdAsync(long id, CancellationToken cancellationToken = default) =>
        Set.AsNoTracking().FirstOrDefaultAsync(user => user.Id == id, cancellationToken);
}
