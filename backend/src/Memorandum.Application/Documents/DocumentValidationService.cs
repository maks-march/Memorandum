using System.Globalization;
using System.Text.Json;
using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Documents.Models;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents;

/// <summary>
/// Проверка документа по каталогу полей версии схемы: обязательные поля и формат значений.
/// </summary>
/// <remarks>
/// Проверка меняет статус только через <see cref="Document.RecordCheck"/>: история
/// append-only, «проверен» вручную не выставляется. Пустой каталог — предупреждение,
/// а не ошибка: комплект схемы может быть ещё не загружен, иначе документ с заполненными
/// разделами нельзя было бы проверить.
/// </remarks>
public sealed class DocumentValidationService(
    IDocumentRepository documents,
    IOrganizationRepository organizations,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IDocumentValidationService
{
    public async Task<Result<DocumentCheckDto>> ValidateAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.Id is not { } userId)
            return Result<DocumentCheckDto>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        var membership = await organizations.GetActiveMembershipAsync(userId, cancellationToken);

        if (membership is null)
            return Result<DocumentCheckDto>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Пользователь не состоит в организации."));

        if (!membership.CanWrite)
            return Result<DocumentCheckDto>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Роль не позволяет изменять документы."));

        Guard.PositiveId(documentId, "Документ");
        var document = await documents.GetDetailsAsync(documentId, cancellationToken);

        if (document is null || document.OrganizationId != membership.OrganizationId || document.IsDeleted)
            return Result<DocumentCheckDto>.Failure(Error.NotFound("Документ", documentId));

        var schema = document.SchemaVersion;
        var issues = DocumentCheckRules.Inspect(document.DataJson, schema);

        try
        {
            var check = document.RecordCheck(
                ok: issues.All(issue => !issue.IsError),
                issues,
                timeProvider.GetUtcNow().UtcDateTime,
                currentUser.Name);

            var saved = await unitOfWork.TrySaveAsync(cancellationToken);

            if (saved.IsFailure)
                return Result<DocumentCheckDto>.Failure(saved.Error);

            return Result<DocumentCheckDto>.Success(DocumentCheckRules.ToDto(check, schema?.Code));
        }
        catch (DomainException exception)
        {
            return Result<DocumentCheckDto>.Failure(Error.FromDomainException(exception));
        }
    }
}

/// <summary>Правила проверки документа: обязательные поля, формат и тип значения.</summary>
internal static class DocumentCheckRules
{
    /// <summary>Замечания по содержимому. Ошибки в списке не отменяют предупреждений.</summary>
    public static IReadOnlyCollection<DocumentCheckIssue> Inspect(string? dataJson, SchemaVersion? schema)
    {
        var sections = Sections(dataJson);
        var issues = new List<DocumentCheckIssue>();
        var catalogFields = 0;

        foreach (var section in Enum.GetValues<DocumentSectionCode>())
        {
            var code = DocumentSections.ToCode(section);
            var fields = SchemaFields.Of(schema, section);
            catalogFields += fields.Count;

            sections.TryGetValue(code, out var data);

            // Каталога нет: проверить нечего, но и молчать нельзя — иначе успешная
            // проверка у документа без единой проверенной строки выглядит как гарантия.
            if (fields.Count == 0)
            {
                issues.Add(new DocumentCheckIssue(
                    DocumentIssueSeverity.Warning,
                    ErrorCodes.PartialCheck,
                    $"Каталог полей раздела «{code}» не загружен: раздел проверен только на заполненность.",
                    section));

                continue;
            }

            foreach (var field in fields)
                issues.AddRange(Check(data, section, field));
        }

        if (catalogFields == 0)
            issues.Add(new DocumentCheckIssue(
                DocumentIssueSeverity.Warning,
                ErrorCodes.PartialCheck,
                $"Для версии схемы {schema?.Code ?? "—"} не загружен каталог полей: проверены только разделы."));

        return issues;
    }

    /// <summary>Замечания по одному полю: пустое обязательное, формат, тип.</summary>
    private static IEnumerable<DocumentCheckIssue> Check(
        JsonElement? data,
        DocumentSectionCode section,
        SchemaField field)
    {
        var code = DocumentSections.ToCode(section);
        var filled = DocumentFields.TryGetText(data, code, field.FieldId, out var text);

        if (!filled)
        {
            if (field.Required)
                yield return Issue(section, field, ErrorCodes.Required, $"Заполните поле «{field.Label}».");

            yield break;
        }

        var valid = true;

        // Формат каталога и тип поля — разные правила: дата, число и признак
        // проверяются по типу, даже если формат в каталоге не задан.
        if (field.Format is { Length: > 0 } format && !MatchesFormat(text, format))
        {
            valid = false;
            yield return Issue(
                section,
                field,
                ErrorCodes.InvalidFormat,
                $"Поле «{field.Label}» не соответствует формату «{format}».");
        }

        if (valid && ValueKinds.IsChecked(field.Kind) && !ValueKinds.Matches(text, field.Kind))
        {
            yield return Issue(
                section,
                field,
                ErrorCodes.InvalidFormat,
                $"Поле «{field.Label}» должно быть {ValueKinds.Expected(field.Kind)}.");
        }
    }

    /// <summary>
    /// Формат из каталога: <c>digits</c>, <c>inn</c>, <c>snils</c>, <c>date</c>;
    /// незнакомый формат не проверяется — правило появится вместе с каталогом.
    /// </summary>
    private static bool MatchesFormat(string value, string format) =>
        Normalize(format) switch
        {
            "digits" => value.All(char.IsAsciiDigit),
            "inn" => Guard.Inn().IsMatch(value),
            "snils" => Guard.Snils().IsMatch(value),
            "date" => DateTime.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _),
            _ => true,
        };

    private static string Normalize(string value) =>
        value.Trim().ToLowerInvariant().Replace("_", string.Empty).Replace("-", string.Empty);

    private static DocumentCheckIssue Issue(
        DocumentSectionCode section,
        SchemaField field,
        string code,
        string message) =>
        new(DocumentIssueSeverity.Error, code, message, section, field.FieldId);

    /// <summary>Содержимое по разделам: ключ — код раздела.</summary>
    private static Dictionary<string, JsonElement> Sections(string? dataJson)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(dataJson))
            return result;

        try
        {
            using var document = JsonDocument.Parse(dataJson);

            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return result;

            foreach (var property in document.RootElement.EnumerateObject())
                result[property.Name] = property.Value.Clone();
        }
        catch (JsonException)
        {
            // Некорректный JSON не должен превращаться в исключение: замечания
            // по полям будут пустыми, а проверка всё равно зафиксирует результат.
        }

        return result;
    }

    /// <summary>Результат проверки в виде контракта: замечания и счётчики.</summary>
    public static DocumentCheckDto ToDto(DocumentCheck check, string? schemaCode) =>
        new(
            check.Id,
            check.Ok,
            schemaCode ?? string.Empty,
            check.CheckedAt,
            check.UpdatedBy,
            check.Issues
                .Select(issue => new DocumentCheckIssueDto(
                    issue.Field ?? string.Empty,
                    issue.Section is { } section ? DocumentSections.ToCode(section) : string.Empty,
                    issue.Code,
                    issue.Severity.ToString(),
                    issue.Message,
                    XmlPath: null))
                .ToArray(),
            check.ErrorCount,
            check.WarningCount);
}
