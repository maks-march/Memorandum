using Memorandum.Application.Common;
using Memorandum.Application.Organizations.Models;

namespace Memorandum.Application.Organizations;

/// <summary>
/// Организация пользователя: реквизиты и сотрудники.
/// </summary>
/// <remarks>
/// Организация всегда берётся из участия вошедшего пользователя — идентификатор
/// в запросе не принимается. Реквизиты правит администратор организации;
/// список сотрудников видят все роли, потому что из него выбирают ответственного.
/// </remarks>
public interface IOrganizationService
{
    Task<Result<OrganizationDetailsDto>> GetAsync(CancellationToken cancellationToken = default);

    Task<Result<OrganizationDetailsDto>> UpdateAsync(
        UpdateOrganizationRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<OrganizationMemberDto>>> GetMembersAsync(
        CancellationToken cancellationToken = default);

    /// <summary>Роль и должность сотрудника: только администратор организации.</summary>
    Task<Result<OrganizationMemberDto>> UpdateMemberAsync(
        long userId,
        UpdateMemberRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Исключение сотрудника из организации: только администратор организации.</summary>
    Task<Result> RemoveMemberAsync(long userId, CancellationToken cancellationToken = default);
}
