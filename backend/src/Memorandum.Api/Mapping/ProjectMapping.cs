using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts;
using Memorandum.Api.Contracts.Projects;
using Memorandum.Application.Projects.Models;

namespace Memorandum.Api.Mapping;

/// <summary>Привязка запроса и ответа списка проектов к контракту.</summary>
internal static class ProjectMapping
{
    public static ProjectPageRequest ToRequest(this ProjectPageQuery query) =>
        new(
            Search: query.Q,
            Archived: query.Archived,
            ResponsibleId: query.ResponsibleId,
            WorkType: query.WorkType,
            Page: query.Page ?? 1,
            PageSize: query.PageSize ?? 20);

    public static PagedHttpResponse<ProjectHttpResponse> ToResponse(this ProjectPageDto page) =>
        new(
            page.Items.Select(ProjectHttpResponse.From).ToArray(),
            page.Total,
            page.Page,
            page.PageSize);
}

/// <summary>Параметры query-строки списка проектов.</summary>
/// <remarks>
/// Отдельный тип нужен, чтобы отсутствие <c>page</c> отличалось от нуля:
/// значения по умолчанию подставляются в одном месте — в <c>ToRequest</c>.
/// </remarks>
public sealed record ProjectPageQuery(
    string? Q,
    bool? Archived,
    long? ResponsibleId,
    string? WorkType,
    int? Page,
    int? PageSize);
