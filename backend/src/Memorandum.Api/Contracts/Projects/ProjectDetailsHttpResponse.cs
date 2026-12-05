using Memorandum.Application.Projects.Models;

namespace Memorandum.Api.Contracts.Projects;

/// <summary>Счётчики документов проекта по статусам.</summary>
public sealed record ProjectDocumentsCountHttpResponse(
    int Total,
    int Draft,
    int Verified,
    int HasErrors,
    int Archived)
{
    public static ProjectDocumentsCountHttpResponse From(ProjectDocumentsCountDto dto) =>
        new(dto.Total, dto.Draft, dto.Verified, dto.HasErrors, dto.Archived);
    
    public static ProjectDocumentsCountHttpResponse Mock() => new(Total: 3, Draft: 1, Verified: 1, HasErrors: 0, Archived: 1);
}

/// <summary>Карточка проекта: он сам и счётчики его документов.</summary>
public sealed record ProjectDetailsHttpResponse(
    ProjectHttpResponse Project,
    ProjectDocumentsCountHttpResponse Documents)
{
    public static ProjectDetailsHttpResponse From(ProjectDetailsDto dto) =>
        new(ProjectHttpResponse.From(dto.Project), ProjectDocumentsCountHttpResponse.From(dto.Documents));
}
