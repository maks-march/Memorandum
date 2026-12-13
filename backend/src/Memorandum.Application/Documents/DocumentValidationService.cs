using System.Globalization;
using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Dictionaries;
using Memorandum.Application.Documents.Models;
using Memorandum.Application.Documents.Xml;
using Memorandum.Application.Schemas;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents;

/// <summary>Что проверять: контуры, раздел и обход кэша.</summary>
/// <param name="Contours">Контуры в порядке проверки; пусто — все три.</param>
/// <param name="Section">Раздел для проверки одного раздела.</param>
/// <param name="Force">Проверить заново, не используя кэш по версии содержимого.</param>
public sealed record DocumentValidationRequest(
    IReadOnlyCollection<DocumentContour>? Contours = null,
    DocumentSectionCode? Section = null,
    bool Force = false)
{
    /// <summary>Контуры запроса: по умолчанию все, в порядке контракта.</summary>
    public IReadOnlyList<DocumentContour> EffectiveContours =>
        Contours is { Count: > 0 }
            ? Contours.Distinct().OrderBy(contour => (int)contour).ToArray()
            : Enum.GetValues<DocumentContour>();

    public bool Includes(DocumentContour contour) => EffectiveContours.Contains(contour);
}

/// <summary>
/// Проверка документа: каталог полей, правила и сборка XML с валидацией по XSD.
/// </summary>
/// <remarks>
/// Порядок контуров фиксирован: <c>fields</c>, затем <c>rules</c>, затем <c>xsd</c>.
/// Схема не запускается, если полевые ошибки уже не дают собрать XML: выгружать нечего.
/// Проверка меняет статус только через <see cref="Document.RecordCheck"/>: история
/// append-only, «проверен» вручную не выставляется, а выгрузка XML разрешена только
/// для проверенной версии содержимого.
/// </remarks>
public sealed class DocumentValidationService(
    IDocumentRepository documents,
    IOrganizationRepository organizations,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    SchemaSetCache schemaSets,
    IDictionaryCatalogService dictionaries) : IDocumentValidationService
{
    public Task<Result<DocumentCheckDto>> ValidateAsync(
        long documentId,
        CancellationToken cancellationToken = default) =>
        ValidateAsync(documentId, new DocumentValidationRequest(), cancellationToken);

    public async Task<Result<DocumentCheckDto>> ValidateAsync(
        long documentId,
        DocumentValidationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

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
        var contours = request.EffectiveContours;
        var context = DocumentContext.Create(document, document.DataJson);
        var issues = new List<DocumentCheckIssue>();
        string? lastXml = null;

        // Один раздел: смотрим только его поля и только его замечания правил.
        // Полный документ проверяется всеми контурами и целиком.
        var partial = request.Section is { } section;

        if (request.Includes(DocumentContour.Fields))
            issues.AddRange(DocumentCheckRules.Inspect(document.DataJson, schema, request.Section));

        // Правила читают весь документ: условие правила может жить в другом разделе,
        // а замечания при проверке раздела остаются только по самому разделу.
        if (request.Includes(DocumentContour.Rules))
        {
            var dictionaryValues = await LoadDictionaryAsync(schema, cancellationToken);

            var rules = DocumentRuleSet.Inspect(context, schema, dictionaryValues);

            if (request.Section is { } rulesSection)
                rules = rules.Where(issue => issue.Section == rulesSection);

            issues.AddRange(rules);
        }

        if (issues.Exists(issue => issue.IsError))
            contours = contours.Where(contour => contour != DocumentContour.Xsd).ToArray();

        // XML собирается по всему документу, поэтому в режиме раздела схема не запускается.
        if (request.Includes(DocumentContour.Xsd) && !partial)
        {
            var xml = new DocumentXmlValidator(schemaSets).Validate(document.DataJson, schema);

            issues.AddRange(xml.Issues);
            lastXml = xml.Xml;

            if (xml.Error is { Length: > 0 } error)
            {
                issues.Add(new DocumentCheckIssue(
                    DocumentIssueSeverity.Error,
                    DocumentIssueCodes.SchemaUnavailable,
                    error,
                    contour: DocumentContour.Xsd));
            }
        }
        else
        {
            contours = contours.Where(contour => contour != DocumentContour.Xsd).ToArray();
        }

        try
        {
            var check = document.RecordCheck(
                ok: issues.All(issue => !issue.IsError),
                issues,
                timeProvider.GetUtcNow().UtcDateTime,
                currentUser.Name,
                xmlText: partial ? null : lastXml,
                contours: contours);

            // Проверка раздела не подтверждает весь документ: прежний успех теряет силу,
            // иначе XML выгружался бы по проверке, которой не было.
            if (partial)
                document.InvalidateCheck();

            // Вложения не меняют содержимое и не входят в выгрузку: правка файлов после
            // проверки не должна снимать отметку. Иначе «проверил — приложил акт — скачал»
            // требовало бы проверять документ повторно без всяких изменений в XML.
            document.ConfirmCheckForAttachments(timeProvider.GetUtcNow().UtcDateTime, currentUser.Name);

            var saved = await unitOfWork.TrySaveAsync(cancellationToken);

            if (saved.IsFailure)
                return Result<DocumentCheckDto>.Failure(saved.Error);

            return Result<DocumentCheckDto>.Success(
                DocumentCheckRules.ToDto(check, schema?.Code, document.DataVersion));
        }
        catch (DomainException exception)
        {
            return Result<DocumentCheckDto>.Failure(Error.FromDomainException(exception));
        }
    }

    /// <summary>
    /// Значения словарей версии схемы: по ним контур правил проверяет поля-справочники.
    /// Без словаря правило не применяется — иначе проверка падала бы на каждой загрузке.
    /// </summary>
    private async Task<IReadOnlySet<string>?> LoadDictionaryAsync(
        SchemaVersion? schema,
        CancellationToken cancellationToken)
    {
        if (schema is null)
            return null;

        var values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var code in SchemaDictionaries.KnownCodes)
        {
            var result = await dictionaries.GetValuesAsync(code, schema.Code, cancellationToken);

            if (result.IsSuccess)
            {
                foreach (var item in result.Value.Items)
                    values.Add(item.Code);
            }
        }

        return values.Count > 0 ? values : null;
    }
}

