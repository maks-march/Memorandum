using Memorandum.Domain.Documents;
using Memorandum.Domain.Projects;

namespace Memorandum.Application.Documents.Models;

/// <summary>Снимок сведений об объекте: то, что перенесено из проекта при создании записки.</summary>
/// <remarks>
/// Копия, а не ссылка: правка карточки проекта не должна задним числом менять
/// уже поданную в экспертизу записку.
/// </remarks>
public sealed record DocumentObjectDto(
    string ObjectName,
    string WorkType,
    string ObjectKind,
    string? AddressText,
    string? RegionCode,
    string? OktmoCode,
    string? OktmoName)
{
    public static DocumentObjectDto From(DocumentObjectSnapshot snapshot) =>
        new(
            snapshot.ObjectName,
            snapshot.WorkType.ToString(),
            snapshot.ObjectKind.ToString(),
            snapshot.AddressText,
            snapshot.RegionCode,
            snapshot.OktmoCode,
            snapshot.OktmoName);
}

/// <summary>Раздел редактора: что в нём лежит и заполнен ли он.</summary>
/// <param name="Code">Код раздела: object, participants, specialists, basis, tep, composition, normatives, surveys, climate, extra.</param>
/// <param name="Title">Название раздела для заголовка формы.</param>
/// <param name="Filled">Заполнен ли раздел.</param>
/// <param name="DataJson">Содержимое раздела — JSON по каталогу полей схемы.</param>
public sealed record DocumentSectionDto(string Code, string Title, bool Filled, string? DataJson)
{
    /// <summary>Раздел документа по коду перечисления: подпись берётся из каталога разделов.</summary>
    public static DocumentSectionDto From(Document document, DocumentSectionCode section) =>
        From(
            document,
            DocumentSections.ToCode(section),
            DocumentSectionTitles.For(section),
            section);

    /// <summary>
    /// Раздел по строковому коду: у комплекта второго вида документа разделы свои,
    /// поэтому код и подпись приходят из манифеста, а не из перечисления.
    /// </summary>
    public static DocumentSectionDto From(Document document, string code, string title) =>
        new(code, title, document.SectionData(code) is not null, document.SectionData(code));

    private static DocumentSectionDto From(
        Document document,
        string code,
        string title,
        DocumentSectionCode section) =>
        new(code, title, document.SectionData(section) is not null, document.SectionData(section));
}

/// <summary>Прогресс заполнения документа: проценты и разбивка по разделам.</summary>
public sealed record DocumentCompletionDto(
    int Percent,
    int FilledFields,
    int TotalFields,
    IReadOnlyList<DocumentSectionCompletionDto> Sections);

/// <summary>Прогресс по одному разделу: сколько полей заполнено из скольких.</summary>
public sealed record DocumentSectionCompletionDto(string Code, int Filled, int Total, int Required);

/// <summary>[fix(audit-2026-12-26)] Краткая ссылка на ответственного пользователя в карточке документа.</summary>
public sealed record DocumentResponsibleDto(long Id, string FullName);

/// <summary>
/// Карточка документа: метаданные, снимок объекта, участники и прогресс.
/// </summary>
/// <remarks>
/// Участники отдаются вместе с карточкой: редактор показывает их в одном экране,
/// а отдельный запрос на каждый раздел увеличивал бы время открытия.
/// </remarks>
public sealed record DocumentDetailsDto(
    DocumentListItemDto Document,
    DocumentObjectDto Object,
    IReadOnlyList<DocumentSectionDto> Sections,
    DocumentCompletionDto Completion,
    IReadOnlyList<DocumentParticipantDto> Participants,
    bool CanDownloadXml,
    DocumentResponsibleDto? Responsible = null,
    // [fix(audit-2026-12-26-v2)] Признак архивности проекта документа для read-only блокировки на фронтенде.
    bool ProjectIsArchived = false);

/// <summary>Участник документа: застройщик, ГИП, специалист и т. д.</summary>
public sealed record DocumentParticipantDto(
    DocumentParticipantKind Kind,
    string KindCode,
    PartyType PartyType,
    string PartyTypeCode,
    string FullName,
    string? Position,
    string? Snils,
    string? NrsNopriz,
    int Order);

/// <summary>Версия документа в списке: номер, автор, комментарий, схема и признак текущей.</summary>
public sealed record DocumentVersionDto(
    int Number,
    DateTime CreatedAt,
    string? CreatedBy,
    string? Comment,
    bool IsAuto,
    string Status,
    string SchemaCode = "",
    bool IsCurrent = false,
    DateTime? UpdatedAt = null);

/// <summary>Замечание проверки: где и что не так.</summary>
/// <param name="FieldId">Поле каталога; пусто у замечаний схемы.</param>
/// <param name="Section">Раздел документа.</param>
/// <param name="Code">Стабильный код правила.</param>
/// <param name="Severity">Error или Warning.</param>
/// <param name="Message">Текст для пользователя.</param>
/// <param name="XmlPath">Путь в XML, куда попадает значение.</param>
/// <param name="Contour">Контур: fields, rules или xsd.</param>
public sealed record DocumentCheckIssueDto(
    string FieldId,
    string Section,
    string Code,
    string Severity,
    string Message,
    string? XmlPath,
    string? Contour = null);

/// <summary>Результат проверки документа: когда, по какой схеме, с какими замечаниями.</summary>
/// <param name="Contours">Контуры, которыми выполнена проверка.</param>
/// <param name="DataVersion">Номер проверенной правки содержимого.</param>
public sealed record DocumentCheckDto(
    long Id,
    bool Ok,
    string SchemaCode,
    DateTime CheckedAt,
    string? CheckedBy,
    IReadOnlyList<DocumentCheckIssueDto> Errors,
    int ErrorCount,
    int WarningCount,
    IReadOnlyList<string>? Contours = null,
    int DataVersion = 0);

/// <summary>Версия целиком: снимок содержимого нужен редактору для просмотра и диффа.</summary>
public sealed record DocumentVersionDetailsDto(
    int Number,
    DateTime CreatedAt,
    string? CreatedBy,
    string? Comment,
    bool IsAuto,
    string Status,
    string DataJson,
    string SchemaCode = "",
    bool IsCurrent = false,
    DateTime? UpdatedAt = null);
