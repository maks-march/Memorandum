using Memorandum.Application.Projects.Models;

namespace Memorandum.Api.Contracts.Projects;

/// <summary>Ответственный в карточке проекта: id и ФИО.</summary>
public sealed record UserRefHttpResponse(long Id, string FullName)
{
    public static UserRefHttpResponse From(ProjectResponsibleDto dto) => new(dto.Id, dto.FullName);
}

/// <summary>Строка списка проектов; поля — как в макете и контракте.</summary>
/// <remarks>
/// <c>workType</c> и <c>objectKind</c> — коды домена, подписи строит интерфейс.
/// Имя ответственного денормализовано: иначе фронту пришлось бы искать его отдельно.
/// </remarks>
public sealed record ProjectHttpResponse(
    long Id,
    string Name,
    string ObjectName,
    string WorkType,
    string ObjectKind,
    string? AddressText,
    string? RegionCode,
    string? OktmoCode,
    string? OktmoName,
    string? Code,
    UserRefHttpResponse? Responsible,
    bool IsArchived,
    int DocumentsCount,
    DateTime CreatedAt)
{
    public static ProjectHttpResponse From(ProjectListItemDto dto) =>
        new(
            dto.Id,
            dto.Name,
            dto.ObjectName,
            dto.WorkType,
            dto.ObjectKind,
            dto.AddressText,
            dto.RegionCode,
            dto.OktmoCode,
            dto.OktmoName,
            dto.Code,
            dto.Responsible is null ? null : UserRefHttpResponse.From(dto.Responsible),
            dto.IsArchived,
            dto.DocumentsCount,
            dto.CreatedAt);
}
