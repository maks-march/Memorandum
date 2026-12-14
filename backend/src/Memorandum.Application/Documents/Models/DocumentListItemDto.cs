namespace Memorandum.Application.Documents.Models;

/// <summary>Строка списка документов.</summary>
/// <remarks>
/// <c>Status</c> — код домена в нижнем регистре (<c>draft</c>, <c>verified</c>,
/// <c>has_errors</c>, <c>archived</c>): подписи и цвета строит интерфейс.
/// </remarks>
public sealed record DocumentListItemDto(
    long Id,
    long ProjectId,
    string ProjectName,
    string Title,
    string OrganizationName,
    string? Author,
    string Status,
    string SchemaCode,
    DateTime UpdatedAt,
    /// <summary>Вид документа: код и подпись рядом с кодом схемы.</summary>
    string Kind,
    string KindTitle);

public sealed record DocumentPageDto(
    IReadOnlyList<DocumentListItemDto> Items,
    int Total,
    int Page,
    int PageSize);
