namespace Memorandum.Application.Documents.Models;

/// <summary>Создание пояснительной записки: заголовок и версия схемы.</summary>
public sealed record CreateDocumentRequest(string? Title, string? SchemaCode);
