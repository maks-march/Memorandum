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
    TimeProvider timeProvider,
    SchemaSetCache? schemaSets = null) : ISchemaVersionService
{
    public async Task<Result<IReadOnlyList<SchemaVersionDto>>> GetActiveAsync(
        string? kind = null,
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

        // Вид неверной формы — ошибка ввода, а не пустой список.
        string? filter;

        try
        {
            filter = string.IsNullOrWhiteSpace(kind) ? null : DocumentKinds.ParseOrThrow(kind);
        }
        catch (DomainException exception)
        {
            return Result<IReadOnlyList<SchemaVersionDto>>.Failure(Error.FromDomainException(exception));
        }

        var versions = await schemas.GetActiveAsync(filter, cancellationToken);
        var isServiceAdmin = await IsServiceAdminAsync(userId, cancellationToken);
        if (!isServiceAdmin)
            versions = versions.Where(version => version.IsPublic).ToArray();

        // Версия по умолчанию — первая в списке: интерфейс подписывает её «актуальная».
        var items = versions
            .OrderByDescending(version => version.IsDefault)
            .ThenByDescending(version => version.EffectiveFrom)
            .Select(version => new SchemaVersionDto(
                version.Code,
                version.Title,
                version.EffectiveFrom,
                version.IsDefault,
                version.Kind,
                version.TitleOfKind,
                version.EffectiveTo))
            .ToArray();

        return Result<IReadOnlyList<SchemaVersionDto>>.Success(items);
    }

    /// <summary>Сведения версии правит сервисный администратор: версия общая для организаций.</summary>
    public async Task<Result<SchemaVersionDetailsDto>> UpdateAsync(
        string code,
        UpdateSchemaVersionRequest request,
        string? kind = null,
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

        var found = await ResolveAsync(code, kind, withPackage: true, cancellationToken);

        if (found.IsFailure)
            return Result<SchemaVersionDetailsDto>.Failure(found.Error);

        var version = found.Value!;

        if (version is null)
            return Result<SchemaVersionDetailsDto>.Failure(Error.NotFound("Версия схемы", code));

        try
        {
            // Незаданное поле остаётся прежним: PATCH, а не замена сведений целиком.
            version.Describe(
                request.RegistryCode is { } registryCode ? registryCode.Trim() : version.RegistryCode,
                request.EffectiveTo is { } effectiveTo ? Utc(effectiveTo) : version.EffectiveTo,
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
    private static DateTime Utc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    internal static SchemaVersionDetailsDto ToDetails(SchemaVersion version) =>
        new(
            version.Code,
            version.Title,
            version.Kind,
            version.TitleOfKind,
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

    public async Task<Result<SchemaVersionDetailsDto>> SetDefaultAsync(
        string code, string kind, CancellationToken cancellationToken = default)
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
                Error.Forbidden("Назначать версию схемы по умолчанию может только администратор сервиса."));

        string normalizedKind;
        try
        {
            normalizedKind = DocumentKinds.ParseOrThrow(kind);
        }
        catch (DomainException exception)
        {
            return Result<SchemaVersionDetailsDto>.Failure(Error.FromDomainException(exception));
        }

        var version = await schemas.GetByCodeAsync(normalizedKind, code, cancellationToken);
        if (version is null)
            return Result<SchemaVersionDetailsDto>.Failure(Error.NotFound("Версия схемы", $"{normalizedKind}/{code}"));
        if (!version.IsActive)
            return Result<SchemaVersionDetailsDto>.Failure(Error.Business(
                ErrorCodes.SchemaVersionInactive, "Назначить по умолчанию можно только активную версию."));
        if (version.IsDefault)
            return Result<SchemaVersionDetailsDto>.Success(ToDetails(version));

        var currentDefault = await schemas.GetDefaultAsync(normalizedKind, cancellationToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        try
        {
            var updated = await unitOfWork.ExecuteInTransactionAsync(async token =>
            {
                // Два сохранения внутри одной транзакции освобождают уникальный ключ
                // до назначения новой версии; при любой ошибке транзакция откатывается.
                if (currentDefault is not null)
                {
                    currentDefault.UnmarkDefault(now, currentUser.Name);
                    await unitOfWork.SaveChangesAsync(token);
                }
                version.MarkDefault(now, currentUser.Name);
                await unitOfWork.SaveChangesAsync(token);
                return ToDetails(version);
            }, cancellationToken);
            return Result<SchemaVersionDetailsDto>.Success(updated);
        }
        catch (ConflictException exception)
        {
            return Result<SchemaVersionDetailsDto>.Failure(Error.FromDomainException(exception));
        }
        catch (DomainException exception)
        {
            return Result<SchemaVersionDetailsDto>.Failure(Error.FromDomainException(exception));
        }
    }

    public async Task<Result<IReadOnlyList<SchemaFieldDto>>> GetFieldsAsync(
        string code,
        string? kind = null,
        CancellationToken cancellationToken = default)
    {
        // Каталог не секрет, но и анонимно не отдаётся: список версий тоже виден
        // только внутри организации.
        if (currentUser.Id is null)
            return Result<IReadOnlyList<SchemaFieldDto>>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        var found = await ResolveAsync(code, kind, withPackage: false, cancellationToken);

        if (found.IsFailure)
            return Result<IReadOnlyList<SchemaFieldDto>>.Failure(found.Error);

        var schema = found.Value!;

        return Result<IReadOnlyList<SchemaFieldDto>>.Success(Map(schema));
    }

    public async Task<Result<IReadOnlyList<SchemaSectionDto>>> GetSectionsAsync(
        string code,
        string? kind = null,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.Id is null)
            return Result<IReadOnlyList<SchemaSectionDto>>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        var found = await ResolveAsync(code, kind, withPackage: false, cancellationToken);

        if (found.IsFailure)
            return Result<IReadOnlyList<SchemaSectionDto>>.Failure(found.Error);

        return Result<IReadOnlyList<SchemaSectionDto>>.Success(
            Sections(found.Value!, []).Select(section => new SchemaSectionDto(
                section.Code,
                section.Title,
                section.Order)).ToArray());
    }

    public async Task<Result<FormManifestDto>> GetFormManifestAsync(
        string code,
        string? kind = null,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.Id is null)
            return Result<FormManifestDto>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        // [fix(form-validation)] Загружаем комплект (withPackage: true) для кэшированного CompiledSchema,
        // чтобы передать фронту повторяемые пути (maxOccurs > 1), значения по умолчанию и xs:choice без миграций БД.
        var found = await ResolveAsync(code, kind, withPackage: true, cancellationToken);

        if (found.IsFailure)
            return Result<FormManifestDto>.Failure(found.Error);

        var schema = found.Value!;

        var fields = Map(schema);
        var sections = Sections(schema, fields);
        var compiled = schemaSets?.Get(schema);

        var repeatablePaths = compiled?.RepeatablePaths
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var defaultValues = compiled?.DefaultValues.Count > 0
            ? new Dictionary<string, string>(compiled.DefaultValues, StringComparer.OrdinalIgnoreCase)
            : null;

        IReadOnlyDictionary<string, IReadOnlyList<string>>? choiceGroups = compiled?.ChoiceGroups.Count > 0
            ? compiled.ChoiceGroups.ToDictionary(
                kv => kv.Key,
                kv => (IReadOnlyList<string>)kv.Value,
                StringComparer.OrdinalIgnoreCase)
            : null;

        // [fix(form-validation)] Передаём полные спецификации xs:choice (с подписями веток из XSD) и XSD-шаблоны pattern.
        IReadOnlyList<FormChoiceGroupDto>? choiceSpecs = compiled?.ChoiceSpecs.Count > 0
            ? compiled.ChoiceSpecs.Select(spec => new FormChoiceGroupDto(
                spec.ParentPath,
                spec.Repeatable,
                spec.Required,
                spec.Branches.Select(b => new FormChoiceBranchDto(b.Id, b.Label, b.Elements)).ToArray())).ToArray()
            : null;

        IReadOnlyDictionary<string, string>? patterns = compiled?.Patterns.Count > 0
            ? new Dictionary<string, string>(compiled.Patterns, StringComparer.OrdinalIgnoreCase)
            : null;

        // ETag манифеста — хеш manifest.json; без манифеста остаётся хеш комплекта.
        return Result<FormManifestDto>.Success(
            new FormManifestDto(
                schema.Code,
                schema.Title,
                schema.Sha256,
                schema.ManifestSha256 ?? schema.Sha256,
                sections,
                fields,
                repeatablePaths,
                defaultValues,
                choiceGroups,
                choiceSpecs,
                patterns));
    }

    /// <summary>
    /// Виды документа с активными версиями: форма создания документа предлагает их
    /// администратору и вместе с ними — название вида для подписи.
    /// </summary>
    public async Task<Result<IReadOnlyList<DocumentKindDto>>> GetKindsAsync(
        CancellationToken cancellationToken = default)
    {
        if (currentUser.Id is not { } userId)
            return Result<IReadOnlyList<DocumentKindDto>>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        // [fix(audit-2026-12-26-v2)] Обычным пользователям показываем только виды, в которых есть публичные активные схемы.
        var isServiceAdmin = await IsServiceAdminAsync(userId, cancellationToken);
        var kinds = await schemas.GetKindsAsync(cancellationToken, includePrivate: isServiceAdmin);

        return Result<IReadOnlyList<DocumentKindDto>>.Success(
            kinds.Select(item => new DocumentKindDto(item.Code, item.Title)).ToArray());
    }

    /// <summary>Поля каталога в порядке вывода: раздел, затем порядок в разделе.</summary>
    /// <summary>
    /// Разделы формы: из манифеста комплекта, а без них — десять разделов ПЗ домена.
    /// </summary>
    /// <remarks>
    /// Пустые разделы тоже приходят: форма показывает и незаполненные. Подписи у комплекта
    /// без разделов берутся из <see cref="FormSectionTitles"/> — это единственный их источник
    /// до появления второго вида документа.
    /// </remarks>
    private static IReadOnlyList<FormManifestSectionDto> Sections(
        SchemaVersion schema,
        IReadOnlyList<SchemaFieldDto> fields)
    {
        if (schema.Sections.Count > 0)
            return schema.Sections
                .OrderBy(section => section.Order)
                .ThenBy(section => section.Code, StringComparer.Ordinal)
                .Select((section, index) => new FormManifestSectionDto(
                    section.Code,
                    section.Title,
                    index + 1,
                    fields.Where(field => string.Equals(
                            field.Section,
                            section.Code,
                            StringComparison.OrdinalIgnoreCase))
                        .ToArray()))
                .ToArray();

#pragma warning disable CS0618 // Подписи разделов ПЗ: комплект без манифеста разделов.
        return Enum.GetValues<DocumentSectionCode>()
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
#pragma warning restore CS0618
    }

    private async Task<bool> CanViewAsync(SchemaVersion version, CancellationToken cancellationToken)
    {
        if (version.IsPublic)
            return true;
        if (currentUser.Id is not { } userId)
            return false;
        return await IsServiceAdminAsync(userId, cancellationToken);
    }

    private async Task<bool> IsServiceAdminAsync(long userId, CancellationToken cancellationToken)
    {
        var user = await users.GetTrackedAsync(userId, cancellationToken);
        return user is { IsActive: true, IsServiceAdmin: true };
    }

    /// <summary>
    /// Версия по коду: вид уточняет поиск, без вида код ищется среди всех видов.
    /// </summary>
    /// <remarks>
    /// Код «01.07» бывает у пояснительной записки и у заключения. Старые ссылки без вида
    /// должны продолжать работать, поэтому при двух совпадениях ответ — 409 с перечнем
    /// видов: угадывать, какой комплект имел в виду клиент, нельзя.
    /// </remarks>
    private async Task<Result<SchemaVersion?>> ResolveAsync(
        string code,
        string? kind,
        bool withPackage,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(kind))
        {
            string parsed;

            try
            {
                parsed = DocumentKinds.ParseOrThrow(kind);
            }
            catch (DomainException exception)
            {
                return Result<SchemaVersion?>.Failure(Error.FromDomainException(exception));
            }

            var exact = withPackage
                ? await schemas.GetWithPackageAsync(parsed, code, cancellationToken)
                : await schemas.GetByCodeAsync(parsed, code, cancellationToken);

            if (exact is null || !await CanViewAsync(exact, cancellationToken))
                return Result<SchemaVersion?>.Failure(Error.NotFound("Версия схемы", code));
            return Result<SchemaVersion?>.Success(exact);
        }

        var active = await schemas.GetActiveAsync(cancellationToken: cancellationToken);
        // [fix(audit-2026-12-26-v2)] Проверяем IsServiceAdmin один раз вне цикла вместо N+1 запросов к БД.
        var isServiceAdmin = currentUser.Id is { } uid && await IsServiceAdminAsync(uid, cancellationToken);
        var visible = isServiceAdmin
            ? active
            : active.Where(item => item.IsPublic).ToArray();

        var matches = visible
            .Where(version => string.Equals(version.Code, code, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (matches.Length > 1)
            return Result<SchemaVersion?>.Failure(Error.Business(
                ErrorCodes.SchemaAmbiguous,
                $"Комплект {code} есть у нескольких видов документа: " +
                string.Join(", ", matches.Select(version => version.Kind)) +
                ". Укажите вид документа параметром kind."));

        if (matches.Length == 0)
            return Result<SchemaVersion?>.Failure(Error.NotFound("Версия схемы", code));

        // Вид найден — версию берём тем же запросом, что и при явном виде: у админки
        // он тянет файлы комплекта, без которых пересборка и каталог не работают.
        var version = withPackage
            ? await schemas.GetWithPackageAsync(matches[0].Kind, code, cancellationToken)
            : matches[0];

        return version is null
            ? Result<SchemaVersion?>.Failure(Error.NotFound("Версия схемы", code))
            : Result<SchemaVersion?>.Success(version);
    }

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
