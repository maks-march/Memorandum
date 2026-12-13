using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Documents.Models;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents;

/// <summary>
/// Предпросмотр пояснительной записки: шапка, участники и разделы по каталогу полей.
/// </summary>
/// <remarks>
/// Данные берутся из того же содержимого, по которому проверяется документ: предпросмотр
/// показывает подписи каталога, а не хранимый JSON. Пустые поля выводятся как пустые —
/// по ним видно, что документ ещё не готов.
/// </remarks>
public sealed class DocumentPreviewService(
    IDocumentRepository documents,
    IOrganizationRepository organizations,
    ICurrentUser currentUser) : IDocumentPreviewService
{
    public async Task<Result<DocumentPreviewDto>> GetAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, cancellationToken);

        return access.IsSuccess
            ? Result<DocumentPreviewDto>.Success(ToDto(access.Value))
            : Result<DocumentPreviewDto>.Failure(access.Error);
    }

    public async Task<Result<string>> GetHtmlAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, cancellationToken);

        if (access.IsFailure)
            return Result<string>.Failure(access.Error);

        var document = access.Value;
        var preview = ToDto(document);

        return Result<string>.Success(
            Xml.DocumentPreviewRenderer.Render(preview, document, document.SchemaVersion));
    }

    /// <summary>Документ организации пользователя: предпросмотр читают все роли.</summary>
    private async Task<Result<Document>> ResolveAsync(long documentId, CancellationToken cancellationToken)
    {
        if (currentUser.Id is not { } userId)
            return Result<Document>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        var membership = await organizations.GetActiveMembershipAsync(userId, cancellationToken);

        if (membership is null)
            return Result<Document>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Пользователь не состоит в организации."));

        Guard.PositiveId(documentId, "Документ");
        var document = await documents.GetDetailsAsync(documentId, cancellationToken);

        // Удалённый документ доступен в предпросмотре: он часть истории проекта,
        // но в списках его нет.
        if (document is null || document.OrganizationId != membership.OrganizationId)
            return Result<Document>.Failure(Error.NotFound("Документ", documentId));

        return Result<Document>.Success(document);
    }

    /// <summary>Данные предпросмотра из документа и каталога полей его схемы.</summary>
    private static DocumentPreviewDto ToDto(Document document)
    {
        var schema = document.SchemaVersion;
        var sections = DocumentFields.Sections(document.DataJson);

        return new DocumentPreviewDto(
            Header(document, schema),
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
            Enum.GetValues<DocumentSectionCode>()
                .Select(section => Section(section, sections, schema))
                .ToArray());
    }

    private static DocumentPreviewSectionDto Section(
        DocumentSectionCode section,
        Dictionary<string, System.Text.Json.JsonElement> sections,
        SchemaVersion? schema)
    {
        var code = DocumentSections.ToCode(section);
        sections.TryGetValue(code, out var data);

        var fields = SchemaFields.Of(schema, section)
            .Select(field => new DocumentPreviewFieldDto(
                field.FieldId,
                field.Label,
                DocumentFields.Text(data, code, field.FieldId),
                field.Group,
                field.XmlPath))
            .ToArray();

        // Каталога нет: показываем раздел как есть, без подписей.
        return new DocumentPreviewSectionDto(
            code,
            SectionTitle(section),
            fields.Length > 0
                ? fields.Any(field => field.Value.Length > 0)
                : data.ValueKind != System.Text.Json.JsonValueKind.Undefined,
            fields);
    }

    private static DocumentPreviewHeaderDto Header(Document document, SchemaVersion? schema) =>
        new(
            document.Title,
            schema?.Code ?? string.Empty,
            schema?.Title ?? string.Empty,
            DocumentStatusCodes.ToCode(document.Status),
            document.Project?.Name ?? string.Empty,
            document.Organization?.Name ?? string.Empty,
            document.Object.ObjectName,
            document.Object.AddressText,
            document.Object.OktmoCode,
            document.Object.WorkType.ToString(),
            document.Object.ObjectKind.ToString());

    /// <summary>Название раздела для печати: в каталоге их нет, они заданы доменом.</summary>
    private static string SectionTitle(DocumentSectionCode section) => section switch
    {
        DocumentSectionCode.Object => "Сведения об объекте",
        DocumentSectionCode.Participants => "Участники",
        DocumentSectionCode.Specialists => "Ответственные специалисты",
        DocumentSectionCode.Basis => "Основания для разработки",
        DocumentSectionCode.Tep => "Технико-экономические показатели",
        DocumentSectionCode.Composition => "Состав проектной документации",
        DocumentSectionCode.Normatives => "Нормативные документы",
        DocumentSectionCode.Surveys => "Инженерные изыскания",
        DocumentSectionCode.Climate => "Климатическая характеристика",
        DocumentSectionCode.Extra => "Прочие сведения",
        _ => section.ToString(),
    };
}
