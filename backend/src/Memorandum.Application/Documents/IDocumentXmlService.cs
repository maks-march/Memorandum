using Memorandum.Application.Common;
using Memorandum.Application.Documents.Xml;

namespace Memorandum.Application.Documents;

/// <summary>Собранный XML документа: хеш, размер, версия схемы и сериализатора.</summary>
/// <param name="Id">Идентификатор артефакта.</param>
/// <param name="CheckId">Проверка, по которой собран XML.</param>
/// <param name="FileName">Имя файла для скачивания.</param>
/// <param name="Sha256">Хеш содержимого.</param>
/// <param name="SizeBytes">Размер файла.</param>
/// <param name="GeneratedAt">Когда собран.</param>
/// <param name="Content">Содержимое XML.</param>
/// <param name="SchemaCode">Версия схемы, по которой собран файл.</param>
/// <param name="SerializerVersion">Версия правил сериализации.</param>
/// <param name="DataVersion">Номер правки содержимого.</param>
/// <param name="Location">Адрес именно этой выгрузки.</param>
public sealed record DocumentXmlDto(
    long Id,
    long CheckId,
    string FileName,
    string Sha256,
    long SizeBytes,
    DateTime GeneratedAt,
    string Content,
    string SchemaCode = "",
    int SerializerVersion = DocumentXmlBuilder.SerializerVersion,
    int DataVersion = 0,
    string Location = "",
    bool Existed = false);

/// <summary>
/// Выгрузка XML: сохранение артефакта по проверке и отдача файла.
/// </summary>
/// <remarks>
/// Артефакт неизменяем: выгружается ровно тот файл, который прошёл проверку,
/// а не пересобранный по текущему содержимому документа. Поэтому выгрузка
/// разрешена только при успешной проверке той же правки содержимого.
/// </remarks>
public interface IDocumentXmlService
{
    /// <summary>
    /// Сохраняет артефакт по последней успешной проверке. Повторный вызов с тем же
    /// содержимым возвращает прежний артефакт: в истории выгрузок нет дублей.
    /// </summary>
    Task<Result<DocumentXmlDto>> SaveAsync(long documentId, CancellationToken cancellationToken = default);

    /// <summary>Артефакт документа: последний сохранённый файл.</summary>
    Task<Result<DocumentXmlDto>> GetAsync(long documentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// XML текущего содержимого без сохранения: собирается по проверке, если она
    /// актуальна, иначе по каталогу полей. В историю выгрузок не попадает.
    /// </summary>
    Task<Result<DocumentXmlDto>> RenderAsync(long documentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Файл на скачивание: последняя выгрузка, но только если проверка соответствует
    /// текущей правке содержимого. Иначе 409 <c>DOCUMENT_NOT_VERIFIED</c>.
    /// </summary>
    Task<Result<DocumentXmlDto>> DownloadAsync(long documentId, CancellationToken cancellationToken = default);

    /// <summary>Именно та выгрузка по хешу: 404, если такого артефакта у документа нет.</summary>
    Task<Result<DocumentXmlDto>> GetByHashAsync(
        long documentId,
        string sha256,
        CancellationToken cancellationToken = default);
}
