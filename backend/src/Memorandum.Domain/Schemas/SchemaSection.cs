using Memorandum.Domain.Common;

namespace Memorandum.Domain.Schemas;

/// <summary>
/// Раздел формы из манифеста комплекта: код, подпись и порядок.
/// </summary>
/// <remarks>
/// У пояснительной записки разделы фиксированы доменом, у других видов документа свои:
/// подписи и порядок приходят вместе со схемой. Код раздела — ключ содержимого
/// документа, поэтому он же и ключ строки каталога.
/// </remarks>
public sealed class SchemaSection
{
    public const int CodeMaxLength = 50;
    public const int TitleMaxLength = 300;

    private SchemaSection()
    {
    }

    internal SchemaSection(string? code, string? title, int order)
    {
        Code = Guard.Required(code, "Код раздела", CodeMaxLength);
        Title = Guard.Required(title, "Название раздела", TitleMaxLength);
        Order = OrderOf(order);
    }

    /// <summary>Раздел из объявления схемы: тот же разбор, что и для манифеста.</summary>
    public static SchemaSection Define(string? code, string? title, int order = 0) =>
        new(code, title ?? code, order);

    public string Code { get; private set; } = null!;

    public string Title { get; private set; } = null!;

    /// <summary>Порядок вывода в форме и печатной форме.</summary>
    public int Order { get; private set; }

    /// <summary>Порядок: нулевой или отрицательный превращается в «в конце».</summary>
    private static int OrderOf(int order) => order > 0 ? order : int.MaxValue;
}
