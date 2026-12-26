using System.Text.Json;
using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Documents.Xml;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Projects;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents;

/// <summary>Импорт XML в новый документ проекта.</summary>
/// <remarks>
/// Доступ тот же, что у создания документа: администратор и редактор организации,
/// проект обязан быть своим. Неразобранный файл не создаёт документ: исходник
/// сохраняется в истории импорта проекта, чтобы разбор можно было повторить.
/// </remarks>
public sealed class DocumentImportService(
    IDocumentRepository documents,
    IProjectRepository projects,
    IOrganizationRepository organizations,
    ISchemaVersionRepository schemas,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IUserRepository? users = null) : IDocumentImportService
{
    /// <summary>Предел размера файла импорта: пояснительная записка меньше на порядки.</summary>
    public const int MaxFileBytes = 10 * 1024 * 1024;

    public async Task<Result<DocumentImportDto>> ImportAsync(
        long projectId,
        ImportFile file,
        string? title,
        string? kind = null,
        string? schemaCode = null,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.Id is not { } userId)
            return Result<DocumentImportDto>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        var membership = await organizations.GetActiveMembershipAsync(userId, cancellationToken);

        if (membership is null)
            return Result<DocumentImportDto>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Пользователь не состоит в организации."));

        if (!membership.CanWrite)
            return Result<DocumentImportDto>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Роль не позволяет изменять документы."));

        // [fix(audit-2026-12-26)] Возвращаем 404 при projectId <= 0 и явный 409 PROJECT_ARCHIVED для архивного проекта.
        if (projectId <= 0)
            return Result<DocumentImportDto>.Failure(Error.NotFound("Проект", projectId));

        var project = await projects.GetByIdAsync(projectId, cancellationToken);

        if (project is null || project.OrganizationId != membership.OrganizationId)
            return Result<DocumentImportDto>.Failure(Error.NotFound("Проект", projectId));

        if (project.IsArchived)
            return Result<DocumentImportDto>.Failure(Error.Business(
                ErrorCodes.ProjectArchived,
                "Нельзя импортировать документ в архивный проект."));

        var organization = await organizations.GetByIdAsync(project.OrganizationId, cancellationToken);

        if (organization is null)
            return Result<DocumentImportDto>.Failure(Error.NotFound("Организация", project.OrganizationId));

        if (file.Content.Length == 0 || file.Content.Length > MaxFileBytes)
            return Result<DocumentImportDto>.Failure(
                Error.Business(
                    ErrorCodes.FileTooLarge,
                    $"Файл импорта больше {MaxFileBytes / (1024 * 1024)} МБ или пуст."));

        // Разбор без сети и без сущностей: чужой XML не должен читать файлы сервера.
        var activeSchemas = await schemas.GetActiveAsync(cancellationToken: cancellationToken);
        // [fix(audit-2026-12-26-v2)] Скрываем приватные (IsPublic = false) схемы от обычных пользователей при импорте и автоопределении.
        var isServiceAdmin = users is not null
                             && (await users.GetByIdAsync(userId, cancellationToken)) is { IsActive: true, IsServiceAdmin: true };
        if (!isServiceAdmin)
            activeSchemas = activeSchemas.Where(version => version.IsPublic).ToArray();
        SchemaVersion? explicitSchema = null;

        // [fix(import-schema-title)] При явном выборе версии схемы на форме импорта ограничиваем разбор этой версией.
        if (!string.IsNullOrWhiteSpace(schemaCode))
        {
            var requestedCode = schemaCode.Trim();
            var matched = activeSchemas
                .Where(version => string.Equals(version.Code, requestedCode, StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrWhiteSpace(kind)
                        || string.Equals(version.Kind, kind, StringComparison.OrdinalIgnoreCase)))
                .ToArray();

            if (matched.Length == 0)
                return Result<DocumentImportDto>.Failure(Error.Business(
                    ErrorCodes.ImportUnknownVersion,
                    $"Выбранная версия схемы «{requestedCode}» не найдена или отключена."));

            if (matched.Length > 1)
                return Result<DocumentImportDto>.Failure(Error.Business(
                    ErrorCodes.ImportUnknownVersion,
                    $"Версия схемы «{requestedCode}» относится к нескольким видам документов: укажите вид документа."));

            explicitSchema = matched[0];
        }

        var readings = (explicitSchema is not null ? [explicitSchema] : activeSchemas)
            .Select(version => new SchemaReading(
                version.Code,
                version.TargetNamespace,
                version.Fields.ToArray(),
                version.Kind))
            .ToArray();

        var read = DocumentXmlReader.Read(file.Content, readings, explicitSchema?.Kind ?? kind);

        if (!read.IsValid)
        {
            var errorMessage = explicitSchema is not null && read.UnknownVersion
                ? $"Загруженный XML не соответствует выбранной версии схемы «{explicitSchema.Code}»."
                : read.Error!;
            return Result<DocumentImportDto>.Failure(Error.Business(
                read.UnknownVersion ? ErrorCodes.ImportUnknownVersion : ErrorCodes.InvalidXml,
                errorMessage));
        }

        // Вид уже выяснен разбором: код версии без него неоднозначен.
        // [fix(audit-2026-12-26)] Используем read.DetectedKind вместо readings.First(...), чтобы не терять вид при совпадении кода.
        var kindOfSchema = explicitSchema?.Kind
            ?? read.DetectedKind
            ?? readings.First(reading => string.Equals(reading.Code, read.DetectedSchemaCode, StringComparison.Ordinal)).Kind;
        var resolvedCode = explicitSchema?.Code ?? read.DetectedSchemaCode!;

        var schema = await schemas.GetByCodeAsync(
            kindOfSchema,
            resolvedCode,
            cancellationToken);

        if (schema is null)
            return Result<DocumentImportDto>.Failure(Error.Business(
                ErrorCodes.ImportUnknownVersion,
                $"Версия схемы {read.DetectedSchemaCode} не найдена."));

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var documentTitle = string.IsNullOrWhiteSpace(title)
            ? Path.GetFileNameWithoutExtension(file.FileName ?? "Документ")
            : title.Trim();

        Document document;

        try
        {
            if (await documents.HasTitleAsync(projectId, documentTitle, cancellationToken))
                return Result<DocumentImportDto>.Failure(
                    Error.Business(
                        ErrorCodes.DocumentTitleDuplicate,
                        $"Документ с заголовком «{documentTitle}» в проекте уже есть: укажите другой."));

            document = Document.Create(project, organization, schema, documentTitle, now, currentUser.Name);
            document.ReplaceData(read.DataJson, now, currentUser.Name);
            // [fix(form-validation)] Синхронизируем тип и общие сведения объекта (NonIndustrial/Industrial/Linear)
            // из импортированного XML, чтобы редактор и валидация сразу открывали нужную ветку ObjectDescription.
            SyncObjectFromImportedData(document, read.DataJson);

            var warnings = read.Warnings.Select(warning => (warning.Path, warning.Reason)).ToArray();

            document.RecordImport(
                read.Warnings.Count == 0 ? ImportStatus.Success : ImportStatus.Partial,
                file.FileName,
                schema.Code,
                read.ImportedFields,
                now,
                warnings.Select(warning => $"{warning.Path}: {warning.Reason}").ToArray(),
                file.Content,
                currentUser.Name);

            await documents.AddAsync(document, cancellationToken);

            var saved = await unitOfWork.TrySaveAsync(cancellationToken);

            if (saved.IsFailure)
                return Result<DocumentImportDto>.Failure(saved.Error);

            return Result<DocumentImportDto>.Success(
                new DocumentImportDto(
                    document.Id,
                    document.Imports.Last().Id,
                    schema.Code,
                    read.ImportedFields,
                    read.Warnings.Select(warning => new ImportWarningDto(warning.Path, warning.Reason)).ToArray(),
                    Partial: read.Warnings.Count > 0));
        }
        catch (DomainException exception)
        {
            return Result<DocumentImportDto>.Failure(Error.FromDomainException(exception));
        }
    }

    private static void SyncObjectFromImportedData(Document document, string dataJson)
    {
        // [fix(audit-2026-12-26)] Ищем ObjectDescription в любом разделе (не только "construction")
        // и безопасно валидируем/ограничиваем значения, чтобы черновой XML не ронял импорт с HTTP 400.
        var sections = DocumentFields.Sections(dataJson);
        JsonElement objDesc = default;
        var found = false;

        foreach (var (secKey, secVal) in sections)
        {
            if (secVal.ValueKind != JsonValueKind.Object)
                continue;

            var container = secVal;
            if (DocumentFields.TryGetPropertyIgnoreCase(container, secKey, out var wrapped)
                && wrapped.ValueKind == JsonValueKind.Object)
                container = wrapped;
            else
            {
                foreach (var prop in container.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Object
                        && DocumentFields.TryGet(prop.Value, "ObjectDescription", out _))
                    {
                        container = prop.Value;
                        break;
                    }
                }
            }

            if (DocumentFields.TryGet(container, "ObjectDescription", out objDesc)
                && objDesc.ValueKind == JsonValueKind.Object)
            {
                found = true;
                break;
            }
        }

        if (!found)
            return;

        // [fix(form-validation)] Определяем тип объекта по дочернему узлу ObjectDescription через ObjectDescriptionScope.ParseBranchKind без хардкода списка веток.
        ObjectKind? detectedKind = null;
        JsonElement branchNode = default;

        foreach (var prop in objDesc.EnumerateObject())
        {
            if (ObjectDescriptionScope.ParseBranchKind(prop.Name) is { } parsedKind
                && DocumentFields.HasAnyScalarValue(prop.Value))
            {
                detectedKind = parsedKind;
                branchNode = prop.Value;
                break;
            }
        }

        if (detectedKind is not { } kind)
            return;

        var objName = DocumentFields.TryGetPropertyIgnoreCase(branchNode, "Name", out var nameNode) && nameNode.ValueKind == JsonValueKind.String
            ? nameNode.GetString()?.Trim()
            : null;
        if (objName is { Length: > 500 })
            objName = objName[..500];

        var workType = document.Object.WorkType;
        if (DocumentFields.TryGetPropertyIgnoreCase(branchNode, "ConstructionType", out var ctNode))
        {
            var code = ctNode.ValueKind == JsonValueKind.String ? ctNode.GetString()?.Trim() : ctNode.GetRawText();
            workType = code switch
            {
                "1" => WorkType.Construction,
                "2" => WorkType.Reconstruction,
                "3" => WorkType.MajorRepair,
                "4" => WorkType.Demolition,
                _ => workType,
            };
        }

        string? regionCode = document.Object.RegionCode;
        string? addressText = document.Object.AddressText;
        if (DocumentFields.TryGetPropertyIgnoreCase(branchNode, "Address", out var addrNode)
            && addrNode.ValueKind == JsonValueKind.Object)
        {
            if (DocumentFields.TryGetPropertyIgnoreCase(addrNode, "Region", out var regNode) && regNode.ValueKind == JsonValueKind.String)
            {
                var candidateReg = regNode.GetString()?.Trim();
                if (candidateReg is { Length: 2 } && candidateReg.All(char.IsDigit))
                    regionCode = candidateReg;
            }

            var parts = new[] { "City", "Settlement", "Street", "Building" }
                .Select(k => DocumentFields.TryGetPropertyIgnoreCase(addrNode, k, out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()?.Trim() : null)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .ToArray();

            if (parts.Length > 0)
            {
                var joined = string.Join(", ", parts);
                addressText = joined.Length > 500 ? joined[..500] : joined;
            }
        }

        try
        {
            document.Object.Change(
                string.IsNullOrWhiteSpace(objName) ? document.Object.ObjectName : objName,
                workType,
                kind,
                addressText,
                regionCode,
                document.Object.OktmoCode,
                document.Object.OktmoName);
        }
        catch (DomainException)
        {
            // Черновые значения объекта не должны срывать импорт XML.
        }
    }
}
