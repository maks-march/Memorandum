using System.Security.Cryptography;
using System.Text;
using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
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
/// </remarks>
public sealed class DocumentXmlService(
    IDocumentRepository documents,
    IOrganizationRepository organizations,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IDocumentXmlService
{
    public async Task<Result<DocumentXmlDto>> SaveAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, requireWrite: true, cancellationToken);

        if (access.IsFailure)
            return Result<DocumentXmlDto>.Failure(access.Error);

        var document = access.Value;
        var check = document.LastCheck;

        // Артефакт выгружается только у проверенного документа: правка содержимого
        // возвращает черновик, и прежний файл уже не описывает документ.
        if (document.Status != DocumentStatus.Verified
            || check is null
            || !check.Ok
            || check.XmlText is not { Length: > 0 } xml)
            return Result<DocumentXmlDto>.Failure(
                Error.Business(
                    ErrorCodes.DocumentNotVerified,
                    "XML собирается по успешной проверке документа: сначала проверьте документ."));

        // Повторное сохранение того же файла не создаёт второй артефакт: хеш совпадает.
        var sha256 = Hash(xml);
        var existing = document.XmlArtifacts.FirstOrDefault(artifact => artifact.Sha256 == sha256);

        if (existing is not null)
            return Result<DocumentXmlDto>.Success(ToDto(existing, xml));

        try
        {
            var artifact = document.RecordXml(
                check,
                sha256,
                Encoding.UTF8.GetByteCount(xml),
                timeProvider.GetUtcNow().UtcDateTime,
                currentUser.Name,
                xml);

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

        Guard.PositiveId(documentId, "Документ");
        var document = await documents.GetDetailsAsync(documentId, cancellationToken);

        if (document is null || document.OrganizationId != membership.OrganizationId || document.IsDeleted)
            return Result<Document>.Failure(Error.NotFound("Документ", documentId));

        return Result<Document>.Success(document);
    }

    private static DocumentXmlDto ToDto(XmlArtifact artifact, string content) =>
        new(
            artifact.Id,
            artifact.CheckId,
            artifact.SuggestedFileName,
            artifact.Sha256,
            artifact.SizeBytes,
            artifact.GeneratedAt,
            content);

    private static string Hash(string xml) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(xml)));
}
