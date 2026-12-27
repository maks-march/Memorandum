using System.Globalization;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents;

/// <summary>
/// Соответствие значения типу поля каталога: число, дата, признак.
/// </summary>
/// <remarks>
/// Строки, тексты, справочники и таблицы по типу не проверяются: для них правило
/// задаётся форматом каталога или доменными ограничениями. Отдельный класс — чтобы
/// правила можно было прогнать тестами без HTTP и без базы.
/// </remarks>
internal static class ValueKinds
{
    /// <summary>Есть ли у типа поля проверяемое представление.</summary>
    public static bool IsChecked(FieldKind kind) => kind is FieldKind.Number or FieldKind.Date or FieldKind.Boolean;

    /// <summary>Значение соответствует типу поля.</summary>
    public static bool Matches(string value, FieldKind kind) => kind switch
    {
        // [fix(audit-2026-12-26-v2)] Убираем обычный и неразрывный пробел (\u00A0); даты проверяем строго (ISO или ДД.ММ.ГГГГ).
        FieldKind.Number => decimal.TryParse(
            value.Replace(" ", string.Empty).Replace("\u00A0", string.Empty).Replace(',', '.'),
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out _),
        FieldKind.Date => MatchesDate(value),
        FieldKind.Boolean => bool.TryParse(value, out _)
                             || value is "0" or "1"
                             || value.Equals("да", StringComparison.OrdinalIgnoreCase)
                             || value.Equals("нет", StringComparison.OrdinalIgnoreCase),
        _ => true,
    };

    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd",
        "dd.MM.yyyy",
        "yyyy-MM-ddTHH:mm",
        "yyyy-MM-ddTHH:mm:ss",
        "yyyy-MM-ddTHH:mm:ssK",
        "yyyy-MM-ddTHH:mm:ss.fffK",
        "yyyy-MM-ddTHH:mm:ss.fffffffK",
        "yyyy-MM",
        "yyyy",
    ];

    private static bool MatchesDate(string value)
    {
        var trimmed = value.Trim();
        return DateTime.TryParseExact(
                   trimmed,
                   DateFormats,
                   CultureInfo.InvariantCulture,
                   DateTimeStyles.None,
                   out _)
               || DateTimeOffset.TryParseExact(
                   trimmed,
                   ["yyyy-MM-ddTHH:mm:sszzz", "yyyy-MM-ddTHH:mm:ss.fffzzz"],
                   CultureInfo.InvariantCulture,
                   DateTimeStyles.None,
                   out _);
    }

    /// <summary>Чем должно быть значение: часть текста замечания.</summary>
    public static string Expected(FieldKind kind) => kind switch
    {
        FieldKind.Number => "числом",
        FieldKind.Date => "датой",
        FieldKind.Boolean => "признаком «да» или «нет»",
        _ => "заполнено верно",
    };
}
