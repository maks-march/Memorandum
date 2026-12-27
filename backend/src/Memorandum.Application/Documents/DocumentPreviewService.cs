using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Documents.Models;
using Memorandum.Application.Documents.Xml;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Schemas;
using Memorandum.Application.Schemas;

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
    ICurrentUser currentUser,
    SchemaSetCache? schemaSets = null) : IDocumentPreviewService
{
    public async Task<Result<DocumentPreviewDto>> GetAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(documentId, cancellationToken);

        return access.IsSuccess
            ? Result<DocumentPreviewDto>.Success(ToDto(access.Value, schemaSets?.Get(access.Value.SchemaVersion)))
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
        var compiled = schemaSets?.Get(document.SchemaVersion);
        var preview = ToDto(document, compiled);

        return Result<string>.Success(
            Xml.DocumentPreviewRenderer.Render(preview, document, document.SchemaVersion, compiled));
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

        // [fix(audit-2026-12-26)] Не бросаем необработанный ValidationException (HTTP 500) при id <= 0.
        if (documentId <= 0)
            return Result<Document>.Failure(Error.NotFound("Документ", documentId));

        var document = await documents.GetDetailsAsync(documentId, cancellationToken);

        // Удалённый документ доступен в предпросмотре: он часть истории проекта,
        // но в списках его нет.
        if (document is null || document.OrganizationId != membership.OrganizationId)
            return Result<Document>.Failure(Error.NotFound("Документ", documentId));

        return Result<Document>.Success(document);
    }

    /// <summary>Данные предпросмотра из документа и каталога полей его схемы.</summary>
    private static DocumentPreviewDto ToDto(Document document, CompiledSchema? compiled)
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
            Sections(sections, schema, document.Object.ObjectKind, compiled));
    }

    /// <summary>
    /// Разделы печатной формы: из манифеста комплекта, а без них — десять разделов ПЗ.
    /// </summary>
    private static IReadOnlyList<DocumentPreviewSectionDto> Sections(
        Dictionary<string, System.Text.Json.JsonElement> data,
        SchemaVersion? schema,
        Domain.Projects.ObjectKind objectKind,
        CompiledSchema? compiled)
    {
        // Комплект второго вида документа объявляет свои разделы: код, подпись и порядок.
        if (schema is { Sections.Count: > 0 })
            return schema.Sections
                .OrderBy(section => section.Order)
                .ThenBy(section => section.Code, StringComparer.Ordinal)
                .Select(section => Section(section.Code, section.Title, data, schema, objectKind, compiled))
                .ToArray();

        return Enum.GetValues<DocumentSectionCode>()
            .Select(section => Section(
                DocumentSections.ToCode(section),
                Title(section),
                data,
                schema,
                objectKind,
                compiled))
            .ToArray();
    }

    /// <summary>Подпись раздела ПЗ: у комплектов без манифеста разделов другого источника нет.</summary>
#pragma warning disable CS0618
    private static string Title(DocumentSectionCode section) => FormSectionTitles.Of(section);
#pragma warning restore CS0618

    private static DocumentPreviewSectionDto Section(
        string code,
        string title,
        Dictionary<string, System.Text.Json.JsonElement> sections,
        SchemaVersion? schema,
        Domain.Projects.ObjectKind objectKind,
        CompiledSchema? compiled)
    {
        sections.TryGetValue(code, out var data);

        // [fix(form-validation)] + [fix(audit-2026-12-26-v2)] Передаём compiled и code в IsInactiveBranch,
        // чтобы скрывать неактивные ветки всех одиночных xs:choice (не только ObjectDescription).
        var fields = SchemaFields.Of(schema, code)
            .Where(field => !ObjectDescriptionScope.IsInactiveBranch(field, objectKind, data, compiled, code))
            .Select(field => new DocumentPreviewFieldDto(
                field.FieldId,
                field.Label,
                DocumentFields.TryGetText(data, code, field, out var text) ? text : string.Empty,
                field.Group,
                field.XmlPath))
            .ToArray();

        // Каталога нет: показываем раздел как есть, без подписей.
        return new DocumentPreviewSectionDto(
            code,
            title,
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
}
