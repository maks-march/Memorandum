namespace Memorandum.Api.Contracts;

/// <summary>Создание пояснительной записки: заголовок и версия схемы.</summary>
public sealed record CreateDocumentHttpRequest(string? Title, string? SchemaCode);
