using Memorandum.Application.Common;
using Memorandum.Application.Documents.Models;

namespace Memorandum.Application.Documents;

/// <summary>
/// Проверка документа по каталогу полей версии схемы.
/// </summary>
/// <remarks>
/// Отдельно от <see cref="IDocumentEditorService"/>: проверка — не правка содержимого,
/// а фиксация результата, который меняет статус документа и разрешает выгрузку XML.
/// </remarks>
public interface IDocumentValidationService
{
    /// <summary>Проверка и запись результата в историю; статус ставит результат.</summary>
    Task<Result<DocumentCheckDto>> ValidateAsync(
        long documentId,
        CancellationToken cancellationToken = default);
}
