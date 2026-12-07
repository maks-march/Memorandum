using Memorandum.Application.Organizations.Models;

namespace Memorandum.Api.Contracts.Organizations;

/// <summary>Реквизиты организации: <c>GET /api/v1/organizations/current</c>.</summary>
public sealed record OrganizationDetailsHttpResponse(
    long Id,
    string Name,
    string? Inn,
    string? Kpp,
    string? Ogrn,
    string? Address,
    bool IsForeign,
    string? NrsNopriz,
    string? SelfRegulatoryOrganization,
    bool IsActive)
{
    public static OrganizationDetailsHttpResponse From(OrganizationDetailsDto dto) =>
        new(dto.Id, dto.Name, dto.Inn, dto.Kpp, dto.Ogrn, dto.Address,
            dto.IsForeign, dto.NrsNopriz, dto.SelfRegulatoryOrganization, dto.IsActive);
}

/// <summary>Правка реквизитов: незаданное поле остаётся прежним.</summary>
public sealed record UpdateOrganizationHttpRequest(
    string? Name = null,
    string? Inn = null,
    string? Kpp = null,
    string? Ogrn = null,
    string? Address = null,
    bool? IsForeign = null,
    string? NrsNopriz = null,
    string? SelfRegulatoryOrganization = null)
{
    public UpdateOrganizationRequest ToRequest() =>
        new(Name, Inn, Kpp, Ogrn, Address, IsForeign, NrsNopriz, SelfRegulatoryOrganization);
}

/// <summary>Сотрудник организации.</summary>
public sealed record OrganizationMemberHttpResponse(
    long UserId,
    string FullName,
    string Email,
    string Role,
    string? Position,
    bool IsActive)
{
    public static OrganizationMemberHttpResponse From(OrganizationMemberDto dto) =>
        new(dto.UserId, dto.FullName, dto.Email, dto.Role, dto.Position, dto.IsActive);
}

/// <summary>Изменение роли и должности сотрудника.</summary>
public sealed record UpdateMemberHttpRequest(string? Role = null, string? Position = null)
{
    public UpdateMemberRequest ToRequest() => new(Role, Position);
}
