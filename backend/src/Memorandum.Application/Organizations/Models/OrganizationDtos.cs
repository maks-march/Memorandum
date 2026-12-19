namespace Memorandum.Application.Organizations.Models;

/// <summary>Реквизиты организации: то, что попадает в пояснительную записку.</summary>
/// <remarks>
/// ИНН, КПП и ОГРН у иностранной организации отсутствуют: при
/// <c>IsForeign = true</c> они очищаются доменом.
/// </remarks>
public sealed record OrganizationDetailsDto(
    long Id,
    string Name,
    string? Inn,
    string? Kpp,
    string? Ogrn,
    string? Address,
    bool IsForeign,
    string? NrsNopriz,
    string? SelfRegulatoryOrganization,
    bool IsActive);

/// <summary>Правка реквизитов: незаданное поле остаётся прежним.</summary>
public sealed record UpdateOrganizationRequest(
    string? Name = null,
    string? Inn = null,
    string? Kpp = null,
    string? Ogrn = null,
    string? Address = null,
    bool? IsForeign = null,
    string? NrsNopriz = null,
    string? SelfRegulatoryOrganization = null);

/// <summary>
/// Сотрудник организации в списке: по нему выбирают ответственного за проект
/// и за документ.
/// </summary>
/// <param name="UserId">Идентификатор пользователя.</param>
/// <param name="FullName">ФИО.</param>
/// <param name="Email">Email — по нему сотрудника узнают в списке.</param>
/// <param name="Role">Роль: OrgAdmin, Editor, Viewer.</param>
/// <param name="Position">Должность в этой организации.</param>
/// <param name="IsActive">Учётная запись активна.</param>
public sealed record OrganizationMemberDto(
    long UserId,
    string FullName,
    string Email,
    string Role,
    string? Position,
    bool IsActive);

/// <summary>Изменение роли и должности сотрудника.</summary>
/// <param name="Role">Новая роль; не задана — остаётся прежней.</param>
/// <param name="Position">Новая должность; пустая строка очищает.</param>
public sealed record UpdateMemberRequest(string? Role = null, string? Position = null);
