using System.Security.Cryptography;
using System.Text;
using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Documents.Xml;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;

namespace Memorandum.Application.Documents;

/// <summary>
/// Артефакт XML: сборка по проверке, сохранение и отдача файла.
/// </summary>
/// <remarks>
/// XML берётся из проверки, а не собирается заново: документ после проверки мог
/// измениться, и выгружать по нему прежний файл нельзя. Артефакт создаётся только
/// по успешной проверке — правила проверяет домен (<see cref="Document.RecordXml"/>).
/// Выгрузка сверяется с версией содержимого: правка после проверки закрывает скачивание.
/// </remarks>
public sealed class DocumentXmlService(
    IDocumentRepository documents,
    IOrganizationRepository organizations,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    SchemaSetCache schemaSets) : IDocumentXmlService
{
    public async Task<Result<DocumentXmlDto>> SaveAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: true, cancellationToken);

        if (access.IsFailure)
            return Result<DocumentXmlDto>.Failure(access.Error);

        var document = access.Value;

        if (StaleCheck(document) is { } stale)
            return Result<DocumentXmlDto>.Failure(stale);

        var check = document.LastCheck!;
        var xml = check.XmlText!;

        // Повторное сохранение того же файла не создаёт второй артефакт: хеш совпадает.
        var sha256 = Hash(xml);
        var existing = document.XmlArtifacts.FirstOrDefault(artifact => artifact.Sha256 == sha256);

        if (existing is not null)
            return Result<DocumentXmlDto>.Success(ToDto(existing, existing.Content) with { Existed = true });

        try
        {
            var artifact = document.RecordXml(
                check,
                sha256,
                Encoding.UTF8.GetByteCount(xml),
                timeProvider.GetUtcNow().UtcDateTime,
                currentUser.Name,
                xml,
                DocumentXmlBuilder.SerializerVersion);

            var saved = await unitOfWork.TrySaveAsync(cancellationToken);

            if (saved.IsFailure)
                return Result<DocumentXmlDto>.Failure(saved.Error);

            return Result<DocumentXmlDto>.Success(ToDto(artifact, xml));
        }
        catch (DomainException exception)
        {
            return Result<DocumentXmlDto>.Failure(Error.FromDomainException(exception));
        }
    }

    public async Task<Result<DocumentXmlDto>> GetAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);

        if (access.IsFailure)
            return Result<DocumentXmlDto>.Failure(access.Error);

        var artifact = access.Value.XmlArtifacts
            .OrderByDescending(item => item.GeneratedAt)
            .FirstOrDefault();

        if (artifact is null)
            return Result<DocumentXmlDto>.Failure(
                Error.Business(ErrorCodes.DocumentNotVerified, "XML по документу ещё не собран."));

        return Result<DocumentXmlDto>.Success(ToDto(artifact, artifact.Content));
    }

    public async Task<Result<DocumentXmlDto>> RenderAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);

        if (access.IsFailure)
            return Result<DocumentXmlDto>.Failure(access.Error);

        var document = access.Value;

        // Актуальная проверка хранит ровно тот XML, который прошёл схему: пересобирать
        // его незачем — иначе просмотр и скачивание показали бы разные файлы.
        if (document.LastCheck is { Ok: true, XmlText: { Length: > 0 } checkedXml }
            && document.VerifiedDataVersion == document.DataVersion)
            return Result<DocumentXmlDto>.Success(Preview(document, checkedXml));

        var validation = new DocumentXmlValidator(schemaSets).Validate(
            document.DataJson,
            document.SchemaVersion,
            document.Object.ObjectKind);

        if (validation.Xml is not { Length: > 0 } xml)
            return Result<DocumentXmlDto>.Failure(
                Error.Business(
                    ErrorCodes.XmlGenerationFailed,
                    validation.Error ?? "XML не собирается по каталогу полей версии схемы."));

        return Result<DocumentXmlDto>.Success(Preview(document, xml));
    }

    public async Task<Result<DocumentXmlDto>> DownloadAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);

        if (access.IsFailure)
            return Result<DocumentXmlDto>.Failure(access.Error);

        var document = access.Value;

        if (StaleCheck(document) is { } stale)
            return Result<DocumentXmlDto>.Failure(stale);

        var check = document.LastCheck!;

        // [fix(audit-2026-12-26)] Запрещаем отдачу устаревшего XML-артефакта от прошлой проверки/схемы:
        // ищем артефакт строго для текущей проверки или с тем же SHA-256 (при дедупликации SaveAsync).
        var expectedHash = check.XmlText is { Length: > 0 } xmlText ? Hash(xmlText) : null;
        var artifact = document.XmlArtifacts.FirstOrDefault(item => item.CheckId == check.Id)
                       ?? (expectedHash is not null
                           ? document.XmlArtifacts.FirstOrDefault(item =>
                               string.Equals(item.Sha256, expectedHash, StringComparison.OrdinalIgnoreCase))
                           : null);

        if (artifact is null)
        {
            // [fix(audit-2026-12-26-v2)] Если документ проверен без ошибок (CanDownloadXml = true), но артефакт ещё не сохранялся
            // через POST /xml (например, скачивает Наблюдатель или документ в архивном проекте), отдаём проверенный check.XmlText.
            if (check.XmlText is { Length: > 0 } verifiedXml)
                return Result<DocumentXmlDto>.Success(Preview(document, verifiedXml));

            return Result<DocumentXmlDto>.Failure(
                Error.Business(
                    ErrorCodes.DocumentNotVerified,
                    "XML ещё не сохранён: сначала сохраните выгрузку по проверке."));
        }

        return Result<DocumentXmlDto>.Success(ToDto(artifact, artifact.Content));
    }

    public async Task<Result<DocumentXmlDto>> GetByHashAsync(
        long documentId,
        string sha256,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: false, cancellationToken);

        if (access.IsFailure)
            return Result<DocumentXmlDto>.Failure(access.Error);

        var normalized = sha256?.Trim().ToLowerInvariant() ?? string.Empty;

        var artifact = access.Value.XmlArtifacts
            .FirstOrDefault(item => string.Equals(item.Sha256, normalized, StringComparison.Ordinal));

        return artifact is null
            ? Result<DocumentXmlDto>.Failure(
                Error.NotFound("Выгрузка XML", normalized))
            : Result<DocumentXmlDto>.Success(ToDto(artifact, artifact.Content));
    }

    /// <summary>
    /// Проверка не описывает текущее содержимое: скачивать нечего, документ изменился
    /// после проверки. Ошибка одна на все выгрузки — <c>DOCUMENT_NOT_VERIFIED</c>.
    /// </summary>
    private static Error? StaleCheck(Document document)
    {
        if (document.Status != DocumentStatus.Verified
            || document.LastCheck is not { Ok: true, XmlText: { Length: > 0 } }
            || document.VerifiedDataVersion != document.DataVersion)
            return Error.Business(
                ErrorCodes.DocumentNotVerified,
                "XML выгружается по успешной проверке текущего содержимого: проверьте документ заново.");

        return null;
    }

    /// <summary>Документ организации пользователя: чтение или сохранение артефакта.</summary>
    private async Task<Result<Document>> ResolveAsync(
        long documentId,
        bool requireWrite,
        CancellationToken cancellationToken)
    {
        if (currentUser.Id is not { } userId)
            return Result<Document>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        var membership = await organizations.GetActiveMembershipAsync(userId, cancellationToken);

        if (membership is null)
            return Result<Document>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Пользователь не состоит в организации."));

        if (requireWrite && !membership.CanWrite)
            return Result<Document>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Роль не позволяет изменять документы."));

        // [fix(audit-2026-12-26)] Безопасная проверка id <= 0 (404 вместо 500) и блокировка записи в архивном проекте.
        if (documentId <= 0)
            return Result<Document>.Failure(Error.NotFound("Документ", documentId));

        var document = await documents.GetDetailsAsync(documentId, cancellationToken);

        if (document is null || document.OrganizationId != membership.OrganizationId || document.IsDeleted)
            return Result<Document>.Failure(Error.NotFound("Документ", documentId));

        if (requireWrite && document.Project?.IsArchived == true)
            return Result<Document>.Failure(Error.Business(
                ErrorCodes.ProjectArchived,
                "Нельзя сохранять XML в архивном проекте."));

        return Result<Document>.Success(document);
    }

    /// <summary>XML для просмотра: хеш считается по содержимому, артефакт не создаётся.</summary>
    private static DocumentXmlDto Preview(Document document, string xml) =>
        new(
            0,
            0,
            $"ПЗ-{document.SchemaVersion?.Code ?? "document"}-{document.Id}-{Hash(xml)[..8]}.xml",
            Hash(xml),
            Encoding.UTF8.GetByteCount(xml),
            DateTime.UtcNow,
            xml,
            document.SchemaVersion?.Code ?? string.Empty,
            DocumentXmlBuilder.SerializerVersion,
            document.DataVersion);

    private static DocumentXmlDto ToDto(XmlArtifact artifact, string content) =>
        new(
            artifact.Id,
            artifact.CheckId,
            artifact.SuggestedFileName,
            artifact.Sha256,
            artifact.SizeBytes,
            artifact.GeneratedAt,
            content,
            artifact.SchemaCode,
            artifact.SerializerVersion,
            artifact.DataVersion,
            artifact.Location);

    private static string Hash(string xml) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(xml)));
}
