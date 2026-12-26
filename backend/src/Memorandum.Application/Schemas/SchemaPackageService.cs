using FluentValidation;
using Microsoft.Extensions.Logging;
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
/// Загрузка схемы сервисным администратором: файл XSD, компиляция, каталог полей.
/// </summary>
/// <remarks>
/// Доступ — только <see cref="User.IsServiceAdmin"/>: версия схемы общая для всех
/// организаций, поэтому её публикация не может быть правом администратора организации.
/// Битый файл и неработающая схема — ответ 422 с текстом ошибки компиляции:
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
    IValidator<UploadSchemaVersionRequest> validator,
    ILogger<SchemaPackageService> logger) : ISchemaPackageService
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
        string kind;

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

        // Источник шаблона — только схема: один файл XSD, без архива и манифеста.
        var archive = SchemaPackage.Read(package.Content, package.FileName, request.RootSection);

        if (!archive.IsValid)
        {
            if (!string.IsNullOrWhiteSpace(archive.CompileDiagnostic))
                logger.LogWarning(
                    "XSD compile failed for schema {SchemaCode}: {Diagnostic}",
                    code,
                    archive.CompileDiagnostic);

            return Result<SchemaPackageDto>.Failure(
                Error.Business(archive.ErrorCode, archive.CompileError!));
        }

        // Тот же файл повторно: схема не меняется, значит и ответ — «без изменений».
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

        SchemaVersion version;

        try
        {
            version = existing ?? SchemaVersion.Register(
                kind,
                request.KindTitle,
                code,
                request.Title,
                Utc(request.EffectiveFrom) ?? now,
                now,
                currentUser.Name);

            if (existing is not null)
            {
                version.Update(request.Title, Utc(request.EffectiveFrom) ?? existing.EffectiveFrom, now, currentUser.Name);

                // Название вида уточняется повторной загрузкой: из XSD оно не выводится.
                if (!string.IsNullOrWhiteSpace(request.KindTitle))
                    version.RenameKind(request.KindTitle, now, currentUser.Name);
            }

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
                archive.PackageHash,
                archive.Sections);

            // Реестр и срок действия — часть публикации, а не отдельная правка.
            version.Describe(request.RegistryCode, Utc(request.EffectiveTo), request.IsPublic ?? true, now, currentUser.Name);

            if (!request.IsActive)
                version.Deactivate(now, currentUser.Name);

            if (request.IsDefault)
            {
                // [fix(audit-2026-12-26)] Снимаем прежнюю схему по умолчанию на отслеживаемой сущности
                // и сохраняем в одной транзакции, иначе уникальный частичный индекс ux_schema_versions_kind_default даёт 409.
                await unitOfWork.ExecuteInTransactionAsync(async token =>
                {
                    var currentDefault = await schemas.GetDefaultAsync(version.Kind, token);
                    if (currentDefault is not null && currentDefault.Id != version.Id)
                    {
                        currentDefault.UnmarkDefault(now, currentUser.Name);
                        await unitOfWork.SaveChangesAsync(token);
                    }

                    version.MarkDefault(now, currentUser.Name);
                    if (existing is null)
                        await schemas.AddAsync(version, token);

                    await unitOfWork.SaveChangesAsync(token);
                    return true;
                }, cancellationToken);
            }
            else
            {
                if (existing is null)
                    await schemas.AddAsync(version, cancellationToken);

                var saved = await unitOfWork.TrySaveAsync(cancellationToken);

                if (saved.IsFailure)
                    return Result<SchemaPackageDto>.Failure(saved.Error);
            }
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

    // [fix(audit-2026-12-26)] Прежний AssignDefaultAsync использовал GetActiveAsync (AsNoTracking); логика перенесена в транзакцию с GetDefaultAsync.

    private static DateTime? Utc(DateTime? value) => value is null ? null : Utc(value.Value);

    private static DateTime Utc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        // Date-only inputs have no offset; interpret their midnight as UTC consistently.
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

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
