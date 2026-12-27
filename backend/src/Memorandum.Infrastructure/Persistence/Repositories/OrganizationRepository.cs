using Microsoft.EntityFrameworkCore;
using Memorandum.Application.Abstractions;
using Memorandum.Domain.Organizations;

namespace Memorandum.Infrastructure.Persistence.Repositories;

public sealed class OrganizationRepository(AppDbContext db) : EfRepository<Organization>(db), IOrganizationRepository
{
    public Task<ActiveMembership?> GetActiveMembershipAsync(
        long userId,
        CancellationToken cancellationToken = default) =>
        (from user in Db.Users.AsNoTracking()
         join membership in Db.Memberships.AsNoTracking() on user.ActiveOrganizationId equals membership.OrganizationId
         join organization in Db.Organizations.AsNoTracking() on membership.OrganizationId equals organization.Id
         // [fix(audit-2026-12-26-v2)] Деактивированная организация не даёт активного участия.
         where user.Id == userId && membership.UserId == userId && membership.IsActive && organization.IsActive
         select new ActiveMembership(organization.Id, organization.Name, membership.Role, membership.Position))
        .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<long, OrganizationRole>> GetRolesAsync(
        long organizationId,
        IReadOnlyCollection<long> userIds,
        CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0)
            return new Dictionary<long, OrganizationRole>();

        return await Db.Memberships
            .AsNoTracking()
            .Where(membership => membership.OrganizationId == organizationId
                                 && membership.IsActive
                                 && userIds.Contains(membership.UserId))
            .ToDictionaryAsync(membership => membership.UserId, membership => membership.Role, cancellationToken);
    }

    public async Task<IReadOnlyList<OrganizationAdminItem>> GetAdminListAsync(
        CancellationToken cancellationToken = default) =>
        await Db.Organizations
            .AsNoTracking()
            .OrderBy(organization => organization.Name)
            .Select(organization => new OrganizationAdminItem(
                organization.Id,
                organization.Name,
                // Администратор организации — подпись в перечне: роль и активность участия.
                Db.Memberships
                    .Where(membership => membership.OrganizationId == organization.Id
                                         && membership.IsActive
                                         && membership.Role == OrganizationRole.OrgAdmin)
                    .Select(membership => membership.User.FullName)
                    .FirstOrDefault(),
                organization.IsActive,
                Db.Memberships.Count(membership => membership.OrganizationId == organization.Id && membership.IsActive),
                Db.Projects.Count(project => project.OrganizationId == organization.Id),
                Db.Documents.Count(document => document.OrganizationId == organization.Id && document.DeletedAt == null)))
            .ToListAsync(cancellationToken);

    public Task<Organization?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default) =>
        Set.Include(organization => organization.Memberships)
            .ThenInclude(membership => membership.User)
            .FirstOrDefaultAsync(organization => organization.Id == id, cancellationToken);

    public Task<Organization?> FindByNameAsync(string name, CancellationToken cancellationToken = default) =>
        Set.Include(organization => organization.Memberships)
            .FirstOrDefaultAsync(organization => organization.Name == name, cancellationToken);

    public override Task<Organization?> GetByIdAsync(long id, CancellationToken cancellationToken = default) =>
        Set.Include(organization => organization.Memberships)
            .FirstOrDefaultAsync(organization => organization.Id == id, cancellationToken);
}
