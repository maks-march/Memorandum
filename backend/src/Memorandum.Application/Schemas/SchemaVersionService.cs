using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Domain.Common;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Schemas;

public sealed class SchemaVersionService(
    ISchemaVersionRepository schemas,
    IOrganizationRepository organizations,
    ICurrentUser currentUser) : ISchemaVersionService
{
    public async Task<Result<IReadOnlyList<SchemaVersionDto>>> GetActiveAsync(
        CancellationToken cancellationToken = default)
    {
        if (currentUser.Id is not { } userId)
            return Result<IReadOnlyList<SchemaVersionDto>>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        // Список версий нужен только внутри организации: пользователю без неё
        // незачем знать, по каким схемам работает сервис.
        var membership = await organizations.GetActiveMembershipAsync(userId, cancellationToken);

        if (membership is null)
            return Result<IReadOnlyList<SchemaVersionDto>>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Пользователь не состоит в организации."));

        var versions = await schemas.GetActiveAsync(cancellationToken);

        // Версия по умолчанию — первая в списке: интерфейс подписывает её «актуальная».
        var items = versions
            .OrderByDescending(version => version.IsDefault)
            .ThenByDescending(version => version.EffectiveFrom)
            .Select(version => new SchemaVersionDto(
                version.Code,
                version.Title,
                version.EffectiveFrom,
                version.IsDefault))
            .ToArray();

        return Result<IReadOnlyList<SchemaVersionDto>>.Success(items);
    }

    public async Task<Result<IReadOnlyList<SchemaFieldDto>>> GetFieldsAsync(
        string code,
        CancellationToken cancellationToken = default)
    {
        // Каталог не секрет, но и анонимно не отдаётся: список версий тоже виден
        // только внутри организации.
        if (currentUser.Id is null)
            return Result<IReadOnlyList<SchemaFieldDto>>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        var schema = await schemas.GetByCodeAsync(code, cancellationToken);

        if (schema is null)
            return Result<IReadOnlyList<SchemaFieldDto>>.Failure(Error.NotFound("Версия схемы", code));

        return Result<IReadOnlyList<SchemaFieldDto>>.Success(Map(schema));
    }

    public async Task<Result<FormManifestDto>> GetFormManifestAsync(
        string code,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.Id is null)
            return Result<FormManifestDto>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        var schema = await schemas.GetByCodeAsync(code, cancellationToken);

        if (schema is null)
            return Result<FormManifestDto>.Failure(Error.NotFound("Версия схемы", code));

        // Версия комплекта — это хеш файлов: по нему клиент понимает, что форма устарела.
        return Result<FormManifestDto>.Success(
            new FormManifestDto(schema.Code, schema.Title, schema.Sha256, Map(schema)));
    }

    /// <summary>Поля каталога в порядке вывода: раздел, затем порядок в разделе.</summary>
    private static IReadOnlyList<SchemaFieldDto> Map(SchemaVersion schema) =>
        schema.Fields
            .OrderBy(field => field.Section, StringComparer.Ordinal)
            .ThenBy(field => field.SortOrder)
            .Select(field => new SchemaFieldDto(
                field.FieldId,
                field.Section,
                field.Label,
                field.Kind.ToString(),
                field.Required,
                field.Dictionary,
                field.Format,
                field.Hint,
                field.Group,
                field.XmlPath,
                field.SortOrder))
            .ToArray();
}
