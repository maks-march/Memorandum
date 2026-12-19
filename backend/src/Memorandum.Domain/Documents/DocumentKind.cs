using System.Text.RegularExpressions;
using Memorandum.Domain.Common;

namespace Memorandum.Domain.Documents;

/// <summary>
/// Виды документа и правила их кодов. Вид — произвольная строка, которую задаёт
/// администратор: у каждого вида свой шаблон, собранный из его XSD.
/// </summary>
/// <remarks>
/// Код вида — латиница, цифры и дефис: он попадает в адреса API и в манифест схемы,
/// поэтому форма проверяется, а встроенные коды остаются прежними — клиент
/// сопоставляет их со своими подписями. Русское название вида хранится у версии
/// схемы: у загруженных администратором видов оно своё.
/// </remarks>
public static class DocumentKinds
{
    /// <summary>Предел кода вида: сколько помещается в колонку и в адрес запроса.</summary>
    public const int CodeMaxLength = 50;

    /// <summary>Предел названия вида: оно выводится в списках и в карточке.</summary>
    public const int TitleMaxLength = 200;

    public const string ExplanatoryNote = "explanatory-note";
    public const string Conclusion = "conclusion";
    public const string Assignment = "assignment";

    /// <summary>Вид по умолчанию: до разделения видов он единственный.</summary>
    public const string Default = ExplanatoryNote;

    /// <summary>Встроенные виды: их названия известны сервису, остальные приходят с загрузкой.</summary>
    private static readonly IReadOnlyDictionary<string, string> BuiltInTitles =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [ExplanatoryNote] = "Пояснительная записка",
            [Conclusion] = "Заключение экспертизы",
            [Assignment] = "Задание на проектирование",
        };

    /// <summary>Код вида: строчная латиница, цифры и дефис, от 3 до <see cref="CodeMaxLength"/>.</summary>
    private static readonly Regex CodePattern = new(
        $"^[a-z][a-z0-9-]{{2,{CodeMaxLength - 3}}}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Встроенные коды: перечень для подсказки в ответе на неверный вид.</summary>
    public static IReadOnlyCollection<string> All => BuiltInTitles.Keys.ToArray();

    /// <summary>Название встроенного вида; у загруженного вида названия нет — его хранит версия.</summary>
    public static string? ToTitle(string? kind) =>
        kind is not null && BuiltInTitles.TryGetValue(kind, out var title) ? title : null;

    /// <summary>
    /// Код вида в каноническом виде: пусто — вид по умолчанию, иначе проверка формы.
    /// </summary>
    /// <remarks>
    /// Вид приходит из формы загрузки схемы и из запросов создания документа: пустая
    /// строка значит «по умолчанию», потому что старый клиент вида не передаёт.
    /// </remarks>
    public static bool TryParse(string? code, out string kind)
    {
        kind = Default;

        if (string.IsNullOrWhiteSpace(code))
            return true;

        var normalized = code.Trim().ToLowerInvariant();

        if (!CodePattern.IsMatch(normalized))
            return false;

        kind = normalized;
        return true;
    }

    /// <summary>Разбор кода без исключения: <c>null</c>, если код пуст или неверной формы.</summary>
    public static string? ParseCode(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : TryParse(code, out var kind) ? kind : null;

    /// <summary>Разбор кода из запроса: неверная форма — ошибка валидации.</summary>
    public static string ParseOrThrow(string? code) =>
        TryParse(code, out var kind)
            ? kind
            : throw new ValidationException(
                ErrorCodes.InvalidFormat,
                $"Вид документа «{code}»: код — строчная латиница, цифры и дефис, "
                + $"от 3 до {CodeMaxLength} символов, например {ExplanatoryNote}.");
}
