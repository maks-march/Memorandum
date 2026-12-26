using Memorandum.Domain.Documents;
using Memorandum.Domain.Projects;

namespace Memorandum.Application.Documents.Models;

/// <summary>
/// Правка документа. Незаданное поле (<c>null</c>) остаётся прежним.
/// </summary>
/// <remarks>
/// [fix(versions-schema-xsd)] Поддерживает смену активной XML-схемы документа (<c>SchemaCode</c> / <c>Kind</c>).
/// </remarks>
public sealed record UpdateDocumentRequest(
    string? Title = null,
    long? ResponsibleUserId = null,
    string? SchemaCode = null,
    string? Kind = null);

/// <summary>Автосохранение одного раздела редактора.</summary>
/// <param name="DataJson">Содержимое раздела, JSON по каталогу полей схемы; пустое — очистить.</param>
public sealed record FillSectionRequest(string? DataJson);

/// <summary>Ручной снапшот содержимого документа.</summary>
/// <param name="Comment">Комментарий к версии: по нему версии различают в списке.</param>
public sealed record CreateVersionRequest(string? Comment = null);

/// <summary>[fix(versions-schema-xsd)] Обновление существующей версии текущим содержимым и схемой документа.</summary>
/// <param name="Comment">Новый комментарий; если пусто — сохраняется прежний.</param>
public sealed record UpdateVersionRequest(string? Comment = null);

/// <summary>Восстановление версии: содержимое заменяется снимком, текущее сохраняется автоснапшотом.</summary>
public sealed record RestoreVersionRequest(int? Number);

/// <summary>Участник документа в запросе: ГИП, застройщик, специалист.</summary>
/// <param name="Kind">Роль: Customer, Designer, Gip, Gap, Nrs, Surveyor, Contractor.</param>
/// <param name="PartyType">Тип стороны: Organization, Entrepreneur, Individual, Foreign.</param>
/// <param name="FullName">Наименование организации или ФИО.</param>
/// <param name="Position">Должность подписанта.</param>
/// <param name="Snils">СНИЛС специалиста: обязателен по формату, если указан.</param>
/// <param name="NrsNopriz">Номер в НРС НОПРИЗ.</param>
/// <param name="Order">Порядок вывода в документе.</param>
public sealed record AddParticipantRequest(
    string? Kind,
    string? PartyType,
    string? FullName,
    string? Position = null,
    string? Snils = null,
    string? NrsNopriz = null,
    int Order = 0);

/// <summary>Правка участника документа: незаданное поле остаётся прежним.</summary>
public sealed record UpdateParticipantRequest(
    string? FullName = null,
    string? Position = null,
    string? Snils = null,
    string? NrsNopriz = null,
    int? Order = null);

/// <summary>Снимок объекта для правки из документа.</summary>
public sealed record UpdateDocumentObjectRequest(
    string? ObjectName = null,
    string? WorkType = null,
    string? ObjectKind = null,
    string? AddressText = null,
    string? RegionCode = null,
    string? OktmoCode = null,
    string? OktmoName = null);

/// <summary>Значения полей по каталогу схемы — для правки снимка объекта.</summary>
public sealed record DocumentObjectFields(
    string? ObjectName,
    WorkType WorkType,
    ObjectKind ObjectKind,
    string? AddressText,
    string? RegionCode,
    string? OktmoCode,
    string? OktmoName);

/// <summary>Названия разделов: коды совпадают с <see cref="DocumentSectionCode"/>.</summary>
public static class DocumentSectionTitles
{
    private static readonly Dictionary<DocumentSectionCode, string> Titles = new()
    {
        [DocumentSectionCode.Object] = "Сведения об объекте капитального строительства",
        [DocumentSectionCode.Participants] = "Участники подготовки документации",
        [DocumentSectionCode.Specialists] = "Ответственные специалисты и подписанты",
        [DocumentSectionCode.Basis] = "Основания для разработки документации",
        [DocumentSectionCode.Tep] = "Технико-экономические показатели",
        [DocumentSectionCode.Composition] = "Состав проектной документации",
        [DocumentSectionCode.Normatives] = "Нормативные и исходно-разрешительные документы",
        [DocumentSectionCode.Surveys] = "Отчётная документация по инженерным изысканиям",
        [DocumentSectionCode.Climate] = "Климатическая и инженерно-геологическая характеристика",
        [DocumentSectionCode.Extra] = "Прочие сведения",
    };

    public static string For(DocumentSectionCode section) => Titles[section];

    /// <summary>Порядок разделов в форме: тот же, что в перечислении.</summary>
    public static int OrderOf(DocumentSectionCode section) => (int)section;
}
