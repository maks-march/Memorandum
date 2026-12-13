namespace Memorandum.Api.Contracts.Documents;

/// <summary>Результат проверки документа.</summary>
/// <param name="Id">Идентификатор проверки.</param>
/// <param name="Ok">Проверка прошла без ошибок.</param>
/// <param name="SchemaCode">Версия схемы, по которой проверяли.</param>
/// <param name="CheckedAt">Когда проверяли.</param>
/// <param name="CheckedBy">Кто запускал проверку.</param>
/// <param name="Errors">Замечания проверки.</param>
/// <param name="Counts">Сколько ошибок и предупреждений.</param>
/// <param name="Contours">Контуры, которыми выполнялась проверка.</param>
/// <param name="DataVersion">Номер проверенной правки содержимого.</param>
public sealed record DocumentCheckHttpResponse(
    long Id,
    bool Ok,
    string SchemaCode,
    DateTime CheckedAt,
    string? CheckedBy,
    IReadOnlyList<DocumentCheckIssueHttpResponse> Errors,
    DocumentCheckCountsHttpResponse Counts,
    IReadOnlyList<string> Contours,
    int DataVersion)
{
    public static DocumentCheckHttpResponse From(
        Memorandum.Application.Documents.Models.DocumentCheckDto dto) =>
        new(
            dto.Id,
            dto.Ok,
            dto.SchemaCode,
            dto.CheckedAt,
            dto.CheckedBy,
            dto.Errors
                .Select(issue => new DocumentCheckIssueHttpResponse(
                    issue.FieldId,
                    issue.Section,
                    issue.Code,
                    issue.Severity,
                    issue.Message,
                    issue.XmlPath,
                    issue.Contour ?? "fields"))
                .ToArray(),
            new DocumentCheckCountsHttpResponse(dto.ErrorCount, dto.WarningCount),
            dto.Contours ?? [],
            dto.DataVersion);

    /// <summary>Моковый результат для <c>/api/v1/mocks/documents/{id}/checks</c>.</summary>
    public static DocumentCheckHttpResponse Mock(long id = 1) =>
        new(
            id,
            Ok: false,
            "01.07",
            new DateTime(2026, 9, 4, 15, 0, 0, DateTimeKind.Utc),
            "Иванов Иван Иванович",
            [
                new("object.area", "object", "required_missing", "Error", "Не заполнена площадь объекта", "/Документ/Объект/Площадь", "fields"),
                new("tep.rows", "tep", "PARTIAL_CHECK", "Warning", "Таблица ТЭП пуста", "/Документ/ТЭП", "rules"),
            ],
            new(Errors: 1, Warnings: 1),
            ["fields", "rules", "xsd"],
            17);

    /// <summary>Моковая история проверок.</summary>
    public static IReadOnlyList<DocumentCheckHttpResponse> MockList() => [Mock(1), Mock(2) with { Ok = true, Counts = new(0, 1) }];
}

/// <summary>Замечание проверки.</summary>
/// <param name="FieldId">Поле, к которому относится замечание.</param>
/// <param name="Section">Код раздела.</param>
/// <param name="Code">Код правила.</param>
/// <param name="Severity">Error или Warning.</param>
/// <param name="Message">Текст для пользователя.</param>
/// <param name="XmlPath">Путь в XML, куда попадает значение.</param>
/// <param name="Contour">Контур: fields, rules или xsd.</param>
public sealed record DocumentCheckIssueHttpResponse(
    string FieldId,
    string Section,
    string Code,
    string Severity,
    string Message,
    string? XmlPath,
    string Contour);

/// <summary>Счётчики замечаний.</summary>
/// <param name="Errors">Ошибок.</param>
/// <param name="Warnings">Предупреждений.</param>
public sealed record DocumentCheckCountsHttpResponse(int Errors, int Warnings);
