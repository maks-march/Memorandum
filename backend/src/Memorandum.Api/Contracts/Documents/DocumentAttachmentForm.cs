using Microsoft.AspNetCore.Http;

namespace Memorandum.Api.Contracts.Documents;

/// <summary>Форма загрузки вложения: файл и место в документе.</summary>
/// <remarks>
/// <c>section</c> и <c>fieldId</c> приходят частями формы вместе с файлом: загрузка
/// одним запросом, без промежуточного «создать вложение, потом приложить файл».
/// </remarks>
public sealed class DocumentAttachmentForm
{
    public IFormFile? File { get; init; }

    /// <summary>Код раздела документа: обязателен.</summary>
    public string? Section { get; init; }

    /// <summary>Поле формы, к которому относится файл.</summary>
    public string? FieldId { get; init; }

    /// <summary>Номер строки таблицы, к которой относится файл.</summary>
    public int? RowIndex { get; init; }
}
