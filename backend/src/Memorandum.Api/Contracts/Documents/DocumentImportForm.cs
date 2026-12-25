using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Memorandum.Api.Contracts.Documents;

/// <summary>Форма импорта: XML пояснительной записки и необязательный заголовок.</summary>
public sealed class DocumentImportForm
{
    [FromForm(Name = "file")]
    public IFormFile? File { get; init; }

    /// <summary>Заголовок нового документа; без него берётся имя файла.</summary>
    [FromForm(Name = "title")]
    public string? Title { get; init; }

    /// <summary>Вид документа, если по файлу его определить нельзя (совпали пространства имён).</summary>
    [FromForm(Name = "kind")]
    public string? Kind { get; init; }

    // [fix(import-schema-title)] Опциональный код версии XML-схемы, выбранный пользователем на форме импорта.
    /// <summary>Код версии схемы для разбора; если не указан — определяется автоматически по XML.</summary>
    [FromForm(Name = "schemaCode")]
    public string? SchemaCode { get; init; }
}

/// <summary>Итог импорта XML.</summary>
/// <param name="DocumentId">Созданный документ.</param>
/// <param name="ImportId">Запись истории импорта.</param>
/// <param name="DetectedSchemaCode">Распознанная версия схемы.</param>
/// <param name="ImportedFields">Сколько полей перенесено.</param>
/// <param name="Warnings">Что не перенесено: путь в XML и причина.</param>
/// <param name="Partial">Часть значений не перенесена.</param>
public sealed record DocumentImportResultHttpResponse(
    long DocumentId,
    long ImportId,
    string? DetectedSchemaCode,
    int ImportedFields,
    IReadOnlyList<ImportWarningHttpResponse> Warnings,
    bool Partial)
{
    public static DocumentImportResultHttpResponse From(
        Memorandum.Application.Documents.DocumentImportDto dto) =>
        new(
            dto.DocumentId,
            dto.ImportId,
            dto.DetectedSchemaCode,
            dto.ImportedFields,
            dto.Warnings.Select(warning => new ImportWarningHttpResponse(warning.Path, warning.Reason)).ToArray(),
            dto.Partial);
}
