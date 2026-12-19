namespace Memorandum.Application.Projects.Models;

/// <summary>Создание проекта: поля карточки из формы «Новый проект».</summary>
/// <remarks>
/// <c>WorkType</c> и <c>ObjectKind</c> приходят строкой и разбираются доменом:
/// неизвестное значение — ошибка валидации (<c>VALIDATION</c>), а не 500.
/// <c>ResponsibleUserId</c> необязателен: ответственного можно назначить позже.
/// </remarks>
public sealed record CreateProjectRequest(
    string? Name,
    string? ObjectName,
    string? WorkType,
    string? ObjectKind,
    string? AddressText = null,
    string? Code = null,
    string? RegionCode = null,
    string? OktmoCode = null,
    string? OktmoName = null,
    long? ResponsibleUserId = null);

/// <summary>
/// Правка карточки проекта. Незаданное поле (<c>null</c>) остаётся прежним,
/// пустая строка очищает необязательное значение.
/// </summary>
/// <remarks>
/// Частичная правка важна интерфейсу: редактор карточки отправляет только изменённые
/// поля, и «не прислали» не должно означать «стереть». Организация и архив
/// меняются отдельными операциями и здесь не принимаются.
/// </remarks>
public sealed record UpdateProjectRequest(
    string? Name = null,
    string? ObjectName = null,
    string? WorkType = null,
    string? ObjectKind = null,
    string? AddressText = null,
    string? Code = null,
    string? RegionCode = null,
    string? OktmoCode = null,
    string? OktmoName = null,
    long? ResponsibleUserId = null);

/// <summary>
/// Участник проекта: сотрудник, допущенный к работе с проектом.
/// </summary>
/// <param name="UserId">Идентификатор сотрудника.</param>
/// <param name="FullName">ФИО.</param>
/// <param name="Role">Роль в организации — по ней интерфейс решает, что показывать.</param>
/// <param name="IsResponsible">Этот сотрудник — ответственный за проект.</param>
public sealed record ProjectMemberDto(long UserId, string FullName, string Role, bool IsResponsible);
