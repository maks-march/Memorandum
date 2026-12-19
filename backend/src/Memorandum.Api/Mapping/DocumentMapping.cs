using Memorandum.Api.Contracts;
using Memorandum.Api.Contracts.Documents;
using Memorandum.Application.Documents.Models;

namespace Memorandum.Api.Mapping;

/// <summary>Привязка параметров и ответов документов к контракту.</summary>
internal static class DocumentMapping
{
    public static DocumentPageRequest ToRequest(this DocumentPageQuery query, long? projectId = null) =>
        new(
            Search: query.Q,
            ProjectId: projectId ?? query.ProjectId,
            Status: query.Status,
            SchemaCode: query.SchemaCode,
            AuthorId: query.AuthorId,
            Archived: query.Archived,
            Sort: query.Sort,
            Page: query.Page ?? 1,
            PageSize: query.PageSize ?? 20);

    public static PagedHttpResponse<DocumentHttpResponse> ToResponse(this DocumentPageDto page) =>
        new(
            page.Items.Select(DocumentHttpResponse.From).ToArray(),
            page.Total,
            page.Page,
            page.PageSize);
}

/// <summary>Параметры query-строки списка документов.</summary>
/// <remarks>
/// Отсутствие параметра отличается от нуля: значения по умолчанию подставляются
/// в одном месте — в <c>ToRequest</c>.
/// </remarks>
public sealed record DocumentPageQuery(
    string? Q,
    long? ProjectId,
    string? Status,
    string? SchemaCode,
    long? AuthorId,
    bool? Archived,
    string? Sort,
    int? Page,
    int? PageSize);
