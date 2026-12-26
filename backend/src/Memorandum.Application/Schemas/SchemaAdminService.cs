using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Documents.Xml;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Schemas;

/// <summary>
/// Админка схем: пересборка комплекта, каталог, файлы, дифф манифестов и выгрузка манифеста.
/// </summary>
/// <remarks>
/// Схема уже лежит в версии байтами: пересборка компилирует её заново, поэтому
/// результатом проверяется и то, что файл читается после хранения в БД. Публикация
/// не отменяется неудачной пересборкой: документы по версии продолжают проверяться
/// прежним каталогом, а ошибка видна в <c>compileMessage</c>.
/// </remarks>
public sealed class SchemaAdminService(
    ISchemaVersionRepository schemas,
    IUserRepository users,
    IDictionaryRepository dictionaries,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    SchemaSetCache schemaSets) : ISchemaAdminService
{
    public async Task<Result<SchemaCompileDto>> CompileAsync(
        string code,
        string? kind = null,
        CancellationToken cancellationToken = default)
    {
        var forbidden = await EnsureServiceAdminAsync(cancellationToken);

        if (forbidden is not null)
            return Result<SchemaCompileDto>.Failure(forbidden);

        var found = await ResolveAsync(code, kind, withPackage: true, cancellationToken);

        if (found.IsFailure)
            return Result<SchemaCompileDto>.Failure(found.Error);

        var version = found.Value!;

        if (version.PackageFiles.Count == 0)
            return Result<SchemaCompileDto>.Failure(
                Error.Business(ErrorCodes.SchemaNoXsd, $"У версии {version.Code} нет загруженного комплекта."));

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var archive = ReadArchive(version);

        if (!archive.IsValid)
            return Result<SchemaCompileDto>.Failure(
                Error.Business(
                    ErrorCodes.SchemaCompileFailed,
                    archive.CompileError ?? $"Комплект версии {version.Code} не читается."));

        // Собранный набор заменяет прежний в кэше: пересборка нужна именно затем,
        // чтобы проверка увидела текущий комплект, а не прошлый.
        schemaSets.Invalidate(version.Code, version.Kind);

        // [fix(audit-2026-12-26-v2)] Используем кэшированный SchemaSetCache вместо повторной компиляции XSD.
        var compiled = schemaSets.Get(version) ?? CompiledSchema.Compile(version);

        if (compiled is null)
            return Result<SchemaCompileDto>.Failure(
                Error.Business(
                    ErrorCodes.SchemaCompileFailed,
                    $"Набор схем версии {version.Code} не компилируется: проверьте xs:import и типы элементов."));

        try
        {
            version.MarkCompiled(
                archive.EntryPoint,
                archive.TargetNamespace,
                archive.Fields,
                now,
                currentUser.Name,
                archive.PackageHash,
                archive.Sections);
        }
        catch (DomainException exception)
        {
            return Result<SchemaCompileDto>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        if (saved.IsFailure)
            return Result<SchemaCompileDto>.Failure(saved.Error);

        return Result<SchemaCompileDto>.Success(
            new SchemaCompileDto(
                Ok: true,
                CompileMessage: null,
                CompiledAt: version.CompiledAt,
                SerializerVersion: DocumentXmlBuilder.SerializerVersion));
    }

    public async Task<Result<SchemaCatalogDto>> GetCatalogAsync(
        string code,
        string? kind = null,
        CancellationToken cancellationToken = default)
    {
        var forbidden = await EnsureServiceAdminAsync(cancellationToken);

        if (forbidden is not null)
            return Result<SchemaCatalogDto>.Failure(forbidden);

        var found = await ResolveAsync(code, kind, withPackage: true, cancellationToken);

        if (found.IsFailure)
            return Result<SchemaCatalogDto>.Failure(found.Error);

        var version = found.Value!;

        if (version.PackageFiles.Count == 0)
            return Result<SchemaCatalogDto>.Failure(
                Error.Business(ErrorCodes.SchemaNoXsd, $"У версии {version.Code} нет загруженного комплекта."));

        // [fix(audit-2026-12-26-v2)] Используем кэшированный SchemaSetCache вместо повторной компиляции XSD.
        var compiled = schemaSets.Get(version) ?? CompiledSchema.Compile(version);

        if (compiled is null)
            return Result<SchemaCatalogDto>.Failure(
                Error.Business(
                    ErrorCodes.SchemaCompileFailed,
                    version.CompileMessage ?? $"Набор схем версии {version.Code} не компилируется."));

        var values = await dictionaries.GetReferencesAsync(version.Code, cancellationToken);

        return Result<SchemaCatalogDto>.Success(SchemaCatalog.Read(version, compiled.Set, values));
    }

    public async Task<Result<SchemaPackageContentDto>> GetFileAsync(
        string code,
        string path,
        string? kind = null,
        CancellationToken cancellationToken = default)
    {
        var forbidden = await EnsureServiceAdminAsync(cancellationToken);

        if (forbidden is not null)
            return Result<SchemaPackageContentDto>.Failure(forbidden);

        var found = await ResolveAsync(code, kind, withPackage: true, cancellationToken);

        if (found.IsFailure)
            return Result<SchemaPackageContentDto>.Failure(found.Error);

        var version = found.Value!;

        var file = version.PackageFiles.FirstOrDefault(
            item => string.Equals(item.Path, path?.Trim(), StringComparison.OrdinalIgnoreCase));

        return file is null
            ? Result<SchemaPackageContentDto>.Failure(Error.NotFound("Файл комплекта", path ?? string.Empty))
            : Result<SchemaPackageContentDto>.Success(
                new SchemaPackageContentDto(
                    file.Kind.ToString(),
                    file.Path,
                    file.ContentType,
                    file.Sha256,
                    file.Content));
    }

    public async Task<Result<IReadOnlyList<SchemaManifestDiffDto>>> GetManifestDiffAsync(
        string code,
        string from,
        string? kind = null,
        CancellationToken cancellationToken = default)
    {
        var forbidden = await EnsureServiceAdminAsync(cancellationToken);

        if (forbidden is not null)
            return Result<IReadOnlyList<SchemaManifestDiffDto>>.Failure(forbidden);

        var targetResult = await ResolveAsync(code, kind, withPackage: false, cancellationToken);

        if (targetResult.IsFailure)
            return Result<IReadOnlyList<SchemaManifestDiffDto>>.Failure(targetResult.Error);

        var target = targetResult.Value!;

        // Сравнивать можно только комплекты одного вида: разделы и поля у видов разные.
        var sourceResult = await ResolveAsync(from, kind, withPackage: false, cancellationToken);

        if (sourceResult.IsFailure)
            return Result<IReadOnlyList<SchemaManifestDiffDto>>.Failure(sourceResult.Error);

        var source = sourceResult.Value!;

        if (source.Kind != target.Kind)
            return Result<IReadOnlyList<SchemaManifestDiffDto>>.Failure(Error.Business(
                ErrorCodes.SchemaMismatch,
                $"Версии {from} и {code} относятся к разным видам документа: сравнение манифестов невозможно."));

        return Result<IReadOnlyList<SchemaManifestDiffDto>>.Success(Diff(source, target));
    }

    public async Task<Result<SchemaManifestDto>> GetManifestAsync(
        string code,
        string? kind = null,
        CancellationToken cancellationToken = default)
    {
        // [fix(audit-2026-12-26-v2)] Фильтруем видимые схемы (IsPublic || isServiceAdmin) ДО проверки неоднозначности,
        // чтобы приватная схема с тем же кодом не раскрывалась через 409 SCHEMA_AMBIGUOUS.
        var isServiceAdmin = await EnsureServiceAdminAsync(cancellationToken) is null;
        var found = await ResolveAsync(
            code,
            kind,
            withPackage: false,
            cancellationToken,
            includeInactive: isServiceAdmin,
            includePrivate: isServiceAdmin);

        if (found.IsFailure)
            return Result<SchemaManifestDto>.Failure(found.Error);

        var version = found.Value!;

        return Result<SchemaManifestDto>.Success(
            new SchemaManifestDto(
                version.Code,
                version.ManifestVersion,
                version.CompiledAt,
                SchemaVersionService.Map(version)));
    }

    /// <summary>
    /// Версия по коду и виду: админка принимает <c>?kind=</c>, без него код ищется
    /// среди всех видов, а неоднозначность требует уточнения.
    /// </summary>
    private async Task<Result<SchemaVersion?>> ResolveAsync(
        string code,
        string? kind,
        bool withPackage,
        CancellationToken cancellationToken,
        bool includeInactive = true,
        bool includePrivate = true)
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

            if (exact is null || (!includePrivate && !exact.IsPublic) || (!includeInactive && !exact.IsActive))
                return Result<SchemaVersion?>.Failure(Error.NotFound("Версия схемы", code));

            return Result<SchemaVersion?>.Success(exact);
        }

        // [fix(audit-2026-12-26-v2)] Для админки ищем среди всех версий (включая неактивные), для пользователей — только активные публичные.
        var all = includeInactive
            ? await schemas.GetAllAsync(cancellationToken)
            : await schemas.GetActiveAsync(cancellationToken: cancellationToken);
        var matches = all
            .Where(version => string.Equals(version.Code, code, StringComparison.OrdinalIgnoreCase)
                              && (includePrivate || version.IsPublic))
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
        // он тянет файлы комплекта и поля (GetAllAsync не делает Include(Fields)).
        var version = withPackage
            ? await schemas.GetWithPackageAsync(matches[0].Kind, code, cancellationToken)
            : await schemas.GetByCodeAsync(matches[0].Kind, code, cancellationToken);

        return version is null
            ? Result<SchemaVersion?>.Failure(Error.NotFound("Версия схемы", code))
            : Result<SchemaVersion?>.Success(version);
    }

    /// <summary>Разница каталогов: появившиеся, исчезнувшие и изменённые поля.</summary>
    private static IReadOnlyList<SchemaManifestDiffDto> Diff(SchemaVersion source, SchemaVersion target)
    {
        var before = source.Fields.ToDictionary(field => field.FieldId, StringComparer.OrdinalIgnoreCase);
        var after = target.Fields.ToDictionary(field => field.FieldId, StringComparer.OrdinalIgnoreCase);

        var result = new List<SchemaManifestDiffDto>();

        foreach (var (fieldId, field) in after)
        {
            if (!before.TryGetValue(fieldId, out var previous))
            {
                result.Add(new SchemaManifestDiffDto(fieldId, "added", From: null, Describe(field)));
                continue;
            }

            var from = Describe(previous);
            var to = Describe(field);

            if (!string.Equals(from, to, StringComparison.Ordinal))
                result.Add(new SchemaManifestDiffDto(fieldId, "changed", from, to));
        }

        foreach (var (fieldId, field) in before.Where(pair => !after.ContainsKey(pair.Key)))
            result.Add(new SchemaManifestDiffDto(fieldId, "removed", Describe(field), To: null));

        return result
            .OrderBy(item => item.FieldId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>Описание поля строкой: дифф показывает, что именно поменялось.</summary>
    private static string Describe(SchemaField field) =>
        string.Join(
            " | ",
            $"section={field.Section}",
            $"label={field.Label}",
            $"kind={field.Kind}",
            $"required={field.Required}",
            $"dictionary={field.Dictionary}",
            $"format={field.Format}",
            $"xmlPath={field.XmlPath}",
            $"sortOrder={field.SortOrder}",
            $"min={field.Min}",
            $"max={field.Max}",
            $"maxLength={field.MaxLength}",
            $"rules={field.Rules}");

    /// <summary>Комплект версии теми же файлами, что лежат в БД: заново загружать не нужно.</summary>
    private static SchemaPackageArchive ReadArchive(SchemaVersion version) =>
        SchemaPackage.Read(
            version.PackageFiles
                .OrderBy(file => file.Path, StringComparer.Ordinal)
                .Select(file => new SchemaPackageEntry(file.Kind, file.Path, file.ContentType, file.Content))
                .ToArray());

    private async Task<Error?> EnsureServiceAdminAsync(CancellationToken cancellationToken)
    {
        if (currentUser.Id is not { } userId)
            return Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход.");

        var user = await users.GetTrackedAsync(userId, cancellationToken);

        if (user is null)
            return Error.NotFound("Пользователь", userId);

        if (!user.IsActive)
            return Error.Business(ErrorCodes.UserInactive, "Учётная запись заблокирована.");

        return user.IsServiceAdmin
            ? null
            : Error.Forbidden("Админка схем доступна администратору сервиса.");
    }
}
