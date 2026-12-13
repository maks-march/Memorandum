using Memorandum.Application.Documents;

namespace Memorandum.Api.Contracts.Documents;

/// <summary>Запрос проверки документа: контуры, раздел и обход кэша.</summary>
/// <param name="Contours">Контуры: fields, rules, xsd. Пусто — все три.</param>
/// <param name="Section">Раздел для проверки одного раздела.</param>
/// <param name="Force">Проверить заново, не используя сохранённый результат.</param>
public sealed record ValidateDocumentHttpRequest(
    IReadOnlyList<string>? Contours = null,
    string? Section = null,
    bool Force = false);
