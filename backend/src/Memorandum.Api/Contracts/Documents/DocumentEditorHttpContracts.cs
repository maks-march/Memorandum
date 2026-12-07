using Memorandum.Application.Documents.Models;

namespace Memorandum.Api.Contracts.Documents;

/// <summary>Правка документа: заголовок и ответственный.</summary>
/// <param name="Title">Новый заголовок; не передан — остаётся прежним.</param>
/// <param name="ResponsibleUserId">Ответственный за документ; должен быть участником проекта.</param>
public sealed record UpdateDocumentHttpRequest(string? Title = null, long? ResponsibleUserId = null)
{
    public UpdateDocumentRequest ToRequest() => new(Title, ResponsibleUserId);
}

/// <summary>Автосохранение раздела: <c>PUT /api/v1/documents/{id}/sections/{section}</c>.</summary>
/// <param name="DataJson">Содержимое раздела, JSON по каталогу полей схемы; пустое — очистить раздел.</param>
public sealed record FillSectionHttpRequest(string? DataJson);

/// <summary>Ручной снапшот содержимого.</summary>
/// <param name="Comment">Комментарий к версии.</param>
public sealed record CreateVersionHttpRequest(string? Comment = null);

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
    string DataJson)
{
    public static DocumentVersionDetailsHttpResponse From(DocumentVersionDetailsDto dto) =>
        new(dto.Number, dto.CreatedAt, dto.CreatedBy, dto.Comment, dto.IsAuto, dto.Status, dto.DataJson);
}
