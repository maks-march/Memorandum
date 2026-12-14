using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Documents.Xml;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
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
    TimeProvider timeProvider) : IDocumentImportService
{
    /// <summary>Предел размера файла импорта: пояснительная записка меньше на порядки.</summary>
    public const int MaxFileBytes = 10 * 1024 * 1024;

    public async Task<Result<DocumentImportDto>> ImportAsync(
        long projectId,
        ImportFile file,
        string? title,
        string? kind = null,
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

        Guard.PositiveId(projectId, "Проект");
        var project = await projects.GetByIdAsync(projectId, cancellationToken);

        if (project is null || project.OrganizationId != membership.OrganizationId || project.IsArchived)
            return Result<DocumentImportDto>.Failure(Error.NotFound("Проект", projectId));

        var organization = await organizations.GetByIdAsync(project.OrganizationId, cancellationToken);

        if (organization is null)
            return Result<DocumentImportDto>.Failure(Error.NotFound("Организация", project.OrganizationId));

        if (file.Content.Length == 0 || file.Content.Length > MaxFileBytes)
            return Result<DocumentImportDto>.Failure(
                Error.Business(
                    ErrorCodes.FileTooLarge,
                    $"Файл импорта больше {MaxFileBytes / (1024 * 1024)} МБ или пуст."));

        // Разбор без сети и без сущностей: чужой XML не должен читать файлы сервера.
        var readings = (await schemas.GetActiveAsync(cancellationToken: cancellationToken))
            .Select(version => new SchemaReading(
                version.Code,
                version.TargetNamespace,
                version.Fields.ToArray(),
                DocumentKinds.ToCode(version.Kind)))
            .ToArray();

        var read = DocumentXmlReader.Read(file.Content, readings, kind);

        if (!read.IsValid)
            return Result<DocumentImportDto>.Failure(Error.Business(
                read.UnknownVersion ? ErrorCodes.ImportUnknownVersion : ErrorCodes.InvalidXml,
                read.Error!));

        // Вид уже выяснен разбором: код версии без него неоднозначен.
        var kindOfSchema = readings
            .First(reading => string.Equals(reading.Code, read.DetectedSchemaCode, StringComparison.Ordinal)).Kind;

        var schema = await schemas.GetByCodeAsync(
            DocumentKinds.ParseOrThrow(kindOfSchema),
            read.DetectedSchemaCode!,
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
}
