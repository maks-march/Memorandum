namespace Memorandum.Application.Documents.Models;

/// <summary>Запрос списка документов: фильтры макета «Все документы» плюс пагинация.</summary>
public sealed record DocumentPageRequest(
    string? Search = null,
    long? ProjectId = null,
    string? Status = null,
    string? SchemaCode = null,
    long? AuthorId = null,
    bool? Archived = null,
    string? Sort = "-updatedAt",
    int Page = 1,
    int PageSize = 20);
