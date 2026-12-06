using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Abstractions;

public interface ISchemaVersionRepository : IRepository<SchemaVersion>
{
    /// <summary>Версия по коду из документа: код — публичный идентификатор («01.07»).</summary>
    Task<SchemaVersion?> GetByCodeAsync(string code, CancellationToken cancellationToken = default);

    /// <summary>Версии, доступные для новых документов: активные, свежие первыми.</summary>
    Task<IReadOnlyList<SchemaVersion>> GetActiveAsync(CancellationToken cancellationToken = default);
}
