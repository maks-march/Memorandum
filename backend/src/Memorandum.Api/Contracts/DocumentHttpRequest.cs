namespace Memorandum.Api.Contracts;

/// <summary>Создание пояснительной записки: заголовок и версия схемы.</summary>
/// <param name="Title">Заголовок документа.</param>
/// <param name="SchemaCode">Код версии схемы: уникален внутри вида.</param>
/// <param name="Kind">Вид документа; пусто — пояснительная записка.</param>
public sealed record CreateDocumentHttpRequest(string? Title, string? SchemaCode, string? Kind = null);
