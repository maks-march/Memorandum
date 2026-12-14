namespace Memorandum.Application.Documents.Models;

/// <summary>Создание пояснительной записки: заголовок и версия схемы.</summary>
/// <summary>Создание пояснительной записки: вид необязателен, по умолчанию — ПЗ.</summary>
/// <param name="Title">Заголовок документа.</param>
/// <param name="SchemaCode">Код версии схемы: уникален внутри вида.</param>
/// <param name="Kind">Вид документа; пусто — пояснительная записка.</param>
public sealed record CreateDocumentRequest(string? Title, string? SchemaCode, string? Kind = null);
