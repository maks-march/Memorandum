using Memorandum.Application.Common;

namespace Memorandum.Application.Documents;

/// <summary>Собранный XML документа: хеш, размер и имя файла.</summary>
/// <param name="Id">Идентификатор артефакта.</param>
/// <param name="CheckId">Проверка, по которой собран XML.</param>
/// <param name="FileName">Имя файла для скачивания.</param>
/// <param name="Sha256">Хеш содержимого.</param>
/// <param name="SizeBytes">Размер файла.</param>
/// <param name="GeneratedAt">Когда собран.</param>
/// <param name="Content">Содержимое XML.</param>
public sealed record DocumentXmlDto(
    long Id,
    long CheckId,
    string FileName,
    string Sha256,
    long SizeBytes,
    DateTime GeneratedAt,
    string Content);

/// <summary>
/// Выгрузка XML: сохранение артефакта по проверке и отдача файла.
/// </summary>
public interface IDocumentXmlService
{
    /// <summary>
    /// Сохраняет артефакт по последней успешной проверке. Повторный вызов с тем же
    /// содержимым возвращает прежний артефакт: в истории выгрузок нет дублей.
    /// </summary>
    Task<Result<DocumentXmlDto>> SaveAsync(long documentId, CancellationToken cancellationToken = default);

    /// <summary>Артефакт документа: последний сохранённый файл.</summary>
    Task<Result<DocumentXmlDto>> GetAsync(long documentId, CancellationToken cancellationToken = default);
}
