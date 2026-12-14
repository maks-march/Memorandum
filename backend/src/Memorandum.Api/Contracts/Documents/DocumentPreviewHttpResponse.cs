using Memorandum.Api.Contracts.Participants;

namespace Memorandum.Api.Contracts.Documents;

/// <summary>Предпросмотр пояснительной записки: шапка, участники, разделы.</summary>
/// <param name="Header">Реквизиты документа и объекта.</param>
/// <param name="Participants">Участники документа.</param>
/// <param name="Sections">Разделы с полями и значениями.</param>
public sealed record DocumentPreviewHttpResponse(
    DocumentPreviewHeaderHttpResponse Header,
    IReadOnlyList<DocumentParticipantHttpResponse> Participants,
    IReadOnlyList<DocumentPreviewSectionHttpResponse> Sections)
{
    public static DocumentPreviewHttpResponse From(
        Memorandum.Application.Documents.DocumentPreviewDto dto) =>
        new(
            DocumentPreviewHeaderHttpResponse.From(dto.Header),
            dto.Participants.Select(DocumentParticipantHttpResponse.From).ToArray(),
            dto.Sections.Select(DocumentPreviewSectionHttpResponse.From).ToArray());

    /// <summary>Моковый предпросмотр для <c>/api/v1/mocks/documents/{id}/preview</c>.</summary>
    public static DocumentPreviewHttpResponse Mock() =>
        new(
            new DocumentPreviewHeaderHttpResponse(
                "Пояснительная записка",
                "01.07",
                "Редакция 01.07",
                "draft",
                "Жилой комплекс № 1",
                "ООО «Проект»",
                "Многоквартирный жилой дом",
                "г. Екатеринбург, ул. Ленина, 15",
                "65701000",
                "Construction",
                "NonIndustrial"),
            [DocumentParticipantHttpResponse.Mock()],
            DocumentPreviewSectionHttpResponse.MockList());
}

/// <summary>Шапка предпросмотра.</summary>
/// <param name="Title">Заголовок документа.</param>
/// <param name="SchemaCode">Код версии схемы.</param>
/// <param name="SchemaTitle">Название редакции.</param>
/// <param name="Status">Статус документа.</param>
/// <param name="ProjectName">Проект.</param>
/// <param name="OrganizationName">Организация.</param>
/// <param name="ObjectName">Наименование объекта.</param>
/// <param name="AddressText">Адрес объекта.</param>
/// <param name="OktmoCode">Код ОКТМО.</param>
/// <param name="WorkType">Вид работ.</param>
/// <param name="ObjectKind">Вид объекта.</param>
public sealed record DocumentPreviewHeaderHttpResponse(
    string Title,
    string SchemaCode,
    string SchemaTitle,
    string Status,
    string ProjectName,
    string OrganizationName,
    string ObjectName,
    string? AddressText,
    string? OktmoCode,
    string WorkType,
    string ObjectKind)
{
    public static DocumentPreviewHeaderHttpResponse From(
        Memorandum.Application.Documents.DocumentPreviewHeaderDto dto) =>
        new(
            dto.Title,
            dto.SchemaCode,
            dto.SchemaTitle,
            dto.Status,
            dto.ProjectName,
            dto.OrganizationName,
            dto.ObjectName,
            dto.AddressText,
            dto.OktmoCode,
            dto.WorkType,
            dto.ObjectKind);
}

/// <summary>Раздел предпросмотра.</summary>
/// <param name="Code">Код раздела.</param>
/// <param name="Title">Название раздела.</param>
/// <param name="Filled">Есть ли заполненные поля.</param>
/// <param name="Fields">Поля раздела.</param>
public sealed record DocumentPreviewSectionHttpResponse(
    string Code,
    string Title,
    bool Filled,
    IReadOnlyList<DocumentPreviewFieldHttpResponse> Fields)
{
    public static DocumentPreviewSectionHttpResponse From(
        Memorandum.Application.Documents.DocumentPreviewSectionDto dto) =>
        new(
            dto.Code,
            dto.Title,
            dto.Filled,
            dto.Fields.Select(DocumentPreviewFieldHttpResponse.From).ToArray());

    /// <summary>Моковые разделы предпросмотра.</summary>
    public static IReadOnlyList<DocumentPreviewSectionHttpResponse> MockList() =>
        [
            new(
                "object",
                "Сведения об объекте",
                Filled: true,
                [
                    new("object.name", "Наименование", "Многоквартирный жилой дом", null, "/Документ/Объект/Наименование"),
                    new("object.oktmo", "Код ОКТМО", "65701000", "Сведения об объекте", "/Документ/Объект/ОКТМО"),
                ]),
            new(
                "tep",
                "Технико-экономические показатели",
                Filled: false,
                [new("tep.area", "Площадь", string.Empty, null, "/Документ/ТЭП/Площадь")]),
        ];
}

/// <summary>Поле предпросмотра.</summary>
/// <param name="FieldId">Идентификатор поля в каталоге.</param>
/// <param name="Label">Подпись поля.</param>
/// <param name="Value">Значение; пустая строка, если поле не заполнено.</param>
/// <param name="Group">Группа полей внутри раздела.</param>
/// <param name="XmlPath">Путь в XML.</param>
public sealed record DocumentPreviewFieldHttpResponse(
    string FieldId,
    string Label,
    string Value,
    string? Group,
    string? XmlPath)
{
    public static DocumentPreviewFieldHttpResponse From(
        Memorandum.Application.Documents.DocumentPreviewFieldDto dto) =>
        new(dto.FieldId, dto.Label, dto.Value, dto.Group, dto.XmlPath);
}
