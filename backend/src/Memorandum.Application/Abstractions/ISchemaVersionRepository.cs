using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Abstractions;

/// <summary>Вид документа в перечне: код и название для формы.</summary>
/// <param name="Code">Код вида: <c>explanatory-note</c>.</param>
/// <param name="Title">Название вида: у версии своё, у встроенного — из домена.</param>
public sealed record DocumentKindItem(string Code, string Title);

public interface ISchemaVersionRepository : IRepository<SchemaVersion>
{
    /// <summary>
    /// Версия по виду и коду: код уникален внутри вида, поэтому вид обязателен —
    /// иначе «01.07» вернул бы одну из двух редакций молча.
    /// </summary>
    Task<SchemaVersion?> GetByCodeAsync(
        string kind,
        string code,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Версии, доступные для новых документов: активные, свежие первыми.
    /// <c>null</c> — все виды (админский перечень), иначе — только указанный вид.
    /// </summary>
    Task<IReadOnlyList<SchemaVersion>> GetActiveAsync(
        string? kind = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Версия с файлами комплекта: загрузка заменяет их целиком, поэтому они нужны
    /// в одном запросе с версией.
    /// </summary>
    Task<SchemaVersion?> GetWithPackageAsync(
        string kind,
        string code,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Все версии: админский перечень показывает и скрытые, и снятые с публикации,
    /// поэтому активность и публичность здесь не фильтры.
    /// </summary>
    Task<IReadOnlyList<SchemaVersion>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Версия по умолчанию для вида: подставляется в форму создания документа.</summary>
    Task<SchemaVersion?> GetDefaultAsync(string kind, CancellationToken cancellationToken = default);

    /// <summary>
    /// Виды документа, у которых есть активные версии: перечень для формы создания
    /// документа. Название вида — из версии, у встроенных видов — из домена.
    /// </summary>
    // [fix(audit-2026-12-26-v2)] Поддержка фильтрации приватных версий (includePrivate = false для обычных пользователей).
    Task<IReadOnlyList<DocumentKindItem>> GetKindsAsync(
        CancellationToken cancellationToken = default,
        bool includePrivate = true);

    // [fix(audit-2026-12-26)] Проверка наличия проверок/артефактов у НЕудалённых документов, ссылающихся на версию схемы.
    Task<bool> HasActiveDocumentChecksAsync(long schemaVersionId, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);

    // [fix(backend-schema-delete)] Очистка soft-deleted документов и их проверок (document_checks) перед
    // удалением пустой версии схемы, иначе PostgreSQL падает с 500 по ON DELETE RESTRICT.
    Task PurgeDeletedReferencesAsync(long schemaVersionId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
