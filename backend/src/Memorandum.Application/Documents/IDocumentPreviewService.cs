using Memorandum.Application.Common;
using Memorandum.Application.Documents.Models;

namespace Memorandum.Application.Documents;

/// <summary>Раздел предпросмотра: заголовок и пары «подпись — значение».</summary>
/// <param name="Code">Код раздела документа.</param>
/// <param name="Title">Название раздела для печати.</param>
/// <param name="Filled">Есть ли в разделе заполненные поля.</param>
/// <param name="Fields">Поля в порядке каталога: подпись, значение, путь в XML.</param>
public sealed record DocumentPreviewSectionDto(
    string Code,
    string Title,
    bool Filled,
    IReadOnlyList<DocumentPreviewFieldDto> Fields);

/// <summary>Поле предпросмотра: то, что человек увидит в документе.</summary>
/// <param name="FieldId">Идентификатор поля в каталоге.</param>
/// <param name="Label">Подпись поля.</param>
/// <param name="Value">Значение; пустое, если поле не заполнено.</param>
/// <param name="Group">Группа полей внутри раздела.</param>
/// <param name="XmlPath">Куда значение попадает в XML.</param>
public sealed record DocumentPreviewFieldDto(
    string FieldId,
    string Label,
    string Value,
    string? Group,
    string? XmlPath);

/// <summary>Шапка предпросмотра: реквизиты документа и объекта.</summary>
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
public sealed record DocumentPreviewHeaderDto(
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
    string ObjectKind);

/// <summary>
/// Предпросмотр документа: шапка, участники и разделы без XML.
/// </summary>
/// <param name="Header">Реквизиты документа и объекта.</param>
/// <param name="Participants">Участники в порядке вывода.</param>
/// <param name="Sections">Разделы с заполненными и пустыми полями.</param>
public sealed record DocumentPreviewDto(
    DocumentPreviewHeaderDto Header,
    IReadOnlyList<DocumentParticipantDto> Participants,
    IReadOnlyList<DocumentPreviewSectionDto> Sections);

/// <summary>
/// Данные для предпросмотра пояснительной записки: то же, что попадёт в XML,
/// но подписями из каталога полей.
/// </summary>
public interface IDocumentPreviewService
{
    Task<Result<DocumentPreviewDto>> GetAsync(long documentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// HTML-предпросмотр: XSL из комплекта схемы, иначе серверный шаблон.
    /// </summary>
    Task<Result<string>> GetHtmlAsync(long documentId, CancellationToken cancellationToken = default);
}
