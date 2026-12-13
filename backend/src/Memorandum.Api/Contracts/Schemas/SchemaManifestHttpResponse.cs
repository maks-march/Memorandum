namespace Memorandum.Api.Contracts.Schemas;

/// <summary>Манифест версии схемы в формате загрузки (§13.1).</summary>
/// <param name="SchemaCode">Код версии.</param>
/// <param name="Version">Номер правки манифеста: растёт с публикацией комплекта.</param>
/// <param name="GeneratedAt">Когда опубликован комплект.</param>
/// <param name="Fields">Поля каталога: тот же набор, что читает загрузка архива.</param>
public sealed record SchemaManifestHttpResponse(
    string SchemaCode,
    int Version,
    DateTime? GeneratedAt,
    IReadOnlyList<SchemaFieldHttpResponse> Fields)
{
    public static SchemaManifestHttpResponse From(Memorandum.Application.Schemas.SchemaManifestDto dto) =>
        new(
            dto.SchemaCode,
            dto.Version,
            dto.GeneratedAt,
            dto.Fields.Select(SchemaFieldHttpResponse.From).ToArray());
}
