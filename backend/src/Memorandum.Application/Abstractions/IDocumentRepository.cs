using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;

namespace Memorandum.Application.Abstractions;

/// <summary>Параметры выборки документов.</summary>
/// <remarks>
/// <c>Sort</c> приходит строкой из query-строки: значение проверяет валидатор,
/// а не разбор в enum по дороге.
/// </remarks>
public sealed record DocumentQuery(
    string? Search = null,
    long? ProjectId = null,
    DocumentStatus? Status = null,
    string? SchemaCode = null,
    long? AuthorId = null,
    bool? Archived = null,
    string? Sort = "-updatedAt",
    int Page = 1,
    int PageSize = 20);

/// <summary>Строка списка: документ и подписи, которые нужны таблице.</summary>
/// <remarks>
/// Названия проекта и организации денормализованы в запросе: иначе фронт
/// собирал бы их отдельными запросами на каждую строку.
/// </remarks>
public sealed record DocumentListItem(
    Document Document,
    string ProjectName,
    string OrganizationName,
    string? AuthorName);

public sealed record DocumentPage(IReadOnlyList<DocumentListItem> Items, int Total);

public interface IDocumentRepository : IRepository<Document>
{
    Task<DocumentPage> GetPageAsync(
        long organizationId,
        DocumentQuery query,
        CancellationToken cancellationToken = default);

    /// <summary>Документ вместе с проектом: для мутаций нужны его правила.</summary>
    Task<Document?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Документ целиком: разделы содержимого, участники, версии, проверки и XML.
    /// Нужен карточке и редактору — им требуются все части агрегата сразу.
    /// </summary>
    Task<Document?> GetDetailsAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Есть ли у проекта документ с таким заголовком: заголовки в проекте уникальны.</summary>
    Task<bool> HasTitleAsync(long projectId, string title, CancellationToken cancellationToken = default);

    /// <summary>
    /// Сколько документов заполняется по версии схемы. Нужно при загрузке комплекта:
    /// у опубликованной версии уже есть документы, её комплект неизменяем.
    /// </summary>
    Task<int> CountBySchemaAsync(string schemaCode, CancellationToken cancellationToken = default);

    /// <summary>Документы проекта в статусе архива — источник фильтра по умолчанию.</summary>
    Task<int> CountAsync(
        long projectId,
        DocumentStatus? status = null,
        CancellationToken cancellationToken = default);
}
