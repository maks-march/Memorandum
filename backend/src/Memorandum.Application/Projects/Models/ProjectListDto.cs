namespace Memorandum.Application.Projects.Models;

/// <summary>Ответственный проекта: имя показывается в списке и карточке.</summary>
public sealed record ProjectResponsibleDto(long Id, string FullName);

/// <summary>Строка списка проектов.</summary>
public sealed record ProjectListItemDto(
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
    ProjectResponsibleDto? Responsible,
    bool IsArchived,
    int DocumentsCount,
    DateTime CreatedAt);

/// <summary>Страница списка: позиции и общее количество по фильтру.</summary>
public sealed record ProjectPageDto(
    IReadOnlyList<ProjectListItemDto> Items,
    int Total,
    int Page,
    int PageSize);

/// <summary>Счётчики документов проекта по статусам.</summary>
public sealed record ProjectDocumentsCountDto(int Total, int Draft, int Verified, int HasErrors, int Archived);

/// <summary>Карточка проекта: сам проект и счётчики его документов.</summary>
public sealed record ProjectDetailsDto(ProjectListItemDto Project, ProjectDocumentsCountDto Documents);
