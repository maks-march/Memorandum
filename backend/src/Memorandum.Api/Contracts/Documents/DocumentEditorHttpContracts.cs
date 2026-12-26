using Memorandum.Application.Documents.Models;

namespace Memorandum.Api.Contracts.Documents;

/// <summary>Правка документа: заголовок, ответственный и XML-схема.</summary>
/// <param name="Title">Новый заголовок; не передан — остаётся прежним.</param>
/// <param name="ResponsibleUserId">Ответственный за документ; должен быть участником проекта.</param>
/// <param name="SchemaCode">[fix(versions-schema-xsd)] Код новой активной версии XML-схемы; не передан — схема прежняя.</param>
/// <param name="Kind">[fix(versions-schema-xsd)] Вид документа для уточнения версии схемы при совпадении кодов.</param>
public sealed record UpdateDocumentHttpRequest(
    string? Title = null,
    long? ResponsibleUserId = null,
    string? SchemaCode = null,
    string? Kind = null)
{
    public UpdateDocumentRequest ToRequest() => new(Title, ResponsibleUserId, SchemaCode, Kind);
}

/// <summary>Автосохранение раздела: <c>PUT /api/v1/documents/{id}/sections/{section}</c>.</summary>
/// <param name="DataJson">Содержимое раздела, JSON по каталогу полей схемы; пустое — очистить раздел.</param>
public sealed record FillSectionHttpRequest(string? DataJson);

/// <summary>Ручной снапшот содержимого.</summary>
/// <param name="Comment">Комментарий к версии.</param>
public sealed record CreateVersionHttpRequest(string? Comment = null);

/// <summary>[fix(versions-schema-xsd)] Обновление существующей версии текущим содержимым документа.</summary>
/// <param name="Comment">Новый комментарий; если пусто — сохраняется прежний.</param>
public sealed record UpdateVersionHttpRequest(string? Comment = null);

/// <summary>Участник документа в ответе API.</summary>
public sealed record DocumentParticipantHttpResponse(
    string Kind,
    string PartyType,
    string FullName,
    string? Position,
    string? Snils,
    string? NrsNopriz,
    int Order)
{
    public static DocumentParticipantHttpResponse From(DocumentParticipantDto dto) =>
        new(dto.KindCode, dto.PartyTypeCode, dto.FullName, dto.Position, dto.Snils, dto.NrsNopriz, dto.Order);

    /// <summary>Моковый участник для заглушек.</summary>
    public static DocumentParticipantHttpResponse Mock() =>
        new("Gip", "Individual", "Иванов Иван Иванович", "Главный инженер проекта", "123-456-789 01", "П-123456", 1);
}

/// <summary>Версия документа.</summary>
public sealed record DocumentVersionDetailsHttpResponse(
    int Number,
    DateTime CreatedAt,
    string? CreatedBy,
    string? Comment,
    bool IsAuto,
    string Status,
    string DataJson,
    string SchemaCode = "",
    bool IsCurrent = false,
    DateTime? UpdatedAt = null)
{
    public static DocumentVersionDetailsHttpResponse From(DocumentVersionDetailsDto dto) =>
        new(dto.Number, dto.CreatedAt, dto.CreatedBy, dto.Comment, dto.IsAuto, dto.Status, dto.DataJson, dto.SchemaCode, dto.IsCurrent, dto.UpdatedAt);
}

/// <summary>Правка снимка сведений об объекте: незаданное поле остаётся прежним.</summary>
/// <param name="ObjectName">Наименование объекта капитального строительства.</param>
/// <param name="WorkType">Вид работ: Construction, Reconstruction, MajorRepair, Demolition.</param>
/// <param name="ObjectKind">Тип объекта: Linear, Industrial, NonIndustrial.</param>
/// <param name="AddressText">Адрес (местоположение) объекта.</param>
/// <param name="RegionCode">Код субъекта РФ: две цифры.</param>
/// <param name="OktmoCode">Код ОКТМО: 8 или 11 цифр.</param>
/// <param name="OktmoName">Наименование ОКТМО.</param>
public sealed record UpdateDocumentObjectHttpRequest(
    string? ObjectName = null,
    string? WorkType = null,
    string? ObjectKind = null,
    string? AddressText = null,
    string? RegionCode = null,
    string? OktmoCode = null,
    string? OktmoName = null)
{
    public UpdateDocumentObjectRequest ToRequest() =>
        new(ObjectName, WorkType, ObjectKind, AddressText, RegionCode, OktmoCode, OktmoName);
}

/// <summary>Новый участник документа.</summary>
/// <param name="Kind">Роль: Customer, Designer, Gip, Gap, Nrs, Surveyor, Contractor.</param>
/// <param name="PartyType">Тип стороны: Organization, Entrepreneur, Individual, Foreign.</param>
/// <param name="FullName">Наименование организации или ФИО.</param>
/// <param name="Position">Должность подписанта.</param>
/// <param name="Snils">СНИЛС: 11 цифр, если указан.</param>
/// <param name="NrsNopriz">Номер в НРС НОПРИЗ.</param>
/// <param name="Order">Порядок вывода в документе.</param>
public sealed record AddParticipantHttpRequest(
    string? Kind,
    string? PartyType,
    string? FullName,
    string? Position = null,
    string? Snils = null,
    string? NrsNopriz = null,
    int Order = 0)
{
    public AddParticipantRequest ToRequest() =>
        new(Kind, PartyType, FullName, Position, Snils, NrsNopriz, Order);
}

/// <summary>Правка участника: роль и тип стороны не меняются.</summary>
public sealed record UpdateParticipantHttpRequest(
    string? FullName = null,
    string? Position = null,
    string? Snils = null,
    string? NrsNopriz = null,
    int? Order = null)
{
    public UpdateParticipantRequest ToRequest() => new(FullName, Position, Snils, NrsNopriz, Order);
}
