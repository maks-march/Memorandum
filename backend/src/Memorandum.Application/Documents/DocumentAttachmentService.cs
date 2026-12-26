using System.Security.Cryptography;
using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Documents.Models;
using Memorandum.Domain.Admin;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents;

/// <summary>Вложения документа: файл в хранилище, описание в БД.</summary>
/// <remarks>
/// Доступ тот же, что у остальных операций с документом: чтение — любая роль организации,
/// загрузка и удаление — администратор и редактор. Чужой документ неотличим от
/// несуществующего (404). Вложение не влияет на XML: обязательность файла проверяет
/// правило контура <c>rules</c>, а не схема.
/// </remarks>
public sealed class DocumentAttachmentService(
    IDocumentRepository documents,
    IOrganizationRepository organizations,
    IFileStorage storage,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IDocumentAttachmentService
{
    public async Task<Result<DocumentAttachmentDto>> UploadAsync(
        long documentId,
        AttachmentUpload upload,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: true, cancellationToken);

        if (access.IsFailure)
            return Result<DocumentAttachmentDto>.Failure(access.Error);

        var document = access.Value;
        var now = timeProvider.GetUtcNow().UtcDateTime;

        if (upload.Content.Length == 0 || upload.Content.LongLength > DocumentAttachment.MaxSizeBytes)
            return Result<DocumentAttachmentDto>.Failure(
                Error.Business(
                    ErrorCodes.FileTooLarge,
                    $"Файл пуст или больше {DocumentAttachment.MaxSizeBytes / (1024 * 1024)} МБ."));

        if (!DocumentAttachment.IsAllowedType(upload.FileName, upload.ContentType))
            return Result<DocumentAttachmentDto>.Failure(
                Error.Business(
                    ErrorCodes.FileTypeNotAllowed,
                    $"Тип файла не поддерживается: допустимые расширения — {DocumentAttachment.AllowedExtensions}."));

        var codes = SchemaSections.Codes(document.SchemaVersion);
        var section = codes.FirstOrDefault(code =>
            string.Equals(code, upload.Section?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (section is null)
            return Result<DocumentAttachmentDto>.Failure(Error.Business(
                ErrorCodes.SectionNotFound,
                $"Неизвестный раздел «{upload.Section}»: допустимые — {string.Join(", ", codes)}."));

        // Поле адресуется полным идентификатором каталога: по нему правило находит вложение.
        var fieldId = string.IsNullOrWhiteSpace(upload.FieldId)
            ? null
            : upload.FieldId.Trim().Contains('.')
                ? upload.FieldId.Trim()
                : $"{section}.{upload.FieldId.Trim()}";

        // [fix(audit-2026-12-26)] Сначала проверяем архивность документа, затем дедупликацию по SHA-256.
        if (document.IsArchived)
            return Result<DocumentAttachmentDto>.Failure(Error.Business(
                ErrorCodes.DocumentArchived,
                "Нельзя изменить архивный документ."));

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(upload.Content));

        // Тот же файл уже приложен: второй записи и второго файла в хранилище не нужно.
        if (document.Attachments.FirstOrDefault(item => item.Sha256 == sha256) is { } existing)
            return Result<DocumentAttachmentDto>.Success(ToDto(existing) with { Existed = true });

        DocumentAttachment attachment;

        try
        {
            attachment = document.AddAttachment(
                upload.FileName,
                upload.ContentType,
                upload.Content.LongLength,
                sha256,
                section,
                now,
                fieldId,
                upload.RowIndex,
                currentUser.Id,
                currentUser.Name);
        }
        catch (DomainException exception)
        {
            return Result<DocumentAttachmentDto>.Failure(Error.FromDomainException(exception));
        }

        // Файл пишется до сохранения записи: вложение без файла хуже лишнего файла,
        // который останется в хранилище до повторной загрузки того же содержимого.
        await storage.WriteAsync(document.AttachmentKey(attachment.Sha256), upload.Content, cancellationToken);

        // Файл не входит в выгрузку: проверка остаётся в силе, скачивание XML не закрывается.
        document.ConfirmCheckForAttachments(now, currentUser.Name);

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        if (saved.IsFailure)
            return Result<DocumentAttachmentDto>.Failure(saved.Error);

        // [fix(audit-2026-12-26-v2)] Записываем аудит ПОСЛЕ сохранения, чтобы в entity_id попал реальный attachment.Id вместо 0.
        audit.Record(
            "attachment",
            attachment.Id,
            AuditAction.AttachmentUploaded,
            document.OrganizationId,
            new { attachment.FileName, attachment.SizeBytes, attachment.Sha256, section = attachment.Section.ToString() });
        await unitOfWork.TrySaveAsync(cancellationToken);

        return Result<DocumentAttachmentDto>.Success(ToDto(attachment));
    }

    public async Task<Result<IReadOnlyList<DocumentAttachmentDto>>> GetListAsync(
        long documentId,
        DocumentAttachmentQuery query,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);

        if (access.IsFailure)
            return Result<IReadOnlyList<DocumentAttachmentDto>>.Failure(access.Error);

        var section = query.Section;

        var codes = SchemaSections.Codes(access.Value.SchemaVersion);
        var code = string.IsNullOrWhiteSpace(section)
            ? null
            : codes.FirstOrDefault(item => string.Equals(item, section.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(section) && code is null)
            return Result<IReadOnlyList<DocumentAttachmentDto>>.Failure(Error.Business(
                ErrorCodes.SectionNotFound,
                $"Неизвестный раздел «{section}»: допустимые — {string.Join(", ", codes)}."));

        // Фильтры необязательны: без них отдаются все вложения документа.
        var items = access.Value.Attachments
            .Where(item => code is null || string.Equals(NormalizeSectionCode(item.Section), code, StringComparison.OrdinalIgnoreCase))
            .Where(item => string.IsNullOrWhiteSpace(query.FieldId)
                           || string.Equals(item.FieldId, query.FieldId.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.UploadedAt)
            .ThenBy(item => item.Id)
            .Select(ToDto)
            .ToArray();

        return Result<IReadOnlyList<DocumentAttachmentDto>>.Success(items);
    }

    public async Task<Result<DocumentAttachmentFileDto>> GetFileAsync(
        long documentId,
        long attachmentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);

        if (access.IsFailure)
            return Result<DocumentAttachmentFileDto>.Failure(access.Error);

        var attachment = access.Value.Attachments.FirstOrDefault(item => item.Id == attachmentId);

        if (attachment is null)
            return Result<DocumentAttachmentFileDto>.Failure(Error.NotFound("Вложение", attachmentId));

        var content = await storage.ReadAsync(access.Value.AttachmentKey(attachment.Sha256), cancellationToken);

        return content is null
            ? Result<DocumentAttachmentFileDto>.Failure(
                Error.Business(ErrorCodes.StorageUnavailable, "Файл вложения недоступен в хранилище."))
            : Result<DocumentAttachmentFileDto>.Success(new DocumentAttachmentFileDto(ToDto(attachment), content));
    }

    public async Task<Result<bool>> DeleteAsync(
        long documentId,
        long attachmentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: true, cancellationToken);

        if (access.IsFailure)
            return Result<bool>.Failure(access.Error);

        var document = access.Value;
        DocumentAttachment attachment;

        try
        {
            attachment = document.RemoveAttachment(
                attachmentId,
                timeProvider.GetUtcNow().UtcDateTime,
                currentUser.Name);
        }
        catch (DomainException exception)
        {
            return Result<bool>.Failure(Error.FromDomainException(exception));
        }

        document.ConfirmCheckForAttachments(timeProvider.GetUtcNow().UtcDateTime, currentUser.Name);

        audit.Record(
            "attachment",
            attachment.Id,
            AuditAction.AttachmentDeleted,
            document.OrganizationId,
            new { attachment.FileName, attachment.Sha256 });

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        if (saved.IsFailure)
            return Result<bool>.Failure(saved.Error);

        // Файл удаляется после записи: пропавший файл при живой ссылке — ошибка скачивания.
        await storage.DeleteAsync(document.AttachmentKey(attachment.Sha256), cancellationToken);

        return Result<bool>.Success(true);
    }

    private static DocumentAttachmentDto ToDto(DocumentAttachment attachment) =>
        new(
            attachment.Id,
            attachment.FileName,
            attachment.SizeBytes,
            attachment.ContentType,
            attachment.Sha256,
            NormalizeSectionCode(attachment.Section),
            attachment.FieldId,
            attachment.RowIndex,
            attachment.UploadedBy,
            attachment.UploadedAt);

    private static string NormalizeSectionCode(string stored) =>
        DocumentSections.ParseCode(stored) is { } standard
            ? DocumentSections.ToCode(standard)
            : stored.ToLowerInvariant();

    /// <summary>Документ организации пользователя: чтение или изменение вложений.</summary>
    private async Task<Result<Document>> ResolveAsync(
        long documentId,
        bool requireWrite,
        CancellationToken cancellationToken)
    {
        if (currentUser.Id is not { } userId)
            return Result<Document>.Failure(Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        var membership = await organizations.GetActiveMembershipAsync(userId, cancellationToken);

        if (membership is null)
            return Result<Document>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Пользователь не состоит в организации."));

        if (requireWrite && !membership.CanWrite)
            return Result<Document>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Роль не позволяет изменять документы."));

        // [fix(audit-2026-12-26)] Безопасная проверка id <= 0 (404 вместо 500) и запрет правки вложений в архивном проекте.
        if (documentId <= 0)
            return Result<Document>.Failure(Error.NotFound("Документ", documentId));

        var document = await documents.GetDetailsAsync(documentId, cancellationToken);

        if (document is null || document.OrganizationId != membership.OrganizationId || document.IsDeleted)
            return Result<Document>.Failure(Error.NotFound("Документ", documentId));

        if (requireWrite && document.Project?.IsArchived == true)
            return Result<Document>.Failure(Error.Business(
                ErrorCodes.ProjectArchived,
                "Нельзя изменять вложения в архивном проекте."));

        return Result<Document>.Success(document);
    }
}
