namespace Memorandum.Domain.Documents;

/// <summary>Статус документа: черновик, результат проверки, архив.</summary>
public enum DocumentStatus
{
    /// <summary>Заполняется; единственный статус, в котором документ правится содержимым.</summary>
    Draft = 1,

    /// <summary>Последняя проверка прошла: XML можно выгрузить.</summary>
    Verified = 2,

    /// <summary>Последняя проверка нашла ошибки: выгрузка запрещена.</summary>
    HasErrors = 3,

    /// <summary>Архив: только чтение. Восстановление возвращает прежний статус.</summary>
    Archived = 4,
}

/// <summary>Код статуса документа наружу: строчными, как в контракте API.</summary>
/// <remarks>
/// Ошибки проверки пишутся через подчёркивание (<c>has_errors</c>), остальные
/// статусы — просто строчными. Одна точка нужна потому, что код попадает
/// и в список документов, и в карточку.
/// </remarks>
public static class DocumentStatusCodes
{
    public static string ToCode(DocumentStatus status) => status switch
    {
        DocumentStatus.HasErrors => "has_errors",
        _ => status.ToString().ToLowerInvariant(),
    };

    /// <summary>
    /// Разбор кода из запроса. Терпит и <c>has_errors</c>, и <c>HasErrors</c>:
    /// клиенты присылают то написание, которое увидели в ответе.
    /// </summary>
    public static DocumentStatus Parse(string code) =>
        TryParse(code, out var status)
            ? status
            : throw new Common.ValidationException(
                Common.ErrorCodes.ValidationFailed,
                $"Статус «{code}» неизвестен: допустимые — {string.Join(", ", AllCodes)}.");

    /// <summary>Проверка кода без исключения: нужна валидаторам.</summary>
    public static bool TryParse(string? code, out DocumentStatus status)
    {
        status = default;

        if (string.IsNullOrWhiteSpace(code))
            return false;

        var normalized = code.Replace("_", string.Empty, StringComparison.Ordinal).Trim();

        return Enum.TryParse(normalized, ignoreCase: true, out status);
    }

    /// <summary>Коды статусов в контракте: подсказка для сообщения об ошибке.</summary>
    public static IReadOnlyCollection<string> AllCodes { get; } =
        Enum.GetValues<DocumentStatus>().Select(ToCode).ToArray();
}

/// <summary>Разделы пояснительной записки: коды совпадают с <c>section</c> в API и манифесте схемы.</summary>
public enum DocumentSectionCode
{
    /// <summary>Сведения об объекте: наименование, адрес, ОКТМО, признаки.</summary>
    Object = 1,

    /// <summary>Участники: застройщик, технический заказчик, проектная организация.</summary>
    Participants = 2,

    /// <summary>Ответственные специалисты и подписанты.</summary>
    Specialists = 3,

    /// <summary>Основания для разработки документации.</summary>
    Basis = 4,

    /// <summary>Технико-экономические показатели.</summary>
    Tep = 5,

    /// <summary>Состав проектной документации.</summary>
    Composition = 6,

    /// <summary>Нормативные и исходно-разрешительные документы.</summary>
    Normatives = 7,

    /// <summary>Отчётная документация по инженерным изысканиям.</summary>
    Surveys = 8,

    /// <summary>Климатическая и инженерно-геологическая характеристика.</summary>
    Climate = 9,

    /// <summary>Прочие сведения по схеме.</summary>
    Extra = 10,
}

/// <summary>Коды разделов в виде строк для API: <c>object</c>, <c>tep</c>, <c>composition</c>.</summary>
public static class DocumentSections
{
    private static readonly Dictionary<DocumentSectionCode, string> Codes = new()
    {
        [DocumentSectionCode.Object] = "object",
        [DocumentSectionCode.Participants] = "participants",
        [DocumentSectionCode.Specialists] = "specialists",
        [DocumentSectionCode.Basis] = "basis",
        [DocumentSectionCode.Tep] = "tep",
        [DocumentSectionCode.Composition] = "composition",
        [DocumentSectionCode.Normatives] = "normatives",
        [DocumentSectionCode.Surveys] = "surveys",
        [DocumentSectionCode.Climate] = "climate",
        [DocumentSectionCode.Extra] = "extra",
    };

    public static IReadOnlyCollection<string> All => Codes.Values;

    public static string ToCode(DocumentSectionCode section) => Codes[section];

    /// <summary>
    /// Разбор кода без исключения: код раздела приходит и из запроса, и из каталога полей,
    /// где уже проверен при публикации схемы.
    /// </summary>
    public static DocumentSectionCode? ParseCode(string? code)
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

    /// <summary>Разбор кода из запроса: неизвестный раздел — ошибка валидации.</summary>
    public static DocumentSectionCode Parse(string? code)
    {
        var normalized = Common.Guard.Required(code, "Раздел документа", 50);

        var pair = Codes.FirstOrDefault(item =>
            string.Equals(item.Value, normalized, StringComparison.OrdinalIgnoreCase));

        return pair.Key == 0
            ? throw new Common.ValidationException(
                Common.ErrorCodes.SectionNotFound,
                $"Неизвестный раздел «{normalized}»: допустимые — {string.Join(", ", All)}.")
            : pair.Key;
    }
}
