using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Abstractions;

public interface ISchemaVersionRepository : IRepository<SchemaVersion>
{
    /// <summary>
    /// Версия по виду и коду: код уникален внутри вида, поэтому вид обязателен —
    /// иначе «01.07» вернул бы одну из двух редакций молча.
    /// </summary>
    Task<SchemaVersion?> GetByCodeAsync(
        DocumentKind kind,
        string code,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Версии, доступные для новых документов: активные, свежие первыми.
    /// <c>null</c> — все виды (админский перечень), иначе — только указанный вид.
    /// </summary>
    Task<IReadOnlyList<SchemaVersion>> GetActiveAsync(
        DocumentKind? kind = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Версия с файлами комплекта: загрузка заменяет их целиком, поэтому они нужны
    /// в одном запросе с версией.
    /// </summary>
    Task<SchemaVersion?> GetWithPackageAsync(
        DocumentKind kind,
        string code,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Все версии: админский перечень показывает и скрытые, и снятые с публикации,
    /// поэтому активность и публичность здесь не фильтры.
    /// </summary>
    Task<IReadOnlyList<SchemaVersion>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Версия по умолчанию для вида: подставляется в форму создания документа.</summary>
    Task<SchemaVersion?> GetDefaultAsync(DocumentKind kind, CancellationToken cancellationToken = default);
}
