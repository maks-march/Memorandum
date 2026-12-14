namespace Memorandum.Application.Schemas;

/// <summary>Загруженная схема: то, что пришло в multipart-запросе.</summary>
/// <param name="FileName">Имя файла схемы: сохраняется вместе с версией.</param>
/// <param name="Content">Содержимое файла схемы.</param>
public sealed record SchemaPackageFile(string? FileName, byte[] Content);
