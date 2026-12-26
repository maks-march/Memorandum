namespace Memorandum.Api.Contracts.Documents;

/// <summary>Карточка документа: <c>/api/v1/documents/{id}</c>.</summary>
/// <param name="Document">Метаданные документа.</param>
/// <param name="Object">Снимок сведений об объекте.</param>
/// <param name="Responsible">Ответственный за документ.</param>
/// <param name="Sections">Разделы редактора.</param>
/// <param name="Completion">Прогресс заполнения.</param>
/// <param name="Participants">Участники документа: застройщик, ГИП, специалисты.</param>
/// <param name="CanDownloadXml">XML можно выгрузить: документ проверен без ошибок.</param>
/// <param name="ProjectIsArchived">Проект документа находится в архиве (только чтение).</param>
public sealed record DocumentDetailsHttpResponse(
    DocumentHttpResponse Document,
    DocumentObjectHttpResponse Object,
    UserRefHttpResponse? Responsible,
    IReadOnlyList<DocumentSectionHttpResponse> Sections,
    DocumentCompletionHttpResponse Completion,
    IReadOnlyList<DocumentParticipantHttpResponse> Participants,
    bool CanDownloadXml,
    // [fix(audit-2026-12-26-v2)] Передаём признак архивности проекта для read-only режима редактора и проверки.
    bool ProjectIsArchived = false)
{
    /// <summary>Карточка из сценария: участники и признак выгрузки XML приходят из домена.</summary>
    public static DocumentDetailsHttpResponse From(
        Memorandum.Application.Documents.Models.DocumentDetailsDto dto) =>
        new(
            DocumentHttpResponse.From(dto.Document),
            DocumentObjectHttpResponse.From(dto.Object),
            // [fix(audit-2026-12-26)] Передаём ответственного из домена вместо захардкоженного null.
            dto.Responsible is { } resp ? new UserRefHttpResponse(resp.Id, resp.FullName) : null,
            dto.Sections.Select(DocumentSectionHttpResponse.From).ToArray(),
            DocumentCompletionHttpResponse.From(dto.Completion),
            dto.Participants.Select(DocumentParticipantHttpResponse.From).ToArray(),
            dto.CanDownloadXml,
            dto.ProjectIsArchived);

    /// <summary>Моковая карточка для <c>/api/v1/mocks/documents/{id}</c>.</summary>
    public static DocumentDetailsHttpResponse Mock(long id = 1) =>
        new(
            DocumentHttpResponse.Mock(id),
            DocumentObjectHttpResponse.Mock(),
            UserRefHttpResponse.Mock(),
            DocumentSectionHttpResponse.MockList(),
            DocumentCompletionHttpResponse.Mock(),
            [DocumentParticipantHttpResponse.Mock()],
            CanDownloadXml: false,
            ProjectIsArchived: false);
}
