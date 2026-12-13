namespace Memorandum.Application.Schemas;

/// <summary>Загруженный архив комплекта: то, что пришло в multipart-запросе.</summary>
/// <param name="FileName">Имя архива: сохраняется для диагностики неудачных загрузок.</param>
/// <param name="Content">Содержимое архива.</param>
public sealed record SchemaPackageFile(string? FileName, byte[] Content);
