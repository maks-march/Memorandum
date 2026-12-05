using Memorandum.Application.Common;

namespace Memorandum.Application.Schemas;

/// <summary>Версия XML-схемы для выбора при создании документа.</summary>
public sealed record SchemaVersionDto(string Code, string Title, DateTime EffectiveFrom, bool IsDefault);

public interface ISchemaVersionService
{
    /// <summary>Активные версии: по ним можно создавать документы.</summary>
    Task<Result<IReadOnlyList<SchemaVersionDto>>> GetActiveAsync(CancellationToken cancellationToken = default);
}
