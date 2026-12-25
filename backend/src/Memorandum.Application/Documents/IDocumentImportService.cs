using Memorandum.Application.Common;

namespace Memorandum.Application.Documents;

/// <summary>Итог импорта XML в документ.</summary>
/// <param name="DocumentId">Документ, в который перенесено содержимое.</param>
/// <param name="ImportId">Запись истории импорта.</param>
/// <param name="DetectedSchemaCode">Версия схемы, распознанная по XML.</param>
/// <param name="ImportedFields">Сколько полей перенесено.</param>
/// <param name="Warnings">Что не перенесено: путь в XML и причина.</param>
public sealed record DocumentImportDto(
    long DocumentId,
    long ImportId,
    string? DetectedSchemaCode,
    int ImportedFields,
    IReadOnlyList<ImportWarningDto> Warnings,
    bool Partial);

/// <summary>Несопоставленный узел: адрес в XML и причина.</summary>
public sealed record ImportWarningDto(string Path, string Reason);

/// <summary>Загруженный файл импорта: имя и содержимое из формы.</summary>
public sealed record ImportFile(string? FileName, byte[] Content);

/// <summary>Импорт XML пояснительной записки в новый документ проекта.</summary>
/// <remarks>
/// Файл — чужой ввод: читается без DOCTYPE и внешних сущностей, переносятся только
/// значения по путям каталога полей. Неудачный разбор не остаётся без следа в истории,
/// но документ при этом не создаётся.
/// </remarks>
public interface IDocumentImportService
{
    /// <summary>
    /// Импорт: вид и версия схемы берутся из <paramref name="schemaCode"/>/<paramref name="kind"/>
    /// при явном выборе, либо определяются автоматически по XML.
    /// </summary>
    // [fix(import-schema-title)] Добавлен опциональный параметр schemaCode (по умолчанию null для обратной совместимости).
    Task<Result<DocumentImportDto>> ImportAsync(
        long projectId,
        ImportFile file,
        string? title,
        string? kind = null,
        string? schemaCode = null,
        CancellationToken cancellationToken = default);
}