/// <summary>Контур полей: обязательность, формат, тип, диапазон и длина значения.</summary>
internal static class DocumentCheckRules
{
    /// <summary>Замечания по содержимому. Ошибки в списке не отменяют предупреждений.</summary>
    public static IReadOnlyCollection<DocumentCheckIssue> Inspect(
        string? dataJson,
        SchemaVersion? schema,
        DocumentSectionCode? only = null)
    {
        var sections = DocumentFields.Sections(dataJson);
        var issues = new List<DocumentCheckIssue>();
        var catalogFields = 0;

        foreach (var section in Enum.GetValues<DocumentSectionCode>())
        {
            // Проверка одного раздела: остальные не считаются, иначе счётчики врут.
            if (only is not null && section != only)
                continue;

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
                    DocumentIssueCodes.PartialCheck,
                    $"Каталог полей раздела «{code}» не загружен: раздел проверен только на заполненность.",
                    section));

                continue;
            }

            foreach (var field in fields)
                issues.AddRange(Check(data, section, field));
        }

        if (catalogFields == 0 && only is null)
            issues.Add(new DocumentCheckIssue(
                DocumentIssueSeverity.Warning,
                DocumentIssueCodes.PartialCheck,
                $"Для версии схемы {schema?.Code ?? "—"} не загружен каталог полей: проверены только разделы."));

        return issues;
    }

    /// <summary>Замечания по одному полю: пустое обязательное, формат, тип, диапазон, длина.</summary>
    private static IEnumerable<DocumentCheckIssue> Check(
        System.Text.Json.JsonElement? data,
        DocumentSectionCode section,
        SchemaField field)
    {
        var code = DocumentSections.ToCode(section);
        var filled = DocumentFields.TryGetText(data, code, field.FieldId, out var text);

        if (!filled)
        {
            if (field.Required)
                yield return Issue(
                    DocumentIssueCodes.RequiredMissing,
                    $"Заполните поле «{field.Label}».",
                    section,
                    field);

            yield break;
        }

        // Формат каталога и тип поля — разные правила: дата, число и признак
        // проверяются по типу, даже если формат в каталоге не задан.
        if (field.Format is { Length: > 0 } format && !MatchesFormat(text, format))
        {
            yield return Issue(
                DocumentIssueCodes.FormatInvalid,
                $"Поле «{field.Label}» не соответствует формату «{format}».",
                section,
                field);

            yield break;
        }

        if (ValueKinds.IsChecked(field.Kind) && !ValueKinds.Matches(text, field.Kind))
        {
            yield return Issue(
                DocumentIssueCodes.KindInvalid,
                $"Поле «{field.Label}» должно быть {ValueKinds.Expected(field.Kind)}.",
                section,
                field);

            yield break;
        }

        // Диапазон и длина — границы из манифеста: они есть только у своей версии схемы.
        if (field.Kind == FieldKind.Number
            && TryNumber(text, out var number)
            && ((field.Min is { } min && number < min) || (field.Max is { } max && number > max)))
        {
            yield return Issue(
                DocumentIssueCodes.ValueOutOfRange,
                $"Поле «{field.Label}» должно быть в диапазоне "
                + $"{field.Min?.ToString(CultureInfo.InvariantCulture) ?? "—"}…{field.Max?.ToString(CultureInfo.InvariantCulture) ?? "—"}.",
                section,
                field);
        }

        if (field.MaxLength is { } limit && text.Length > limit)
        {
            yield return Issue(
                DocumentIssueCodes.MaxLength,
                $"Поле «{field.Label}» длиннее {limit} символов.",
                section,
                field);
        }
    }

    private static bool TryNumber(string value, out decimal number) =>
        decimal.TryParse(
            value.Replace(" ", string.Empty).Replace(',', '.'),
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out number);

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
        string code,
        string message,
        DocumentSectionCode section,
        SchemaField field) =>
        new(
            DocumentIssueSeverity.Error,
            code,
            message,
            section,
            field.FieldId,
            DocumentContour.Fields,
            field.XmlPath);

    /// <summary>Результат проверки в виде контракта: замечания, счётчики и контуры.</summary>
    public static DocumentCheckDto ToDto(DocumentCheck check, string? schemaCode, int dataVersion) =>
        new(
            check.Id,
            check.Ok,
            schemaCode ?? string.Empty,
            check.CheckedAt,
            check.UpdatedBy,
            ToIssues(check),
            check.ErrorCount,
            check.WarningCount,
            check.Contours.Select(contour => DocumentContourCodes.ToCode(contour)).ToArray(),
            check.DataVersion > 0 ? check.DataVersion : dataVersion);

    /// <summary>Замечания в порядке контуров: клиент не сортирует ответ сам.</summary>
    public static IReadOnlyList<DocumentCheckIssueDto> ToIssues(DocumentCheck check) =>
        check.Issues
            .OrderBy(issue => issue.ContourOrder)
            .Select(issue => new DocumentCheckIssueDto(
                issue.Field ?? string.Empty,
                issue.Section is { } section ? DocumentSections.ToCode(section) : string.Empty,
                issue.Code,
                issue.Severity.ToString(),
                issue.Message,
                issue.XmlPath,
                DocumentContourCodes.ToCode(issue.Contour)))
            .ToArray();
}

/// <summary>Коды контуров наружу: <c>fields</c>, <c>rules</c>, <c>xsd</c>.</summary>
public static class DocumentContourCodes
{
    public static string ToCode(DocumentContour contour) => contour switch
    {
        DocumentContour.Fields => "fields",
        DocumentContour.Rules => "rules",
        _ => "xsd",
    };

    /// <summary>Разбор кода контура из запроса; неизвестный — <c>null</c>.</summary>
    public static DocumentContour? Parse(string? code) => code?.Trim().ToLowerInvariant() switch
    {
        "fields" => DocumentContour.Fields,
        "rules" => DocumentContour.Rules,
        "xsd" => DocumentContour.Xsd,
        _ => null,
    };
}
