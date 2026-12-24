using System.Globalization;
using System.Text.Json;
using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Documents.Models;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Projects;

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
    TimeProvider timeProvider) : IDocumentEditorService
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

        return Result<DocumentCompletionDto>.Success(Completion(document, schema));
    }

    public async Task<Result<IReadOnlyList<DocumentVersionDto>>> GetVersionsAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);
        if (access.IsFailure)
            return Result<IReadOnlyList<DocumentVersionDto>>.Failure(access.Error);

        return Result<IReadOnlyList<DocumentVersionDto>>.Success(
            access.Value.Document.Versions
                .OrderByDescending(version => version.Number)
                .Select(version => new DocumentVersionDto(
                    version.Number,
                    version.CreatedAt,
                    version.UpdatedBy,
                    version.Comment,
                    version.IsAuto,
                    DocumentStatusCodes.ToCode(version.Status)))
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

        var version = access.Value.Document.Versions.FirstOrDefault(item => item.Number == number);

        if (version is null)
            return Result<DocumentVersionDetailsDto>.Failure(Error.NotFound("Версия документа", number));

        return Result<DocumentVersionDetailsDto>.Success(new DocumentVersionDetailsDto(
            version.Number,
            version.CreatedAt,
            version.UpdatedBy,
            version.Comment,
            version.IsAuto,
            DocumentStatusCodes.ToCode(version.Status),
            version.DataJson));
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

        return Result<DocumentVersionDto>.Success(new DocumentVersionDto(
            version.Number,
            version.CreatedAt,
            version.UpdatedBy,
            version.Comment,
            version.IsAuto,
            DocumentStatusCodes.ToCode(version.Status)));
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

        try
        {
            document.RestoreVersion(number, timeProvider.GetUtcNow().UtcDateTime, currentUser.Name);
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

        return new DocumentDetailsDto(
            listItem,
            DocumentObjectDto.From(document.Object),
            Sections(document),
            Completion(document, schema),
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
            document.CanDownloadXml);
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
    private static DocumentCompletionDto Completion(Document document, Domain.Schemas.SchemaVersion? schema)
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

            // [fix(form-validation)] Учитываем только поля активной ветки ObjectDescription,
            // чтобы прогресс заполнения не занижался из-за невыбранных типов объекта.
            var activeFields = fields
                .Where(field => !ObjectDescriptionScope.IsInactiveBranch(field, document.Object.ObjectKind, data))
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
                result[property.Name] = property.Value.Clone();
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

        Guard.PositiveId(documentId, "Документ");
        var document = await documents.GetDetailsAsync(documentId, cancellationToken);

        if (document is null
            || document.OrganizationId != membership.OrganizationId
            || (document.IsDeleted && !includeDeleted))
            return Result<(Document, ActiveMembership)>.Failure(Error.NotFound("Документ", documentId));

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
            // Незаданное поле остаётся прежним: правят обычно одно-два значения.
            document.Object.Change(
                request.ObjectName ?? document.Object.ObjectName,
                request.WorkType is { } workType ? ParseWorkType(workType) : document.Object.WorkType,
                request.ObjectKind is { } objectKind ? ParseObjectKind(objectKind) : document.Object.ObjectKind,
                request.AddressText ?? document.Object.AddressText,
                request.RegionCode ?? document.Object.RegionCode,
                request.OktmoCode ?? document.Object.OktmoCode,
                request.OktmoName ?? document.Object.OktmoName);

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

        if (!Enum.TryParse<DocumentParticipantKind>(request.Kind, ignoreCase: true, out var kind))
            return Result<IReadOnlyList<DocumentParticipantDto>>.Failure(Error.Business(
                ErrorCodes.Validation,
                $"Роль участника: допустимые значения — {string.Join(", ", Enum.GetNames<DocumentParticipantKind>())}."));

        if (!Enum.TryParse<PartyType>(request.PartyType, ignoreCase: true, out var partyType))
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

        if (!Enum.TryParse<DocumentParticipantKind>(kindCode, ignoreCase: true, out var kind))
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
                participant.Change(
                    request.FullName ?? participant.FullName,
                    request.Position ?? participant.Position,
                    request.Snils ?? participant.Snils,
                    request.NrsNopriz ?? participant.NrsNopriz,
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

        if (!Enum.TryParse<DocumentParticipantKind>(kindCode, ignoreCase: true, out var kind))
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

    private static WorkType ParseWorkType(string value) =>
        Enum.TryParse<WorkType>(value, ignoreCase: true, out var workType)
            ? workType
            : throw ProjectKinds.InvalidWorkType();

    private static ObjectKind ParseObjectKind(string value) =>
        Enum.TryParse<ObjectKind>(value, ignoreCase: true, out var objectKind)
            ? objectKind
            : throw ProjectKinds.InvalidObjectKind();
}
