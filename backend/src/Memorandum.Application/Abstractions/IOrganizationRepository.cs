using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Organizations;

namespace Memorandum.Application.Abstractions;

/// <summary>Активное участие пользователя: организация и его роль в ней.</summary>
public sealed record ActiveMembership(
    long OrganizationId,
    string OrganizationName,
    OrganizationRole Role,
    string? Position)
{
    /// <summary>Читать данные организации может любая роль, включая наблюдателя.</summary>
    public bool CanRead => Role is OrganizationRole.OrgAdmin or OrganizationRole.Editor or OrganizationRole.Viewer;

    /// <summary>Менять проекты и документы может администратор и редактор.</summary>
    public bool CanWrite => Role is OrganizationRole.OrgAdmin or OrganizationRole.Editor;

    /// <summary>Приглашения и роли сотрудников — только администратор организации.</summary>
    public bool IsOrgAdmin => Role == OrganizationRole.OrgAdmin;
}

/// <summary>Организация в админском перечне: реквизиты и счётчики в одной строке.</summary>
public sealed record OrganizationAdminItem(
    long Id,
    string Name,
    string? AdminName,
    bool IsActive,
    int MembersCount,
    int ProjectsCount,
    int DocumentsCount);

public interface IOrganizationRepository : IRepository<Organization>
{
    /// <summary>Все организации со счётчиками: админский перечень.</summary>
    Task<IReadOnlyList<OrganizationAdminItem>> GetAdminListAsync(
        CancellationToken cancellationToken = default);

    /// <summary>Участие в организации, выбранной пользователем как текущая.</summary>
    Task<ActiveMembership?> GetActiveMembershipAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>Организация по названию: сиды и импорт не заводят вторую такую же.</summary>
    Task<Organization?> FindByNameAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Роли сотрудников в организации: по ним интерфейс показывает участников.</summary>
    Task<IReadOnlyDictionary<long, OrganizationRole>> GetRolesAsync(
        long organizationId,
        IReadOnlyCollection<long> userIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Организация с участиями и пользователями: список сотрудников и правка ролей
    /// идут через агрегат, которому нужны его члены.
    /// </summary>
    Task<Organization?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default);
}
