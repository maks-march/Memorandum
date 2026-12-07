using Memorandum.Application.Projects.Models;

namespace Memorandum.Api.Contracts.Projects;

/// <summary>Создание проекта: <c>POST /api/v1/projects</c>.</summary>
/// <param name="Name">Наименование проекта, обязательно.</param>
/// <param name="ObjectName">Наименование объекта капитального строительства, обязательно.</param>
/// <param name="WorkType">Вид работ: Construction, Reconstruction, MajorRepair, Demolition.</param>
/// <param name="ObjectKind">Тип объекта: Linear, Industrial, NonIndustrial.</param>
/// <param name="AddressText">Адрес (местоположение) объекта.</param>
/// <param name="Code">Шифр проекта в организации.</param>
/// <param name="RegionCode">Код субъекта РФ: две цифры.</param>
/// <param name="OktmoCode">Код ОКТМО: 8 или 11 цифр.</param>
/// <param name="OktmoName">Наименование ОКТМО.</param>
/// <param name="ResponsibleUserId">Ответственный: сотрудник организации.</param>
public sealed record CreateProjectHttpRequest(
    string? Name,
    string? ObjectName,
    string? WorkType,
    string? ObjectKind,
    string? AddressText = null,
    string? Code = null,
    string? RegionCode = null,
    string? OktmoCode = null,
    string? OktmoName = null,
    long? ResponsibleUserId = null)
{
    public CreateProjectRequest ToRequest() =>
        new(Name, ObjectName, WorkType, ObjectKind, AddressText, Code, RegionCode, OktmoCode, OktmoName, ResponsibleUserId);
}

/// <summary>Правка карточки проекта: <c>PATCH /api/v1/projects/{id}</c>.</summary>
/// <remarks>
/// Частичная правка: незаданное поле остаётся прежним, пустая строка очищает
/// необязательное значение. Организация и архив меняются отдельными путями.
/// </remarks>
public sealed record UpdateProjectHttpRequest(
    string? Name = null,
    string? ObjectName = null,
    string? WorkType = null,
    string? ObjectKind = null,
    string? AddressText = null,
    string? Code = null,
    string? RegionCode = null,
    string? OktmoCode = null,
    string? OktmoName = null,
    long? ResponsibleUserId = null)
{
    public UpdateProjectRequest ToRequest() =>
        new(Name, ObjectName, WorkType, ObjectKind, AddressText, Code, RegionCode, OktmoCode, OktmoName, ResponsibleUserId);
}
