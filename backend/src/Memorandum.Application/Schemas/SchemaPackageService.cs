using FluentValidation;
using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Schemas.Validators;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Schemas;
using Memorandum.Domain.Users;

namespace Memorandum.Application.Schemas;

/// <summary>
/// Загрузка комплекта схемы сервисным администратором: архив, компиляция, каталог полей.
/// </summary>
/// <remarks>
/// Доступ — только <see cref="User.IsServiceAdmin"/>: версия схемы общая для всех
/// организаций, поэтому её публикация не может быть правом администратора организации.
/// Битый архив и неработающая схема — ответ 422 с текстом ошибки компиляции:
/// администратору нужно видеть, что именно не собралось.
/// </remarks>
public sealed class SchemaPackageService(
    ISchemaVersionRepository schemas,
    IDocumentRepository documents,
    IUserRepository users,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    Dictionaries.IDictionaryCatalogService dictionaries,
    IValidator<UploadSchemaVersionRequest> validator) : ISchemaPackageService
{
    public async Task<Result<SchemaPackageDto>> UploadAsync(
        UploadSchemaVersionRequest request,
        SchemaPackageFile package,
        CancellationToken cancellationToken = default)
    {
        var forbidden = await EnsureServiceAdminAsync(cancellationToken);
        if (forbidden is not null)
            return Result<SchemaPackageDto>.Failure(forbidden);

        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
            return Result<SchemaPackageDto>.Failure(validation.ToError());

        var code = request.Code!.Trim();
        var now = timeProvider.GetUtcNow().UtcDateTime;

        // Вид обязателен для поиска: код «01.07» живёт отдельно у каждого вида.
        DocumentKind kind;

        try
        {
            // Без вида — пояснительная записка: старый клиент поле не передаёт.
            kind = string.IsNullOrWhiteSpace(request.Kind)
                ? DocumentKinds.Default
                : DocumentKinds.ParseOrThrow(request.Kind);
        }
        catch (DomainException exception)
        {
            return Result<SchemaPackageDto>.Failure(Error.FromDomainException(exception));
        }

        var existing = await schemas.GetWithPackageAsync(kind, code, cancellationToken);

        var archive = SchemaPackage.Read(package.Content);

        if (!archive.IsValid)
            return Result<SchemaPackageDto>.Failure(
                Error.Business(archive.ErrorCode, archive.CompileError!));

        // Тот же архив повторно: комплект не меняется, значит и ответ — «без изменений».
        if (existing is not null && string.Equals(existing.Sha256, archive.PackageHash, StringComparison.Ordinal))
            return Result<SchemaPackageDto>.Success(
                new SchemaPackageDto(ToDto(existing), Existing: true, Changed: false, Warnings: []));

        // Повторная загрузка другого комплекта допустима, пока по версии не проверяли
        // документы: иначе уже выгруженный XML перестал бы соответствовать каталогу полей.
        if (existing is not null)
        {
            var used = await documents.CountBySchemaAsync(kind, code, cancellationToken);

            if (existing.PublishedAt is not null || existing.CompiledAt is not null)
                return Result<SchemaPackageDto>.Failure(
                    Error.Business(
                        ErrorCodes.SchemaImmutable,
                        $"Версия {existing.Code} опубликована: изменения комплекта оформляются новой версией схемы."));

            if (used > 0)
                return Result<SchemaPackageDto>.Failure(
                    Error.Business(
                        ErrorCodes.SchemaInUse,
                        $"По версии {existing.Code} уже заполняется документов: {used}. Изменения комплекта — новой версией."));
        }

        // Манифест описывает конкретную версию: чужой манифест ломает каталог полей.
        if (archive.ManifestSchemaCode is { Length: > 0 } manifestCode
            && !string.Equals(manifestCode.Trim(), code, StringComparison.OrdinalIgnoreCase))
            return Result<SchemaPackageDto>.Failure(
                Error.Business(
                    ErrorCodes.SchemaMismatch,
                    $"Манифест описывает версию {manifestCode}, а загружается {code}."));

        SchemaVersion version;

        try
        {
            version = existing ?? SchemaVersion.Register(
                kind,
                code,
                request.Title,
                request.EffectiveFrom ?? now,
                now,
                currentUser.Name);

            if (existing is not null)
                version.Update(request.Title, request.EffectiveFrom ?? existing.EffectiveFrom, now, currentUser.Name);

            // Файлы байтами: набор схем собирается только по полному комплекту.
            version.ReplacePackage(
                archive.Entries
                    .Select(entry => new Domain.Schemas.SchemaPackageFile(
                        entry.Kind,
                        entry.Path,
                        entry.ContentType,
                        entry.Content,
                        now,
                        currentUser.Name))
                    .ToArray(),
                now,
                currentUser.Name);

            version.MarkCompiled(
                archive.EntryPoint,
                archive.TargetNamespace,
                archive.Fields,
                now,
                currentUser.Name,
                archive.ManifestSha256,
                archive.Sections);

            // Реестр и срок действия — часть публикации, а не отдельная правка.
            version.Describe(request.RegistryCode, request.EffectiveTo, request.IsPublic ?? true, now, currentUser.Name);

            if (!request.IsActive)
                version.Deactivate(now, currentUser.Name);

            if (request.IsDefault)
                await AssignDefaultAsync(version, now, cancellationToken);

            if (existing is null)
                await schemas.AddAsync(version, cancellationToken);

            var saved = await unitOfWork.TrySaveAsync(cancellationToken);

            if (saved.IsFailure)
                return Result<SchemaPackageDto>.Failure(saved.Error);
        }
        catch (DomainException exception)
        {
            return Result<SchemaPackageDto>.Failure(Error.FromDomainException(exception));
        }

        // Справочники схемы наполняются компиляцией: у 01.06 и 01.07 значения разные,
        // вручную они не правятся, поэтому сбой синхронизации не отменяет публикацию
        // комплекта — он виден в журнале, а значения обновятся следующей загрузкой.
        if (archive.DictionariesOrEmpty.Count > 0)
            await dictionaries.SyncAsync(code, archive.DictionariesOrEmpty, currentUser.Name, cancellationToken);

        // Комплект заменён у существующей версии: ответ 200, новая версия — 201.
        var created = existing is null;

        return Result<SchemaPackageDto>.Success(
            new SchemaPackageDto(ToDto(version), Existing: !created, Changed: true, archive.WarningsOrEmpty));
    }

    /// <summary>Версия по умолчанию одна на сервис: прежнюю снимаем тем же сохранением.</summary>
    private async Task AssignDefaultAsync(
        SchemaVersion version,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var active = await schemas.GetActiveAsync(version.Kind, cancellationToken);

        // Версия по умолчанию одна на вид документа: у заключения своя.
        foreach (var other in active.Where(item => item.IsDefault && item.Code != version.Code))
            other.UnmarkDefault(now, currentUser.Name);

        version.MarkDefault(now, currentUser.Name);
    }

    private async Task<Error?> EnsureServiceAdminAsync(CancellationToken cancellationToken)
    {
        if (currentUser.Id is not { } userId)
            return Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход.");

        var user = await users.GetTrackedAsync(userId, cancellationToken);

        if (user is null)
            return Error.NotFound("Пользователь", userId);

        if (!user.IsActive)
            return Error.Business(ErrorCodes.UserInactive, "Учётная запись заблокирована.");

        // Роль организации здесь не подходит: схема общая для всех организаций.
        return user.IsServiceAdmin
            ? null
            : Error.Forbidden("Загрузка версий схем доступна администратору сервиса.");
    }

    private static SchemaVersionDetailsDto ToDto(SchemaVersion version) =>
        SchemaVersionService.ToDetails(version);
}
