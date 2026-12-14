namespace Memorandum.Domain.Documents;

/// <summary>Вид документа: у каждого вида свой комплект схемы и свой набор разделов.</summary>
public enum DocumentKind
{
    /// <summary>Пояснительная записка (ПЗ) — 01.05 / 01.06 / 01.07.</summary>
    ExplanatoryNote = 1,

    /// <summary>Заключение экспертизы проектной документации.</summary>
    Conclusion = 2,

    /// <summary>Задание на проектирование.</summary>
    Assignment = 3,
}

/// <summary>
/// Коды видов документа в API, запросах и манифесте схемы.
/// </summary>
/// <remarks>
/// Коды латиницей и через дефис: клиент сопоставляет их со своими подписями, поэтому
/// значения менять нельзя. Русские названия — <see cref="Titles"/>: сервер отдаёт их
/// в карточках, чтобы списки не собирали подписи у себя.
/// </remarks>
public static class DocumentKinds
{
    private static readonly Dictionary<DocumentKind, string> Codes = new()
    {
        [DocumentKind.ExplanatoryNote] = "explanatory-note",
        [DocumentKind.Conclusion] = "conclusion",
        [DocumentKind.Assignment] = "assignment",
    };

    private static readonly Dictionary<DocumentKind, string> Titles = new()
    {
        [DocumentKind.ExplanatoryNote] = "Пояснительная записка",
        [DocumentKind.Conclusion] = "Заключение экспертизы",
        [DocumentKind.Assignment] = "Задание на проектирование",
    };

    /// <summary>Вид по умолчанию: до разделения схем — единственный существующий.</summary>
    public const DocumentKind Default = DocumentKind.ExplanatoryNote;

    public static IReadOnlyCollection<string> All => Codes.Values;

    public static string ToCode(DocumentKind kind) => Codes[kind];

    /// <summary>Название вида для карточки и списка.</summary>
    public static string ToTitle(DocumentKind kind) => Titles[kind];

    /// <summary>Разбор кода без исключения: код приходит из запроса и из манифеста.</summary>
    public static DocumentKind? ParseCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;

        var normalized = code.Trim();

        foreach (var pair in Codes)
        {
            if (string.Equals(pair.Value, normalized, StringComparison.OrdinalIgnoreCase))
                return pair.Key;
        }

        return null;
    }

    /// <summary>Разбор кода из запроса: неизвестный вид — ошибка валидации.</summary>
    public static DocumentKind ParseOrThrow(string? code) =>
        ParseCode(code) ?? throw new Common.ValidationException(
            Common.ErrorCodes.InvalidFormat,
            $"Вид документа «{code}» неизвестен. Допустимые: {string.Join(", ", Codes.Values)}.");
}
