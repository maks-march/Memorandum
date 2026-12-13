using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Documents.Xml;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Schemas;

public sealed class SchemaVersionService(
    ISchemaVersionRepository schemas,
    IOrganizationRepository organizations,
    IUserRepository users,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ISchemaVersionService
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

    /// <summary>Сведения версии правит сервисный администратор: версия общая для организаций.</summary>
    public async Task<Result<SchemaVersionDetailsDto>> UpdateAsync(
        string code,
        UpdateSchemaVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.Id is not { } userId)
            return Result<SchemaVersionDetailsDto>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        var user = await users.GetTrackedAsync(userId, cancellationToken);

        if (user is null)
            return Result<SchemaVersionDetailsDto>.Failure(Error.NotFound("Пользователь", userId));

        if (!user.IsActive)
            return Result<SchemaVersionDetailsDto>.Failure(
                Error.Business(ErrorCodes.UserInactive, "Учётная запись заблокирована."));

        if (!user.IsServiceAdmin)
            return Result<SchemaVersionDetailsDto>.Failure(
                Error.Forbidden("Правка версий схем доступна администратору сервиса."));

        var version = await schemas.GetWithPackageAsync(code, cancellationToken);

        if (version is null)
            return Result<SchemaVersionDetailsDto>.Failure(Error.NotFound("Версия схемы", code));

        try
        {
            // Незаданное поле остаётся прежним: PATCH, а не замена сведений целиком.
            version.Describe(
                request.RegistryCode is { } registryCode ? registryCode.Trim() : version.RegistryCode,
                request.EffectiveTo ?? version.EffectiveTo,
                request.IsPublic ?? version.IsPublic,
                timeProvider.GetUtcNow().UtcDateTime,
                currentUser.Name);
        }
        catch (DomainException exception)
        {
            return Result<SchemaVersionDetailsDto>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        return saved.IsFailure
            ? Result<SchemaVersionDetailsDto>.Failure(saved.Error)
            : Result<SchemaVersionDetailsDto>.Success(ToDetails(version));
    }

    /// <summary>Сведения версии с файлами комплекта: ответ админки после правки.</summary>
    internal static SchemaVersionDetailsDto ToDetails(SchemaVersion version) =>
        new(
            version.Code,
            version.Title,
            version.EffectiveFrom,
            version.PublishedAt,
            version.IsActive,
            version.IsDefault,
            version.Sha256,
            version.EntryPoint,
            version.TargetNamespace,
            version.CompileMessage,
            version.CompiledAt,
            version.PackageFiles
                .OrderBy(file => file.Path, StringComparer.Ordinal)
                .Select(file => new SchemaPackageFileDto(file.Kind.ToString(), file.Path, file.SizeBytes, file.Sha256))
                .ToArray(),
            version.Fields.Count,
            version.RegistryCode,
            version.EffectiveTo,
            version.IsPublic);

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

        var fields = Map(schema);

        // Разделы формы — те же десять разделов документа, что и в карточке:
        // порядок фиксирован доменом, пустые разделы тоже приходят.
        var sections = Enum.GetValues<DocumentSectionCode>()
            .Select((section, index) => new FormManifestSectionDto(
                DocumentSections.ToCode(section),
                FormSectionTitles.Of(section),
                index + 1,
                fields.Where(field => string.Equals(
                        field.Section,
                        DocumentSections.ToCode(section),
                        StringComparison.OrdinalIgnoreCase))
                    .ToArray()))
            .ToArray();

        // ETag манифеста — хеш manifest.json; без манифеста остаётся хеш комплекта.
        return Result<FormManifestDto>.Success(
            new FormManifestDto(
                schema.Code,
                schema.Title,
                schema.Sha256,
                schema.ManifestSha256 ?? schema.Sha256,
                sections,
                fields));
    }

    /// <summary>Поля каталога в порядке вывода: раздел, затем порядок в разделе.</summary>
    internal static IReadOnlyList<SchemaFieldDto> Map(SchemaVersion schema) =>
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
                field.SortOrder,
                field.Rules,
                field.Min,
                field.Max,
                field.MaxLength,
                DocumentXmlBuilder.SerializerVersion.ToString()))
            .ToArray();
}
