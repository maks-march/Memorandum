using Memorandum.Domain.Users;
using Memorandum.Domain.Organizations;

namespace Memorandum.Application.Auth;

/// <summary>Профиль, который возвращается после регистрации. Секретов здесь нет.</summary>
public sealed record AuthUserDto(
    long Id, string Email, string FullName, long? OrganizationId,
    string? OrganizationName, OrganizationRole? Role)
{
    public static AuthUserDto From(User user, Organization? organization, OrganizationRole? role) =>
        new(user.Id, user.Email, user.FullName, organization?.Id, organization?.Name, role);
}
