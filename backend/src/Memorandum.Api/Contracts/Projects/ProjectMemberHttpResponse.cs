namespace Memorandum.Api.Contracts.Projects;

/// <summary>Участник проекта: сотрудник, допущенный к работе с проектом.</summary>
/// <param name="UserId">Идентификатор сотрудника.</param>
/// <param name="FullName">ФИО для списка выбора.</param>
/// <param name="Role">Роль в организации: OrgAdmin, Editor, Viewer.</param>
/// <param name="IsResponsible">Сотрудник — ответственный за проект.</param>
public sealed record ProjectMemberHttpResponse(
    long UserId,
    string FullName,
    string Role,
    bool IsResponsible)
{
    public static ProjectMemberHttpResponse From(
        Memorandum.Application.Projects.Models.ProjectMemberDto dto) =>
        new(dto.UserId, dto.FullName, dto.Role, dto.IsResponsible);
}
