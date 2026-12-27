using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Documents.Models;
using Memorandum.Application.Documents.Xml;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Projects;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents;

/// <summary>
/// Редактор пояснительной записки: карточка, разделы, участники, версии, прогресс.
/// </summary>
/// <remarks>
/// Доступ тот же, что у остальных операций с документами: чтение — любая роль
/// организации, запись — администратор и редактор. Чужой документ неотличим
/// от несуществующего (404), архивный доступен только для чтения
/// (<c>DOCUMENT_ARCHIVED</c> при попытке правки).
/// </remarks>
public sealed class DocumentEditorService(
    IDocumentRepository documents,
    IProjectRepository projects,
    IOrganizationRepository organizations,
    ISchemaVersionRepository schemas,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IUserRepository? users = null,
    SchemaSetCache? schemaSets = null) : IDocumentEditorService
{
    public async Task<Result<DocumentDetailsDto>> GetAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);
        if (access.IsFailure)
            return Result<DocumentDetailsDto>.Failure(access.Error);

        return Result<DocumentDetailsDto>.Success(await ToDetailsAsync(access.Value.Document, cancellationToken));
    }

    public async Task<Result<DocumentDetailsDto>> UpdateAsync(
        long documentId,
        UpdateDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result<DocumentDetailsDto>.Failure(access.Error);

        var document = access.Value.Document;
        var now = timeProvider.GetUtcNow().UtcDateTime;

        try
        {
            if (request.Title is { } title)
            {
                var trimmed = title.Trim();

                if (!string.Equals(trimmed, document.Title, StringComparison.Ordinal)
                    && await documents.HasTitleAsync(document.ProjectId, trimmed, cancellationToken))
                    return Result<DocumentDetailsDto>.Failure(TitleDuplicate());

                document.Rename(trimmed, now, currentUser.Name);
            }

            if (request.ResponsibleUserId is { } responsibleId)
                document.AssignResponsible(responsibleId, now, currentUser.Name);

            // [fix(versions-schema-xsd)] Смена активной XML-схемы существующего документа с неразрушающим переносом данных.
            if (request.SchemaCode is { } rawSchemaCode)
            {
                var targetSchemaResult = await ResolveTargetSchemaAsync(
                    document,
                    rawSchemaCode,
                    request.Kind,
                    cancellationToken);
                if (targetSchemaResult.IsFailure)
                    return Result<DocumentDetailsDto>.Failure(targetSchemaResult.Error);

                var targetSchema = targetSchemaResult.Value;
                if (targetSchema.Id != document.SchemaVersionId)
                {
                    var oldSchema = document.SchemaVersion;
                    var targetCompiled = schemaSets?.Get(targetSchema);
                    var remapped = RemapDataForSchemaSwitch(document.DataJson, oldSchema, targetSchema, targetCompiled);
                    document.ChangeSchema(targetSchema, now, currentUser.Name);
                    if (!string.Equals(remapped, document.DataJson, StringComparison.Ordinal))
                        document.ReplaceData(remapped, now, currentUser.Name);
                }
            }
        }
        catch (DomainException exception)
        {
            return Result<DocumentDetailsDto>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);
        if (saved.IsFailure)
            return Result<DocumentDetailsDto>.Failure(saved.Error);

        return Result<DocumentDetailsDto>.Success(await ToDetailsAsync(document, cancellationToken));
    }

    public async Task<Result<IReadOnlyList<DocumentSectionDto>>> GetSectionsAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);
        if (access.IsFailure)
            return Result<IReadOnlyList<DocumentSectionDto>>.Failure(access.Error);

        return Result<IReadOnlyList<DocumentSectionDto>>.Success(Sections(access.Value.Document));
    }

    public async Task<Result<DocumentSectionDto>> FillSectionAsync(
        long documentId,
        string sectionCode,
        FillSectionRequest request,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result<DocumentSectionDto>.Failure(access.Error);

        var document = access.Value.Document;
        var schema = document.SchemaVersion;
        var code = sectionCode?.Trim() ?? string.Empty;

        // Раздел обязан быть в манифесте версии: у второго вида документа свои коды,
        // и запись в неизвестный раздел потерялась бы в прогрессе и предпросмотре.
        var codes = SchemaSections.Codes(schema);
        var known = codes.FirstOrDefault(item => string.Equals(item, code, StringComparison.OrdinalIgnoreCase));

        if (known is null)
            return Result<DocumentSectionDto>.Failure(Error.Business(
                ErrorCodes.SectionNotFound,
                $"Раздел «{code}» не объявлен в версии схемы {schema?.Code ?? "—"}. " +
                $"Допустимо: {string.Join(", ", codes)}."));

        try
        {
            document.FillSection(
                known,
                request.DataJson,
                timeProvider.GetUtcNow().UtcDateTime,
                currentUser.Name);
        }
        catch (DomainException exception)
        {
            return Result<DocumentSectionDto>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);
        if (saved.IsFailure)
            return Result<DocumentSectionDto>.Failure(saved.Error);

        var title = schema is { Sections.Count: > 0 }
            ? schema.Sections.First(section => string.Equals(section.Code, known, StringComparison.OrdinalIgnoreCase)).Title
            : TitleOf(known);

        return Result<DocumentSectionDto>.Success(DocumentSectionDto.From(document, known, title));
    }

    public async Task<Result<IReadOnlyList<DocumentParticipantDto>>> GetParticipantsAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);
        if (access.IsFailure)
            return Result<IReadOnlyList<DocumentParticipantDto>>.Failure(access.Error);

        return Result<IReadOnlyList<DocumentParticipantDto>>.Success(
            access.Value.Document.Participants
                .OrderBy(participant => participant.Order)
                .Select(participant => new DocumentParticipantDto(
                    participant.Kind,
                    participant.Kind.ToString(),
                    participant.PartyType,
                    participant.PartyType.ToString(),
                    participant.FullName,
                    participant.Position,
                    participant.Snils,
                    participant.NrsNopriz,
                    participant.Order))
                .ToArray());
    }

    public async Task<Result<DocumentCompletionDto>> GetCompletionAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);
        if (access.IsFailure)
            return Result<DocumentCompletionDto>.Failure(access.Error);

        var document = access.Value.Document;
        // Версия документа уже пришла вместе с ним: без неё ищем по виду и коду.
        var schema = document.SchemaVersion
                     ?? await schemas.GetByCodeAsync(document.Kind, document.SchemaVersion?.Code ?? string.Empty, cancellationToken);

        return Result<DocumentCompletionDto>.Success(Completion(document, schema, schemaSets?.Get(schema)));
    }

    public async Task<Result<IReadOnlyList<DocumentVersionDto>>> GetVersionsAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);
        if (access.IsFailure)
            return Result<IReadOnlyList<DocumentVersionDto>>.Failure(access.Error);

        var document = access.Value.Document;
        var activeNumber = ResolveActiveVersionNumber(document);

        return Result<IReadOnlyList<DocumentVersionDto>>.Success(
            document.Versions
                .OrderByDescending(version => version.Number)
                .Select(version => ToVersionDto(document, version, activeNumber))
                .ToArray());
    }

    public async Task<Result<DocumentVersionDetailsDto>> GetVersionAsync(
        long documentId,
        int number,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);
        if (access.IsFailure)
            return Result<DocumentVersionDetailsDto>.Failure(access.Error);

        var document = access.Value.Document;
        var version = document.Versions.FirstOrDefault(item => item.Number == number);

        if (version is null)
            return Result<DocumentVersionDetailsDto>.Failure(Error.NotFound("Версия документа", number));

        var activeNumber = ResolveActiveVersionNumber(document);

        // [fix(versions-schema-xsd)] Возвращаем чистый JSON без __meta, а код схемы и признак текущей — отдельными полями.
        return Result<DocumentVersionDetailsDto>.Success(new DocumentVersionDetailsDto(
            version.Number,
            version.CreatedAt,
            version.UpdatedBy,
            version.Comment,
            version.IsAuto,
            DocumentStatusCodes.ToCode(version.Status),
            DocumentData.StripMeta(version.DataJson),
            version.SchemaCode ?? document.SchemaVersion?.Code ?? string.Empty,
            activeNumber.HasValue && version.Number == activeNumber.Value,
            version.UpdatedAt));
    }

    public async Task<Result<DocumentVersionDto>> CreateVersionAsync(
        long documentId,
        CreateVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result<DocumentVersionDto>.Failure(access.Error);

        var document = access.Value.Document;
        DocumentVersion version;

        try
        {
            version = document.AddVersion(
                timeProvider.GetUtcNow().UtcDateTime,
                request.Comment,
                isAuto: false,
                currentUser.Name);
        }
        catch (DomainException exception)
        {
            return Result<DocumentVersionDto>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);
        if (saved.IsFailure)
            return Result<DocumentVersionDto>.Failure(saved.Error);

        return Result<DocumentVersionDto>.Success(ToVersionDto(document, version, version.Number));
    }

    /// <summary>[fix(versions-schema-xsd)] Обновляет указанную версию текущим содержимым и текущей схемой документа.</summary>
    public async Task<Result<DocumentVersionDto>> UpdateVersionAsync(
        long documentId,
        int number,
        UpdateVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result<DocumentVersionDto>.Failure(access.Error);

        var document = access.Value.Document;
        DocumentVersion version;

        try
        {
            version = document.UpdateVersion(
                number,
                timeProvider.GetUtcNow().UtcDateTime,
                request.Comment,
                currentUser.Name);
        }
        catch (DomainException exception)
        {
            return Result<DocumentVersionDto>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);
        if (saved.IsFailure)
            return Result<DocumentVersionDto>.Failure(saved.Error);

        return Result<DocumentVersionDto>.Success(ToVersionDto(document, version, version.Number));
    }

    public async Task<Result<IReadOnlyList<DocumentImportHistoryDto>>> GetImportsAsync(
        long documentId, CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);
        if (access.IsFailure) return Result<IReadOnlyList<DocumentImportHistoryDto>>.Failure(access.Error);
        return Result<IReadOnlyList<DocumentImportHistoryDto>>.Success(access.Value.Document.Imports
            .OrderByDescending(item => item.ImportedAt)
            .Select(item => new DocumentImportHistoryDto(item.Id, item.FileName, item.DetectedSchemaCode,
                item.ImportedFields, item.Status.ToString(), item.Warnings.Count, item.ImportedAt, item.UpdatedBy))
            .ToArray());
    }

    public async Task<Result<DocumentImportOriginalDto>> GetImportOriginalAsync(
        long documentId, long importId, CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);
        if (access.IsFailure) return Result<DocumentImportOriginalDto>.Failure(access.Error);
        var import = access.Value.Document.Imports.FirstOrDefault(item => item.Id == importId);
        if (import is null) return Result<DocumentImportOriginalDto>.Failure(Error.NotFound("Импорт", importId));
        if (import.OriginalFile is null) return Result<DocumentImportOriginalDto>.Failure(
            Error.Business(ErrorCodes.StorageUnavailable, "Исходный файл импорта недоступен."));
        return Result<DocumentImportOriginalDto>.Success(new DocumentImportOriginalDto(import.FileName, import.OriginalFile));
    }

    public async Task<Result<IReadOnlyList<DocumentVersionDiffDto>>> GetVersionDiffAsync(
        long documentId, int from, int to, CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);
        if (access.IsFailure) return Result<IReadOnlyList<DocumentVersionDiffDto>>.Failure(access.Error);
        var document = access.Value.Document;
        var left = document.Versions.FirstOrDefault(version => version.Number == from);
        var right = document.Versions.FirstOrDefault(version => version.Number == to);
        if (left is null || right is null)
            return Result<IReadOnlyList<DocumentVersionDiffDto>>.Failure(Error.NotFound("Версия документа", left is null ? from : to));

        var before = DocumentFields.Sections(left.DataJson);
        var after = DocumentFields.Sections(right.DataJson);
        var fields = document.SchemaVersion?.Fields ?? [];
        var changes = new List<DocumentVersionDiffDto>();
        foreach (var field in fields)
        {
            before.TryGetValue(field.Section, out var oldSection);
            after.TryGetValue(field.Section, out var newSection);
            var oldValue = RawValue(oldSection, field.Section, field.FieldId);
            var newValue = RawValue(newSection, field.Section, field.FieldId);
            if (string.Equals(oldValue, newValue, StringComparison.Ordinal)) continue;
            var state = oldValue is null ? "added" : newValue is null ? "removed" : "changed";
            changes.Add(new DocumentVersionDiffDto(field.FieldId, state, oldValue, newValue));
        }
        return Result<IReadOnlyList<DocumentVersionDiffDto>>.Success(changes);
    }

    private static string? RawValue(JsonElement? data, string section, string fieldId)
    {
        if (data is not { ValueKind: JsonValueKind.Object } value) return null;
        foreach (var path in DocumentFields.FieldPaths(section, fieldId))
            if (DocumentFields.TryGet(value, path, out var found) && DocumentFields.IsFilled(found))
                return found.GetRawText();
        return null;
    }

    public async Task<Result<IReadOnlyList<DocumentCheckDto>>> GetChecksAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        // Проверки читаются и по архивному документу: история нужна при разборе
        // замечаний, а архив как раз и означает «больше не правим».
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken, includeDeleted: true);
        if (access.IsFailure)
            return Result<IReadOnlyList<DocumentCheckDto>>.Failure(access.Error);

        var document = access.Value.Document;
        var schemaCode = document.SchemaVersion?.Code ?? string.Empty;

        var checks = document.Checks
            .OrderByDescending(check => check.CheckedAt)
            .Select(check => DocumentCheckRules.ToDto(check, schemaCode, document.DataVersion))
            .ToArray();

        return Result<IReadOnlyList<DocumentCheckDto>>.Success(checks);
    }

    public Task<Result> DeleteAsync(long documentId, CancellationToken cancellationToken = default) =>
        ChangeDeletionAsync(documentId, delete: true, cancellationToken);

    public Task<Result> RestoreAsync(long documentId, CancellationToken cancellationToken = default) =>
        ChangeDeletionAsync(documentId, delete: false, cancellationToken);

    private async Task<Result> ChangeDeletionAsync(
        long documentId,
        bool delete,
        CancellationToken cancellationToken)
    {
        // Удалённый документ тоже находится: повторное удаление — не ошибка,
        // а восстановление обязано работать именно с ним.
        var access = await ResolveAsync(documentId, requireWrite: true, cancellationToken, includeDeleted: true);

        if (access.IsFailure)
            return Result.Failure(access.Error);

        var document = access.Value.Document;

        // Повторное нажатие не ошибка: документ уже в нужном состоянии.
        if (document.IsDeleted == delete)
            return Result.Success();

        var now = timeProvider.GetUtcNow().UtcDateTime;

        if (delete)
            document.Delete(now, currentUser.Name);
        else
            document.Restore(now, currentUser.Name);

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);
        return saved.IsFailure ? Result.Failure(saved.Error) : Result.Success();
    }

    public async Task<Result<DocumentDetailsDto>> RestoreVersionAsync(
        long documentId,
        int number,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result<DocumentDetailsDto>.Failure(access.Error);

        var document = access.Value.Document;

        // [fix(versions-schema-xsd)] + [fix(audit-2026-12-26)] Если версия сохранялась с другой XML-схемой или видом,
        // подгружаем отслеживаемую SchemaVersion строго по (kind, code); если схема удалена — возвращаем ошибку, а не портим данные.
        SchemaVersion? targetSchema = null;
        var existingVersion = document.Versions.FirstOrDefault(item => item.Number == number);
        if (existingVersion?.SchemaCode is { Length: > 0 } versionSchemaCode)
        {
            var versionKind = string.IsNullOrWhiteSpace(existingVersion.SchemaKind)
                ? document.Kind
                : existingVersion.SchemaKind;
            var schemaChanged =
                !string.Equals(versionSchemaCode, document.SchemaVersion?.Code, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(versionKind, document.Kind, StringComparison.OrdinalIgnoreCase);

            if (schemaChanged)
            {
                targetSchema = await schemas.GetWithPackageAsync(versionKind, versionSchemaCode, cancellationToken);
                if (targetSchema is null)
                    return Result<DocumentDetailsDto>.Failure(Error.Business(
                        ErrorCodes.SchemaNotFound,
                        $"Версия схемы «{versionSchemaCode}» ({versionKind}), в которой сохранена редакция №{number}, больше не существует."));
            }
        }

        try
        {
            document.RestoreVersion(number, timeProvider.GetUtcNow().UtcDateTime, currentUser.Name, targetSchema);
        }
        catch (DomainException exception)
        {
            return Result<DocumentDetailsDto>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);
        return saved.IsFailure
            ? Result<DocumentDetailsDto>.Failure(saved.Error)
            : Result<DocumentDetailsDto>.Success(await ToDetailsAsync(document, cancellationToken));
    }

    private static int? ResolveActiveVersionNumber(Document document)
    {
        if (document.ActiveVersionNumber is { } num && document.Versions.Any(v => v.Number == num))
            return num;

        return document.Versions.Count > 0
            ? document.Versions.Max(v => v.Number)
            : null;
    }

    private static DocumentVersionDto ToVersionDto(Document document, DocumentVersion version, int? activeNumber) =>
        new(
            version.Number,
            version.CreatedAt,
            version.UpdatedBy,
            version.Comment,
            version.IsAuto,
            DocumentStatusCodes.ToCode(version.Status),
            version.SchemaCode ?? document.SchemaVersion?.Code ?? string.Empty,
            activeNumber.HasValue && version.Number == activeNumber.Value,
            version.UpdatedAt);

    private async Task<Result<SchemaVersion>> ResolveTargetSchemaAsync(
        Document document,
        string rawSchemaCode,
        string? rawKind,
        CancellationToken cancellationToken)
    {
        var code = rawSchemaCode.Trim();
        if (code.Length == 0)
            return Result<SchemaVersion>.Failure(Error.Business(ErrorCodes.Required, "Укажите код версии схемы."));

        var isServiceAdmin = currentUser.Id is { } uid
                             && users is not null
                             && (await users.GetByIdAsync(uid, cancellationToken))?.IsServiceAdmin == true;

        if (!string.IsNullOrWhiteSpace(rawKind))
        {
            string kind;
            try
            {
                kind = DocumentKinds.ParseOrThrow(rawKind);
            }
            catch (DomainException ex)
            {
                return Result<SchemaVersion>.Failure(Error.FromDomainException(ex));
            }

            var exact = await schemas.GetWithPackageAsync(kind, code, cancellationToken);
            if (exact is null || (!exact.IsPublic && !isServiceAdmin))
                return Result<SchemaVersion>.Failure(Error.NotFound("Версия схемы", code));

            return Result<SchemaVersion>.Success(exact);
        }

        var sameKind = await schemas.GetWithPackageAsync(document.Kind, code, cancellationToken);
        if (sameKind is not null && (sameKind.IsPublic || isServiceAdmin))
            return Result<SchemaVersion>.Success(sameKind);

        // GetActiveAsync использует AsNoTracking — найденную версию обязательно перезагружаем отслеживаемой.
        var active = await schemas.GetActiveAsync(kind: null, cancellationToken);
        var matches = active
            .Where(s => string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase)
                        && (s.IsPublic || isServiceAdmin))
            .ToArray();

        if (matches.Length == 0)
            return Result<SchemaVersion>.Failure(Error.NotFound("Версия схемы", code));

        if (matches.Length > 1)
            return Result<SchemaVersion>.Failure(Error.Business(
                ErrorCodes.SchemaAmbiguous,
                $"Код схемы «{code}» используется в нескольких видах документов — уточните вид."));

        var tracked = await schemas.GetWithPackageAsync(matches[0].Kind, matches[0].Code, cancellationToken);
        return tracked is null || (!tracked.IsPublic && !isServiceAdmin)
            ? Result<SchemaVersion>.Failure(Error.NotFound("Версия схемы", code))
            : Result<SchemaVersion>.Success(tracked);
    }

    /// <summary>
    /// [fix(versions-schema-xsd)] + [fix(audit-2026-12-26)] Неразрушающий структурный перенос значений при смене XML-схемы:
    /// фиксирует уже существовавшие разделы ДО цикла, переносит повторяющиеся массивы и объекты без сплющивания,
    /// учитывает обёрнутый корень (после импорта XML) и синхронизирует /Meta/File/Version из XSD-дефолта или совместимого кода.
    /// </summary>
    private static string RemapDataForSchemaSwitch(
        string? dataJson,
        SchemaVersion? oldSchema,
        SchemaVersion newSchema,
        CompiledSchema? targetCompiled = null)
    {
        if (string.IsNullOrWhiteSpace(dataJson) || oldSchema is null)
            return dataJson ?? "{}";

        JsonObject root;
        try
        {
            root = JsonNode.Parse(dataJson) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            return dataJson;
        }

        // Фиксируем разделы, которые уже существовали в документе ДО цикла переноса
        // (иначе после первого записанного поля в новый раздел остальные поля пропускались).
        var preExistingSections = new HashSet<string>(
            root.Where(kv => kv.Value is JsonObject && !string.Equals(kv.Key, DocumentData.MetaKey, StringComparison.OrdinalIgnoreCase))
                .Select(kv => kv.Key),
            StringComparer.OrdinalIgnoreCase);

        var oldSections = DocumentFields.Sections(dataJson);
        var oldNodesByXmlPath = new Dictionary<string, (JsonNode Node, string SourceSection)>(StringComparer.OrdinalIgnoreCase);
        var oldContainerNodesByXmlPath = new Dictionary<string, (JsonNode Node, string SourceSection)>(StringComparer.OrdinalIgnoreCase);

        foreach (var field in oldSchema.Fields)
        {
            if (string.IsNullOrWhiteSpace(field.XmlPath))
                continue;
            if (!oldSections.TryGetValue(field.Section, out var secData) || secData.ValueKind != JsonValueKind.Object)
                continue;

            var xmlPath = field.XmlPath.Trim();
            if (TryExtractSubtree(secData, field, out var node, out var containerPath, out var containerNode))
            {
                if (containerPath is not null && containerNode is not null)
                    oldContainerNodesByXmlPath.TryAdd(containerPath, (containerNode, field.Section));
                if (node is not null)
                    oldNodesByXmlPath.TryAdd(xmlPath, (node, field.Section));
            }
        }

        var changed = false;
        var copiedContainers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var targetField in newSchema.Fields)
        {
            if (string.IsNullOrWhiteSpace(targetField.XmlPath))
                continue;

            var xmlPath = targetField.XmlPath.Trim();
            var isMetaVersion = xmlPath.EndsWith("/Meta/File/Version", StringComparison.OrdinalIgnoreCase);
            var hadTargetSection = preExistingSections.Contains(targetField.Section);

            // 1. Сначала пробуем перенести повторяющийся контейнер (массив объектов MainTEI[], ObjectPart[] и т.д.) целиком.
            // [fix(audit-2026-12-26-v2)] Обновляем целевой раздел из oldSchema даже при обратном переключении (A -> B -> правка B -> A),
            // если исходный и целевой разделы различаются.
            foreach (var (cPath, (cNode, cSourceSection)) in oldContainerNodesByXmlPath)
            {
                if (!xmlPath.StartsWith(cPath + "/", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (hadTargetSection && string.Equals(cSourceSection, targetField.Section, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!copiedContainers.Add($"{targetField.Section}::{cPath}"))
                    continue;

                SetSubtreeInSection(root, targetField.Section, cPath, cNode.DeepClone());
                changed = true;
            }

            if (!oldNodesByXmlPath.TryGetValue(xmlPath, out var sourceEntry))
                continue;

            var (sourceNode, sourceSection) = sourceEntry;
            var crossSectionUpdate = !string.Equals(sourceSection, targetField.Section, StringComparison.OrdinalIgnoreCase);

            if (isMetaVersion)
            {
                var currentStr = sourceNode is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : sourceNode.ToJsonString().Trim('"');
                var desiredVersion = ResolveMetaFileVersion(xmlPath, oldSchema.Code, newSchema, targetField, targetCompiled, currentStr);
                if (desiredVersion is not null && !string.Equals(desiredVersion, currentStr, StringComparison.Ordinal))
                {
                    SetNodeInSection(root, targetField, JsonValue.Create(desiredVersion)!);
                    changed = true;
                }
                else if (!hadTargetSection || crossSectionUpdate)
                {
                    SetNodeInSection(root, targetField, sourceNode.DeepClone());
                    changed = true;
                }
                continue;
            }

            if (!hadTargetSection || crossSectionUpdate)
            {
                SetNodeInSection(root, targetField, sourceNode.DeepClone());
                changed = true;
            }
        }

        return changed
            ? root.ToJsonString(new JsonSerializerOptions
            {
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            })
            : dataJson;
    }

    private static string? ResolveMetaFileVersion(
        string xmlPath,
        string oldSchemaCode,
        SchemaVersion newSchema,
        SchemaField targetField,
        CompiledSchema? targetCompiled,
        string currentValue)
    {
        if (targetCompiled?.DefaultValues.TryGetValue(xmlPath, out var xsdDefault) == true
            && !string.IsNullOrWhiteSpace(xsdDefault))
            return xsdDefault;

        if (!string.Equals(currentValue, oldSchemaCode, StringComparison.OrdinalIgnoreCase))
            return null;

        if (targetField.Kind == FieldKind.Number
            && !decimal.TryParse(newSchema.Code, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
            return null;

        return newSchema.Code;
    }

    private static bool TryExtractSubtree(
        JsonElement sectionData,
        SchemaField field,
        out JsonNode? leafNode,
        out string? arrayContainerXmlPath,
        out JsonNode? arrayContainerNode)
    {
        leafNode = null;
        arrayContainerXmlPath = null;
        arrayContainerNode = null;

        var xmlSegs = field.XmlPath!.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (xmlSegs.Length < 2)
            return false;

        var rootElem = xmlSegs[0];
        var current = sectionData;
        if (DocumentFields.TryGetPropertyIgnoreCase(current, rootElem, out var wrapped)
            && wrapped.ValueKind == JsonValueKind.Object)
            current = wrapped;
        else if (DocumentFields.TryGetPropertyIgnoreCase(current, field.Section, out var secWrapped)
                 && secWrapped.ValueKind == JsonValueKind.Object)
            current = secWrapped;

        for (var i = 1; i < xmlSegs.Length; i++)
        {
            var seg = xmlSegs[i];
            if (current.ValueKind != JsonValueKind.Object
                || !DocumentFields.TryGetPropertyIgnoreCase(current, seg, out var next))
                return false;

            if (next.ValueKind == JsonValueKind.Array && i < xmlSegs.Length - 1)
            {
                arrayContainerXmlPath = "/" + string.Join('/', xmlSegs[..(i + 1)]);
                arrayContainerNode = JsonNode.Parse(next.GetRawText());
                return arrayContainerNode is not null;
            }

            current = next;
        }

        if (current.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return false;
        if (current.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(current.GetString()))
            return false;

        leafNode = JsonNode.Parse(current.GetRawText());
        return leafNode is not null;
    }

    private static JsonObject GetOrCreateSectionContainer(JsonObject root, string sectionCode, string? xmlRootName)
    {
        var existingKey = root.FirstOrDefault(kv => string.Equals(kv.Key, sectionCode, StringComparison.OrdinalIgnoreCase)).Key;
        JsonObject sectionObj;
        if (existingKey is not null && root[existingKey] is JsonObject existingObj)
        {
            sectionObj = existingObj;
        }
        else
        {
            sectionObj = [];
            root[sectionCode] = sectionObj;
        }

        if (!string.IsNullOrWhiteSpace(xmlRootName))
        {
            var wrappedKey = sectionObj.FirstOrDefault(kv =>
                string.Equals(kv.Key, xmlRootName, StringComparison.OrdinalIgnoreCase) && kv.Value is JsonObject).Key;
            if (wrappedKey is not null && sectionObj[wrappedKey] is JsonObject wrappedObj)
                return wrappedObj;
        }

        return sectionObj;
    }

    private static void SetSubtreeInSection(JsonObject root, string sectionCode, string xmlContainerPath, JsonNode value)
    {
        var xmlSegs = xmlContainerPath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (xmlSegs.Length < 2)
            return;

        var current = GetOrCreateSectionContainer(root, sectionCode, xmlSegs[0]);
        for (var i = 1; i < xmlSegs.Length - 1; i++)
        {
            var seg = xmlSegs[i];
            var matchKey = current.FirstOrDefault(kv => string.Equals(kv.Key, seg, StringComparison.OrdinalIgnoreCase)).Key;
            if (matchKey is not null && current[matchKey] is JsonObject nextObj)
            {
                current = nextObj;
            }
            else
            {
                var next = new JsonObject();
                current[matchKey ?? seg] = next;
                current = next;
            }
        }

        var leafSeg = xmlSegs[^1];
        var existingLeaf = current.FirstOrDefault(kv => string.Equals(kv.Key, leafSeg, StringComparison.OrdinalIgnoreCase)).Key;
        current[existingLeaf ?? leafSeg] = value;
    }

    private static void SetNodeInSection(JsonObject root, SchemaField field, JsonNode value)
    {
        var xmlSegs = field.XmlPath!.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (xmlSegs.Length < 2)
            return;

        var current = GetOrCreateSectionContainer(root, field.Section, xmlSegs[0]);
        for (var i = 1; i < xmlSegs.Length - 1; i++)
        {
            var seg = xmlSegs[i];
            var matchKey = current.FirstOrDefault(kv => string.Equals(kv.Key, seg, StringComparison.OrdinalIgnoreCase)).Key;
            if (matchKey is not null && current[matchKey] is JsonArray)
                return; // Не затираем уже перенесённый повторяющийся массив объектов.

            if (matchKey is not null && current[matchKey] is JsonObject nextObj)
            {
                current = nextObj;
            }
            else
            {
                var next = new JsonObject();
                current[matchKey ?? seg] = next;
                current = next;
            }
        }

        var leafSeg = xmlSegs[^1];
        var existingLeaf = current.FirstOrDefault(kv => string.Equals(kv.Key, leafSeg, StringComparison.OrdinalIgnoreCase)).Key;
        current[existingLeaf ?? leafSeg] = value;
    }

    /// <summary>Карточка: список, снимок объекта, разделы, прогресс и участники.</summary>
    private async Task<DocumentDetailsDto> ToDetailsAsync(Document document, CancellationToken cancellationToken)
    {
        var project = document.Project ?? await projects.GetByIdAsync(document.ProjectId, cancellationToken);
        var organization = document.Organization
                           ?? await organizations.GetByIdAsync(document.OrganizationId, cancellationToken);

        var schema = document.SchemaVersion
                     ?? await schemas.GetByCodeAsync(document.Kind, document.SchemaVersion?.Code ?? string.Empty, cancellationToken);

        var listItem = new DocumentListItemDto(
            document.Id,
            document.ProjectId,
            project?.Name ?? string.Empty,
            document.Title,
            organization?.Name ?? string.Empty,
            document.UpdatedBy,
            DocumentStatusCodes.ToCode(document.Status),
            document.SchemaVersion?.Code ?? string.Empty,
            document.UpdatedAt,
            document.Kind,
            document.SchemaVersion?.TitleOfKind ?? DocumentKinds.ToTitle(document.Kind) ?? document.Kind);

        DocumentResponsibleDto? responsible = null;
        if (document.ResponsibleUserId is { } respId && users is not null)
        {
            var respUser = await users.GetByIdAsync(respId, cancellationToken);
            if (respUser is not null)
                responsible = new DocumentResponsibleDto(respUser.Id, respUser.FullName);
        }

        return new DocumentDetailsDto(
            listItem,
            DocumentObjectDto.From(document.Object),
            Sections(document),
            Completion(document, schema, schemaSets?.Get(schema)),
            document.Participants
                .OrderBy(participant => participant.Order)
                .Select(participant => new DocumentParticipantDto(
                    participant.Kind,
                    participant.Kind.ToString(),
                    participant.PartyType,
                    participant.PartyType.ToString(),
                    participant.FullName,
                    participant.Position,
                    participant.Snils,
                    participant.NrsNopriz,
                    participant.Order))
                .ToArray(),
            document.CanDownloadXml,
            responsible,
            ProjectIsArchived: project?.IsArchived ?? false);
    }

    /// <summary>Подпись раздела ПЗ: у комплекта без манифеста разделов другого источника нет.</summary>
    private static string TitleOf(string code) => SchemaSectionTitles.Of(code);

    /// <summary>
    /// Разделы карточки: из манифеста версии, а без него — десять разделов ПЗ.
    /// </summary>
    private static IReadOnlyList<DocumentSectionDto> Sections(Document document)
    {
        var schema = document.SchemaVersion;

        if (schema is { Sections.Count: > 0 })
            return schema.Sections
                .OrderBy(section => section.Order)
                .ThenBy(section => section.Code, StringComparer.Ordinal)
                .Select(section => DocumentSectionDto.From(document, section.Code, section.Title))
                .ToArray();

        return Enum.GetValues<DocumentSectionCode>()
            .Select(section => DocumentSectionDto.From(document, section))
            .ToArray();
    }

    /// <summary>
    /// Прогресс по каталогу полей версии схемы: заполненным считается поле,
    /// у которого в содержимом раздела есть непустое значение.
    /// </summary>
    /// <remarks>
    /// Каталог может быть пустым (комплект схемы ещё не загружен): тогда прогресс
    /// считается по разделам — заполнен раздел или нет, — иначе экран показывал бы 0 %
    /// у документа, в котором всё заполнено.
    /// </remarks>
    private static DocumentCompletionDto Completion(
        Document document,
        Domain.Schemas.SchemaVersion? schema,
        CompiledSchema? compiled = null)
    {
        var objects = ParseSections(document.DataJson);
        var sections = new List<DocumentSectionCompletionDto>();
        var filled = 0;
        var total = 0;

        foreach (var code in SchemaSections.Codes(schema))
        {
            var fields = SchemaFields.Of(schema, code);

            objects.TryGetValue(code, out var data);

            if (fields.Count == 0)
            {
                // Нет каталога: единица измерения прогресса — сам раздел.
                var isFilled = document.SectionData(code) is not null ? 1 : 0;
                filled += isFilled;
                total += 1;
                sections.Add(new DocumentSectionCompletionDto(code, isFilled, 1, 0));
                continue;
            }

            // [fix(form-validation)] + [fix(audit-2026-12-26-v2)] Передаём compiled и code в IsInactiveBranch,
            // чтобы прогресс заполнения учитывал все одиночные xs:choice (а не только ObjectDescription).
            var activeFields = fields
                .Where(field => !ObjectDescriptionScope.IsInactiveBranch(field, document.Object.ObjectKind, data, compiled, code))
                .ToArray();

            var sectionFilled = activeFields.Count(field => DocumentFields.HasValue(data, code, field));
            var required = activeFields.Count(field => field.Required);

            filled += sectionFilled;
            total += activeFields.Length;

            sections.Add(new DocumentSectionCompletionDto(code, sectionFilled, activeFields.Length, required));
        }

        var percent = total == 0 ? 0 : (int)Math.Round(filled * 100d / total, MidpointRounding.AwayFromZero);

        return new DocumentCompletionDto(percent, filled, total, sections);
    }

    /// <summary>Содержимое по разделам: ключ — код раздела.</summary>
    private static Dictionary<string, JsonElement> ParseSections(string? dataJson)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(dataJson))
            return result;

        try
        {
            using var document = JsonDocument.Parse(dataJson);

            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return result;

            foreach (var property in document.RootElement.EnumerateObject())
            {
                // [fix(versions-schema-xsd)] Пропускаем служебный ключ метаданных __meta.
                if (string.Equals(property.Name, DocumentData.MetaKey, StringComparison.OrdinalIgnoreCase))
                    continue;
                result[property.Name] = property.Value.Clone();
            }
        }
        catch (JsonException)
        {
            // Некорректный JSON в базе не должен ломать карточку: прогресс просто нулевой.
        }

        return result;
    }

    /// <summary>Документ организации пользователя: для чтения или для изменения.</summary>
    private async Task<Result<(Document Document, ActiveMembership Membership)>> ResolveAsync(
        long documentId,
        bool requireWrite,
        CancellationToken cancellationToken,
        bool includeDeleted = false)
    {
        if (currentUser.Id is not { } userId)
            return Result<(Document, ActiveMembership)>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        var membership = await organizations.GetActiveMembershipAsync(userId, cancellationToken);

        if (membership is null)
            return Result<(Document, ActiveMembership)>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Пользователь не состоит в организации."));

        if (requireWrite && !membership.CanWrite)
            return Result<(Document, ActiveMembership)>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Роль не позволяет изменять документы."));

        // [fix(audit-2026-12-26)] Не бросаем необработанный ValidationException (HTTP 500) при documentId <= 0.
        if (documentId <= 0)
            return Result<(Document, ActiveMembership)>.Failure(Error.NotFound("Документ", documentId));

        var document = await documents.GetDetailsAsync(documentId, cancellationToken);

        if (document is null
            || document.OrganizationId != membership.OrganizationId
            || (document.IsDeleted && !includeDeleted))
            return Result<(Document, ActiveMembership)>.Failure(Error.NotFound("Документ", documentId));

        // [fix(audit-2026-12-26)] Архивный проект доступен только для чтения: блокируем изменения его документов.
        if (requireWrite && document.Project?.IsArchived == true)
            return Result<(Document, ActiveMembership)>.Failure(Error.Business(
                ErrorCodes.ProjectArchived,
                "Нельзя изменять документы в архивном проекте."));

        return Result<(Document, ActiveMembership)>.Success((document, membership));
    }

    private static Error TitleDuplicate() =>
        Error.Business(ErrorCodes.DocumentTitleDuplicate, "Документ с таким заголовком в проекте уже есть.");

    public async Task<Result<DocumentDetailsDto>> UpdateObjectAsync(
        long documentId,
        UpdateDocumentObjectRequest request,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result<DocumentDetailsDto>.Failure(access.Error);

        var document = access.Value.Document;

        try
        {
            // [fix(audit-2026-12-26-v2)] Пустая строка "" очищает опциональное поле (null = не передано, оставить прежним).
            document.Object.Change(
                request.ObjectName ?? document.Object.ObjectName,
                request.WorkType is { } workType ? ParseWorkType(workType) : document.Object.WorkType,
                request.ObjectKind is { } objectKind ? ParseObjectKind(objectKind) : document.Object.ObjectKind,
                ClearOrKeep(request.AddressText, document.Object.AddressText),
                ClearOrKeep(request.RegionCode, document.Object.RegionCode),
                ClearOrKeep(request.OktmoCode, document.Object.OktmoCode),
                ClearOrKeep(request.OktmoName, document.Object.OktmoName));

            document.MarkContentChanged(timeProvider.GetUtcNow().UtcDateTime, currentUser.Name);
        }
        catch (DomainException exception)
        {
            return Result<DocumentDetailsDto>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        return saved.IsFailure
            ? Result<DocumentDetailsDto>.Failure(saved.Error)
            : Result<DocumentDetailsDto>.Success(await ToDetailsAsync(document, cancellationToken));
    }

    public async Task<Result<IReadOnlyList<DocumentParticipantDto>>> AddParticipantAsync(
        long documentId,
        AddParticipantRequest request,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result<IReadOnlyList<DocumentParticipantDto>>.Failure(access.Error);

        var document = access.Value.Document;

        if (!Enum.TryParse<DocumentParticipantKind>(request.Kind, ignoreCase: true, out var kind) || !Enum.IsDefined(kind))
            return Result<IReadOnlyList<DocumentParticipantDto>>.Failure(Error.Business(
                ErrorCodes.Validation,
                $"Роль участника: допустимые значения — {string.Join(", ", Enum.GetNames<DocumentParticipantKind>())}."));

        if (!Enum.TryParse<PartyType>(request.PartyType, ignoreCase: true, out var partyType) || !Enum.IsDefined(partyType))
            return Result<IReadOnlyList<DocumentParticipantDto>>.Failure(Error.Business(
                ErrorCodes.Validation,
                $"Тип стороны: допустимые значения — {string.Join(", ", Enum.GetNames<PartyType>())}."));

        try
        {
            document.AddParticipant(
                kind,
                partyType,
                request.FullName,
                timeProvider.GetUtcNow().UtcDateTime,
                position: request.Position,
                snils: request.Snils,
                nrsNopriz: request.NrsNopriz,
                order: request.Order,
                createdBy: currentUser.Name);
        }
        catch (DomainException exception)
        {
            return Result<IReadOnlyList<DocumentParticipantDto>>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        return saved.IsFailure
            ? Result<IReadOnlyList<DocumentParticipantDto>>.Failure(saved.Error)
            : Result<IReadOnlyList<DocumentParticipantDto>>.Success(Participants(document));
    }

    public async Task<Result<IReadOnlyList<DocumentParticipantDto>>> UpdateParticipantAsync(
        long documentId,
        string kindCode,
        UpdateParticipantRequest request,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result<IReadOnlyList<DocumentParticipantDto>>.Failure(access.Error);

        var document = access.Value.Document;

        if (!Enum.TryParse<DocumentParticipantKind>(kindCode, ignoreCase: true, out var kind) || !Enum.IsDefined(kind))
            return Result<IReadOnlyList<DocumentParticipantDto>>.Failure(Error.Business(
                ErrorCodes.Validation,
                $"Роль участника: допустимые значения — {string.Join(", ", Enum.GetNames<DocumentParticipantKind>())}."));

        var participant = document.Participants.FirstOrDefault(item => item.Kind == kind);

        if (participant is null)
            return Result<IReadOnlyList<DocumentParticipantDto>>.Failure(
                Error.NotFound("Участник документа", kindCode));

        try
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;

            if (request.FullName is not null
                || request.Position is not null
                || request.Snils is not null
                || request.NrsNopriz is not null)
            {
                // [fix(audit-2026-12-26-v2)] Пустая строка "" очищает опциональные поля участника (должность/СНИЛС/НРС).
                participant.Change(
                    request.FullName ?? participant.FullName,
                    ClearOrKeep(request.Position, participant.Position),
                    ClearOrKeep(request.Snils, participant.Snils),
                    ClearOrKeep(request.NrsNopriz, participant.NrsNopriz),
                    now,
                    currentUser.Name);
            }

            if (request.Order is { } order)
                participant.Reorder(order, now, currentUser.Name);

            document.MarkContentChanged(now, currentUser.Name);
        }
        catch (DomainException exception)
        {
            return Result<IReadOnlyList<DocumentParticipantDto>>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        return saved.IsFailure
            ? Result<IReadOnlyList<DocumentParticipantDto>>.Failure(saved.Error)
            : Result<IReadOnlyList<DocumentParticipantDto>>.Success(Participants(document));
    }

    public async Task<Result<IReadOnlyList<DocumentParticipantDto>>> RemoveParticipantAsync(
        long documentId,
        string kindCode,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result<IReadOnlyList<DocumentParticipantDto>>.Failure(access.Error);

        var document = access.Value.Document;

        if (!Enum.TryParse<DocumentParticipantKind>(kindCode, ignoreCase: true, out var kind) || !Enum.IsDefined(kind))
            return Result<IReadOnlyList<DocumentParticipantDto>>.Failure(Error.Business(
                ErrorCodes.Validation,
                $"Роль участника: допустимые значения — {string.Join(", ", Enum.GetNames<DocumentParticipantKind>())}."));

        try
        {
            document.RemoveParticipant(kind, timeProvider.GetUtcNow().UtcDateTime, currentUser.Name);
        }
        catch (DomainException exception)
        {
            return Result<IReadOnlyList<DocumentParticipantDto>>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        return saved.IsFailure
            ? Result<IReadOnlyList<DocumentParticipantDto>>.Failure(saved.Error)
            : Result<IReadOnlyList<DocumentParticipantDto>>.Success(Participants(document));
    }

    /// <summary>Участники документа в порядке вывода.</summary>
    private static IReadOnlyList<DocumentParticipantDto> Participants(Document document) =>
        document.Participants
            .OrderBy(participant => participant.Order)
            .Select(participant => new DocumentParticipantDto(
                participant.Kind,
                participant.Kind.ToString(),
                participant.PartyType,
                participant.PartyType.ToString(),
                participant.FullName,
                participant.Position,
                participant.Snils,
                participant.NrsNopriz,
                participant.Order))
            .ToArray();

    private static string? ClearOrKeep(string? incoming, string? current) =>
        incoming is null ? current : (string.IsNullOrWhiteSpace(incoming) ? null : incoming.Trim());

    private static WorkType ParseWorkType(string value) =>
        Enum.TryParse<WorkType>(value, ignoreCase: true, out var workType) && Enum.IsDefined(workType)
            ? workType
            : throw ProjectKinds.InvalidWorkType();

    private static ObjectKind ParseObjectKind(string value) =>
        Enum.TryParse<ObjectKind>(value, ignoreCase: true, out var objectKind) && Enum.IsDefined(objectKind)
            ? objectKind
            : throw ProjectKinds.InvalidObjectKind();
}
