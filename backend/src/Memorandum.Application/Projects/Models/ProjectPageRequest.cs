namespace Memorandum.Application.Projects.Models;

/// <summary>Запрос списка проектов: фильтры из макета плюс пагинация.</summary>
/// <remarks>
/// <c>WorkType</c> приходит строкой: значение из query-строки не должно падать
/// на разборе в enum внутри модели привязки — непонятное значение отсеивает валидатор.
/// </remarks>
public sealed record ProjectPageRequest(
    string? Search = null,
    bool? Archived = null,
    long? ResponsibleId = null,
    string? WorkType = null,
    int Page = 1,
    int PageSize = 20);
