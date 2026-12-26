using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Organizations.Models;
using Memorandum.Domain.Common;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Organizations;

namespace Memorandum.Application.Organizations;

/// <summary>
/// Организация пользователя: реквизиты и сотрудники.
/// </summary>
/// <remarks>
/// Реквизиты проверяет домен: ИНН, КПП и ОГРН — только цифры установленной длины,
/// у иностранной организации они очищаются. Поэтому формат не дублируется здесь.
/// </remarks>
public sealed class OrganizationService(
    IOrganizationRepository organizations,
    IUserRepository users,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IOrganizationService
{
    public async Task<Result<OrganizationDetailsDto>> GetAsync(CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(requireOrgAdmin: false, cancellationToken);
        if (access.IsFailure)
            return Result<OrganizationDetailsDto>.Failure(access.Error);

        return Result<OrganizationDetailsDto>.Success(ToDto(access.Value));
    }

    public async Task<Result<OrganizationDetailsDto>> UpdateAsync(
        UpdateOrganizationRequest request,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(requireOrgAdmin: true, cancellationToken);
        if (access.IsFailure)
            return Result<OrganizationDetailsDto>.Failure(access.Error);

        var organization = access.Value;

        try
        {
            // Частичная правка: незаданное поле остаётся прежним.
            organization.ChangeDetails(
                request.Inn ?? organization.Inn,
                request.Kpp ?? organization.Kpp,
                request.Ogrn ?? organization.Ogrn,
                request.Address ?? organization.Address,
                timeProvider.GetUtcNow().UtcDateTime,
                currentUser.Name,
                request.IsForeign ?? organization.IsForeign,
                request.NrsNopriz ?? organization.NrsNopriz,
                request.SelfRegulatoryOrganization ?? organization.SelfRegulatoryOrganization);

            if (request.Name is { } name)
                organization.Rename(name, timeProvider.GetUtcNow().UtcDateTime, currentUser.Name);
        }
        catch (DomainException exception)
        {
            return Result<OrganizationDetailsDto>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        return saved.IsFailure
            ? Result<OrganizationDetailsDto>.Failure(saved.Error)
            : Result<OrganizationDetailsDto>.Success(ToDto(organization));
    }

    public async Task<Result<IReadOnlyList<OrganizationMemberDto>>> GetMembersAsync(
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(requireOrgAdmin: false, cancellationToken);
        if (access.IsFailure)
            return Result<IReadOnlyList<OrganizationMemberDto>>.Failure(access.Error);

        var members = access.Value.Memberships
            .Where(membership => membership.IsActive)
            .OrderBy(membership => membership.User.FullName)
            .Select(membership => new OrganizationMemberDto(
                membership.UserId,
                membership.User.FullName,
                membership.User.Email,
                membership.Role.ToString(),
                membership.Position,
                membership.User.IsActive))
            .ToArray();

        return Result<IReadOnlyList<OrganizationMemberDto>>.Success(members);
    }

    public async Task<Result<OrganizationMemberDto>> UpdateMemberAsync(
        long userId,
        UpdateMemberRequest request,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(requireOrgAdmin: true, cancellationToken);
        if (access.IsFailure)
            return Result<OrganizationMemberDto>.Failure(access.Error);

        var organization = access.Value;
        var membership = organization.Memberships
            .FirstOrDefault(item => item.IsActive && item.UserId == userId);

        if (membership is null)
            return Result<OrganizationMemberDto>.Failure(
                Error.NotFound("Сотрудник организации", userId));

        try
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;

            if (request.Role is { } roleText)
            {
                // [fix(audit-2026-12-26-v2)] Отклоняем произвольные числовые строки вроде "999" через Enum.IsDefined.
                if (!Enum.TryParse<OrganizationRole>(roleText, ignoreCase: true, out var role) || !Enum.IsDefined(role))
                    return Result<OrganizationMemberDto>.Failure(Error.Business(
                        ErrorCodes.Validation,
                        $"Роль: допустимые значения — {string.Join(", ", Enum.GetNames<OrganizationRole>())}."));

                organization.ChangeRole(userId, role, now, currentUser.Name);
            }

            if (request.Position is { } position)
                organization.ChangePosition(userId, position, now, currentUser.Name);
        }
        catch (DomainException exception)
        {
            return Result<OrganizationMemberDto>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        if (saved.IsFailure)
            return Result<OrganizationMemberDto>.Failure(saved.Error);

        return Result<OrganizationMemberDto>.Success(new OrganizationMemberDto(
            membership.UserId,
            membership.User.FullName,
            membership.User.Email,
            membership.Role.ToString(),
            membership.Position,
            membership.User.IsActive));
    }

    public async Task<Result> RemoveMemberAsync(long userId, CancellationToken cancellationToken = default)
    {
        // [fix(audit-2026-12-26)] Возвращаем 404 вместо 500 при userId <= 0.
        if (userId <= 0)
            return Result.Failure(Error.NotFound("Сотрудник организации", userId));

        var access = await ResolveAsync(requireOrgAdmin: true, cancellationToken);
        if (access.IsFailure)
            return Result.Failure(access.Error);

        var organization = access.Value;

        if (organization.Memberships.All(member => !member.IsActive || member.UserId != userId))
            return Result.Failure(Error.NotFound("Сотрудник организации", userId));

        try
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;

            organization.RemoveMember(userId, now, currentUser.Name);

            // Исключённый не должен входить в организацию, где больше не участвует.
            await ClearActiveOrganizationAsync(userId, now, cancellationToken);
        }
        catch (DomainException exception)
        {
            return Result.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        return saved.IsSuccess ? Result.Success() : Result.Failure(saved.Error);
    }

    /// <summary>
    /// Текущая организация исключённого сбрасывается: иначе следующий вход вёл бы
    /// в организацию, где участие уже неактивно.
    /// </summary>
    private async Task ClearActiveOrganizationAsync(
        long userId,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        var user = await users.GetTrackedAsync(userId, cancellationToken);

        if (user is not null)
            user.SetActiveOrganization((long?)null, utcNow, currentUser.Name);
    }

    /// <summary>Организация текущего пользователя вместе с участиями.</summary>
    private async Task<Result<Organization>> ResolveAsync(
        bool requireOrgAdmin,
        CancellationToken cancellationToken)
    {
        if (currentUser.Id is not { } userId)
            return Result<Organization>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        var membership = await organizations.GetActiveMembershipAsync(userId, cancellationToken);

        if (membership is null)
            return Result<Organization>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Пользователь не состоит в организации."));

        if (requireOrgAdmin && !membership.IsOrgAdmin)
            return Result<Organization>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Реквизиты и сотрудников меняет администратор организации."));

        var organization = await organizations.GetForUpdateAsync(membership.OrganizationId, cancellationToken);

        return organization is null
            ? Result<Organization>.Failure(Error.NotFound("Организация", membership.OrganizationId))
            : Result<Organization>.Success(organization);
    }

    private static OrganizationDetailsDto ToDto(Organization organization) =>
        new(
            organization.Id,
            organization.Name,
            organization.Inn,
            organization.Kpp,
            organization.Ogrn,
            organization.Address,
            organization.IsForeign,
            organization.NrsNopriz,
            organization.SelfRegulatoryOrganization,
            organization.IsActive);
}
