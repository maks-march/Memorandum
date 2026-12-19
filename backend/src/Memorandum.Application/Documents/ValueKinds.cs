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
        // Разделитель разрядов и запятая как десятичный знак допустимы: так пишут в записке.
        FieldKind.Number => decimal.TryParse(
            value.Replace(" ", string.Empty).Replace(',', '.'),
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out _),
        FieldKind.Date => DateTime.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out _),
        FieldKind.Boolean => bool.TryParse(value, out _)
                             || value is "0" or "1"
                             || value.Equals("да", StringComparison.OrdinalIgnoreCase)
                             || value.Equals("нет", StringComparison.OrdinalIgnoreCase),
        _ => true,
    };

    /// <summary>Чем должно быть значение: часть текста замечания.</summary>
    public static string Expected(FieldKind kind) => kind switch
    {
        FieldKind.Number => "числом",
        FieldKind.Date => "датой",
        FieldKind.Boolean => "признаком «да» или «нет»",
        _ => "заполнено верно",
    };
}
