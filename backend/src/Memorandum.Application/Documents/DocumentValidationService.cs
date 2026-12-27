using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Dictionaries;
using Memorandum.Application.Documents.Models;
using Memorandum.Application.Documents.Xml;
using Memorandum.Application.Schemas;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Projects;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents;

/// <summary>Что проверять: контуры, раздел и обход кэша.</summary>
/// <param name="Contours">Контуры в порядке проверки; пусто — все три.</param>
/// <param name="Section">Код раздела для проверки одного раздела — из манифеста версии.</param>
/// <param name="Force">Проверить заново, не используя кэш по версии содержимого.</param>
public sealed record DocumentValidationRequest(
    IReadOnlyCollection<DocumentContour>? Contours = null,
    string? Section = null,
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
    IDictionaryCatalogService dictionaries,
    IDictionaryRepository? dictionaryRepo = null) : IDocumentValidationService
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

        // [fix(audit-2026-12-26)] Безопасная проверка id <= 0 (404 вместо 500) и защита от проверки в архивном проекте.
        if (documentId <= 0)
            return Result<DocumentCheckDto>.Failure(Error.NotFound("Документ", documentId));

        var document = await documents.GetDetailsAsync(documentId, cancellationToken);

        if (document is null || document.OrganizationId != membership.OrganizationId || document.IsDeleted)
            return Result<DocumentCheckDto>.Failure(Error.NotFound("Документ", documentId));

        if (document.Project?.IsArchived == true)
            return Result<DocumentCheckDto>.Failure(Error.Business(
                ErrorCodes.ProjectArchived,
                "Нельзя проверять документы в архивном проекте."));

        var schema = document.SchemaVersion;
        var contours = request.EffectiveContours;
        var compiled = schemaSets.Get(schema);
        var context = DocumentContext.Create(document, document.DataJson, schema, compiled);
        var issues = new List<DocumentCheckIssue>();
        string? lastXml = null;

        // Один раздел: смотрим только его поля и только его замечания правил.
        // Полный документ проверяется всеми контурами и целиком.
        var sectionCode = request.Section;

        if (sectionCode is { Length: > 0 }
            && !SchemaSections.Codes(schema).Contains(sectionCode, StringComparer.OrdinalIgnoreCase))
            return Result<DocumentCheckDto>.Failure(Error.Business(
                ErrorCodes.SectionNotFound,
                $"Раздел «{sectionCode}» не объявлен в версии схемы {schema?.Code ?? "—"}."));

        var isSectionCheck = sectionCode is { Length: > 0 };
        // [fix(audit-2026-12-26)] + [fix(audit-2026-12-26-v2)] Частичный прогон (один раздел или отсутствие любого
        // из 3 обязательных контуров: fields/rules/xsd) не может перевести документ в Verified и открыть скачивание XML.
        var partialVerification = isSectionCheck
                                  || !request.Includes(DocumentContour.Fields)
                                  || !request.Includes(DocumentContour.Rules)
                                  || !request.Includes(DocumentContour.Xsd);
        var activeObjectKind = document.Object.ObjectKind;

        if (request.Includes(DocumentContour.Fields))
            issues.AddRange(DocumentCheckRules.Inspect(document.DataJson, schema, sectionCode, activeObjectKind, compiled));

        // Правила читают весь документ: условие правила может жить в другом разделе,
        // а замечания при проверке раздела остаются только по самому разделу.
        if (request.Includes(DocumentContour.Rules))
        {
            var dictionaryValues = await LoadDictionariesAsync(schema, cancellationToken);

            var rules = DocumentRuleSet.Inspect(context, schema, dictionaryValues, compiled);

            if (sectionCode is { Length: > 0 } rulesSection)
                rules = rules.Where(issue =>
                    string.Equals(issue.SectionCode, rulesSection, StringComparison.OrdinalIgnoreCase));

            issues.AddRange(rules);
        }

        if (issues.Exists(issue => issue.IsError))
            contours = contours.Where(contour => contour != DocumentContour.Xsd).ToArray();

        // [fix(audit-2026-12-26-v2)] Проверяем contours.Contains(Xsd), а не request.Includes(Xsd),
        // чтобы XSD реально пропускался, если контуры fields/rules уже нашли ошибки.
        if (contours.Contains(DocumentContour.Xsd) && !isSectionCheck)
        {
            var xml = new DocumentXmlValidator(schemaSets).Validate(document.DataJson, schema, activeObjectKind);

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
                xmlText: isSectionCheck ? null : lastXml,
                contours: contours);

            // Проверка раздела или неполного набора контуров (например только rules/fields без XSD)
            // не подтверждает весь документ: прежний успех теряет силу, иначе XML выгружался бы без полной проверки.
            if (partialVerification || string.IsNullOrWhiteSpace(lastXml))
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
    /// [fix(form-validation)] Загружает словари версии схемы по коду каждого справочника,
    /// объявленного полями каталога (а не только 7 захардкоженных KnownCodes),
    /// и возвращает словарь «код справочника → допустимые коды значений».
    /// </summary>
    private async Task<IReadOnlyDictionary<string, IReadOnlySet<string>>> LoadDictionariesAsync(
        SchemaVersion? schema,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase);
        if (schema is null)
            return result;

        // [fix(audit-2026-12-26-v2)] Загружаем все справочники версии схемы одним запросом вместо N+1 (30-50 SELECT на каждый /validate).
        if (dictionaryRepo is not null)
        {
            var batch = await dictionaryRepo.GetReferencesAsync(schema.Code, cancellationToken);
            foreach (var group in batch
                .Where(item => !string.IsNullOrWhiteSpace(item.ReferenceCode))
                .GroupBy(item => item.ReferenceCode!, StringComparer.OrdinalIgnoreCase))
            {
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in group)
                    set.Add(item.Code);
                if (set.Count > 0)
                    result[group.Key] = set;
            }
        }

        // Догружаем только отсутствующие в пакете справочники (например сервисные regions/oktmo или общие доменные).
        var codes = schema.Fields
            .Select(field => field.Dictionary?.Trim())
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => code!)
            .Concat(SchemaDictionaries.KnownCodes)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(code => !result.ContainsKey(code));

        foreach (var code in codes)
        {
            var loaded = await dictionaries.GetValuesAsync(code, schema.Code, cancellationToken);

            if (loaded.IsSuccess && loaded.Value.Items.Count > 0)
            {
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in loaded.Value.Items)
                    set.Add(item.Code);
                result[code] = set;
            }
        }

        return result;
    }
}

/// <summary>Контур полей: обязательность, формат, тип, диапазон и длина значения.</summary>
internal static class DocumentCheckRules
{
    /// <summary>Замечания по содержимому. Ошибки в списке не отменяют предупреждений.</summary>
    public static IReadOnlyCollection<DocumentCheckIssue> Inspect(
        string? dataJson,
        SchemaVersion? schema,
        string? only = null,
        ObjectKind? activeObjectKind = null,
        CompiledSchema? compiled = null)
    {
        var sections = DocumentFields.Sections(dataJson);
        var issues = new List<DocumentCheckIssue>();
        var catalogFields = 0;

        // Разделы берутся из манифеста версии: у второго вида документа они свои.
        foreach (var code in SchemaSections.Codes(schema))
        {
            // Проверка одного раздела: остальные не считаются, иначе счётчики врут.
            if (only is { Length: > 0 } && !string.Equals(code, only, StringComparison.OrdinalIgnoreCase))
                continue;

            var fields = SchemaFields.Of(schema, code);
            catalogFields += fields.Count;

            sections.TryGetValue(code, out var data);

            // Каталога нет: проверить нечего, но и молчать нельзя — иначе успешная
            // проверка у документа без единой проверенной строки выглядит как гарантия.
            if (fields.Count == 0)
            {
                issues.Add(SectionIssue(
                    DocumentIssueCodes.PartialCheck,
                    $"Каталог полей раздела «{code}» не загружен: раздел проверен только на заполненность.",
                    code));

                continue;
            }

            // [fix(form-validation)] Универсально фильтруем неактивные ветки одиночных xs:choice
            // (по CompiledSchema.ChoiceSpecs и ObjectKind), чтобы не проверять чужие варианты.
            var activeFields = fields
                .Where(field => !ObjectDescriptionScope.IsInactiveBranch(field, activeObjectKind, data, compiled, code))
                .ToArray();

            foreach (var field in activeFields)
                issues.AddRange(Check(data, code, field, compiled));

            // [fix(form-validation)] Проверяем частично заполненные опциональные композитные блоки
            // (Coordinates, PriceZone, ObjectPart, Resource, AdditionalTEI, ExplanatoryNoteEstimate и др.)
            // и обязательные поля в каждом элементе повторяющихся массивов.
            if (compiled is not null && data.ValueKind == JsonValueKind.Object)
                issues.AddRange(CheckCompositeAndRepeatableIntegrity(data, code, activeFields, compiled, activeObjectKind));
        }

        if (catalogFields == 0 && only is null)
            issues.Add(new DocumentCheckIssue(
                DocumentIssueSeverity.Warning,
                DocumentIssueCodes.PartialCheck,
                $"Для версии схемы {schema?.Code ?? "—"} не загружен каталог полей: проверены только разделы."));

        return issues;
    }

    /// <summary>Замечание по разделу целиком: о поле речи нет, адрес — код раздела.</summary>
    private static DocumentCheckIssue SectionIssue(string issueCode, string message, string sectionCode) =>
        DocumentSections.ParseCode(sectionCode) is { } section
            ? new DocumentCheckIssue(
                DocumentIssueSeverity.Warning,
                issueCode,
                message,
                section,
                sectionCode: sectionCode)
            : new DocumentCheckIssue(
                DocumentIssueSeverity.Warning,
                issueCode,
                message,
                sectionCode: sectionCode);

    private static IEnumerable<DocumentCheckIssue> Check(
        JsonElement? data,
        string code,
        SchemaField field,
        CompiledSchema? compiled)
    {
        var filled = DocumentFields.TryGetValues(data, code, field, out var values);

        if (!filled)
        {
            if (field.Required)
                yield return Issue(
                    DocumentIssueCodes.RequiredMissing,
                    $"Заполните поле «{field.Label}».",
                    code,
                    field);

            yield break;
        }

        // [fix(form-validation)] Границы координат (-90..90 / -180..180) проверяются всегда, даже на старых записях каталога.
        var (effectiveMin, effectiveMax) = EffectiveBounds(field);
        var pattern = field.XmlPath is { Length: > 0 } xp && compiled is not null && compiled.Patterns.TryGetValue(xp, out var p)
            ? p
            : null;

        foreach (var text in values)
        {
            if (field.Format is { Length: > 0 } format && !MatchesFormat(text, format))
            {
                yield return Issue(
                    DocumentIssueCodes.FormatInvalid,
                    $"Поле «{field.Label}» не соответствует формату «{format}».",
                    code,
                    field);

                continue;
            }

            if (ValueKinds.IsChecked(field.Kind) && !ValueKinds.Matches(text, field.Kind))
            {
                yield return Issue(
                    DocumentIssueCodes.KindInvalid,
                    $"Поле «{field.Label}» должно быть {ValueKinds.Expected(field.Kind)}.",
                    code,
                    field);

                continue;
            }

            if (field.Kind == FieldKind.Number
                && TryNumber(text, out var number)
                && ((effectiveMin is { } min && number < min) || (effectiveMax is { } max && number > max)))
            {
                yield return Issue(
                    DocumentIssueCodes.ValueOutOfRange,
                    $"Поле «{field.Label}» должно быть в диапазоне "
                    + $"{effectiveMin?.ToString(CultureInfo.InvariantCulture) ?? "—"}…{effectiveMax?.ToString(CultureInfo.InvariantCulture) ?? "—"}.",
                    code,
                    field);
            }

            if (field.MaxLength is { } limit && text.Length > limit)
            {
                yield return Issue(
                    DocumentIssueCodes.MaxLength,
                    $"Поле «{field.Label}» длиннее {limit} символов.",
                    code,
                    field);
            }

            if (pattern is { Length: > 0 }
                && !string.Equals(pattern, @"(\s*[^\s]\s*)+", StringComparison.Ordinal)
                && !MatchesXsdPattern(text, pattern))
            {
                yield return Issue(
                    DocumentIssueCodes.FormatInvalid,
                    $"Поле «{field.Label}» не соответствует шаблону схемы.",
                    code,
                    field);
            }
        }
    }

    private static IEnumerable<DocumentCheckIssue> CheckCompositeAndRepeatableIntegrity(
        JsonElement sectionData,
        string sectionCode,
        IReadOnlyList<SchemaField> activeFields,
        CompiledSchema compiled,
        ObjectKind? activeObjectKind)
    {
        var fieldByXmlPath = activeFields
            .Where(f => !string.IsNullOrWhiteSpace(f.XmlPath))
            .GroupBy(f => f.XmlPath!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var reportedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (parentXmlPath, reqChildNames) in compiled.RequiredChildren)
        {
            if (ObjectDescriptionScope.IsInactivePath(parentXmlPath, compiled, activeObjectKind, sectionData, sectionCode))
                continue;

            var containerDotPath = parentXmlPath.Trim('/').Replace('/', '.');
            var instances = DocumentFields.GetContainerInstances(sectionData, sectionCode, containerDotPath);
            if (instances.Count == 0)
                continue;

            var isMulti = instances.Count > 1;
            var isOptionalAncestor = IsUnderOptionalAncestor(parentXmlPath, compiled);

            for (var idx = 0; idx < instances.Count; idx++)
            {
                var inst = instances[idx];
                if (!DocumentFields.HasAnyScalarValue(inst))
                    continue;

                foreach (var childName in reqChildNames)
                {
                    var childXmlPath = $"{parentXmlPath}/{childName}";
                    var hasChild = DocumentFields.TryGetPropertyIgnoreCase(inst, childName, out var childNode)
                                   && DocumentFields.HasAnyScalarValue(childNode);
                    if (hasChild)
                        continue;

                    if (fieldByXmlPath.TryGetValue(childXmlPath, out var leafField))
                    {
                        // Если поле уже обязательно на уровне всего документа и это не второй+ элемент массива,
                        // ошибка RequiredMissing уже добавлена основным циклом Check.
                        if (leafField.Required && !isMulti && !isOptionalAncestor)
                            continue;

                        var dedupeKey = $"{leafField.FieldId}#{idx}";
                        if (!reportedKeys.Add(dedupeKey))
                            continue;

                        var suffix = isMulti ? $" (элемент #{idx + 1})" : string.Empty;
                        yield return Issue(
                            DocumentIssueCodes.RequiredMissing,
                            $"Заполните поле «{leafField.Label}»{suffix}.",
                            sectionCode,
                            leafField);
                    }
                    else
                    {
                        // Дочерний узел сам сложный и обязательный внутри заполненного опционального блока
                        // (например Address внутри ObjectPart или Legal внутри ExplanatoryNoteEstimate).
                        var childPrefix = childXmlPath + "/";
                        var firstDescendant = activeFields.FirstOrDefault(f =>
                            f.XmlPath is { Length: > 0 } xp
                            && xp.StartsWith(childPrefix, StringComparison.OrdinalIgnoreCase));

                        if (firstDescendant is null)
                            continue;

                        // Если это обязательный узел корня (не под опциональным родителем и не в массиве),
                        // его обязательные листовые поля уже проверены основным циклом Check.
                        if (!isOptionalAncestor && !isMulti)
                            continue;

                        var dedupeKey = $"{childXmlPath}#{idx}";
                        if (!reportedKeys.Add(dedupeKey))
                            continue;

                        var suffix = isMulti ? $" (элемент #{idx + 1})" : string.Empty;
                        yield return Issue(
                            DocumentIssueCodes.RequiredMissing,
                            $"Заполните обязательный блок «{childName}» (поле «{firstDescendant.Label}»){suffix}.",
                            sectionCode,
                            firstDescendant);
                    }
                }
            }
        }

        // [fix(versions-schema-xsd)] Проверяем обязательные xs:choice внутри заполненных контейнеров
        // (например DesignerNote с заполненным атрибутом @Title, но без SubTitle/Text/Table).
        foreach (var choiceSpec in compiled.ChoiceSpecs)
        {
            if (!choiceSpec.Required || choiceSpec.Branches.Count == 0)
                continue;

            if (ObjectDescriptionScope.IsInactivePath(choiceSpec.ParentPath, compiled, activeObjectKind, sectionData, sectionCode))
                continue;

            var containerDotPath = choiceSpec.ParentPath.Trim('/').Replace('/', '.');
            var instances = DocumentFields.GetContainerInstances(sectionData, sectionCode, containerDotPath);
            if (instances.Count == 0)
                continue;

            var prefix = choiceSpec.ParentPath + "/";
            var belongsToSection = activeFields.Any(f =>
                f.XmlPath is { Length: > 0 } xp
                && xp.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            if (!belongsToSection)
                continue;

            var isMulti = instances.Count > 1;
            var blockSegment = choiceSpec.ParentPath.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? choiceSpec.ParentPath;
            var branchLabels = string.Join(", ", choiceSpec.Branches
                .Select(b => string.IsNullOrWhiteSpace(b.Label) ? string.Join("/", b.Elements) : b.Label));

            for (var idx = 0; idx < instances.Count; idx++)
            {
                var inst = instances[idx];
                if (!DocumentFields.HasAnyScalarValue(inst))
                    continue;

                var anyBranchFilled = choiceSpec.Branches.Any(branch =>
                    branch.Elements.Any(el =>
                        DocumentFields.TryGetPropertyIgnoreCase(inst, el, out var childNode)
                        && DocumentFields.HasAnyScalarValue(childNode)));

                if (anyBranchFilled)
                    continue;

                var dedupeKey = $"choice:{choiceSpec.ParentPath}#{idx}";
                if (!reportedKeys.Add(dedupeKey))
                    continue;

                var suffix = isMulti ? $" (элемент #{idx + 1})" : string.Empty;
                yield return new DocumentCheckIssue(
                    DocumentIssueSeverity.Error,
                    DocumentIssueCodes.RequiredMissing,
                    $"Блок «{blockSegment}»{suffix}: заполните хотя бы один из вариантов ({branchLabels}) или очистите блок.",
                    DocumentSections.ParseCode(sectionCode),
                    field: null,
                    DocumentContour.Fields,
                    choiceSpec.ParentPath,
                    sectionCode);
            }
        }
    }

    private static bool IsUnderOptionalAncestor(string xmlPath, CompiledSchema compiled)
    {
        var segments = xmlPath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var current = string.Empty;
        foreach (var seg in segments)
        {
            current += "/" + seg;
            if (compiled.OptionalPaths.Contains(current))
                return true;
        }
        return false;
    }

    private static (decimal? Min, decimal? Max) EffectiveBounds(SchemaField field)
    {
        var min = field.Min;
        var max = field.Max;
        var canonical = DocumentFields.CanonicalFieldId(field);
        var leaf = canonical.Contains('.') ? canonical[(canonical.LastIndexOf('.') + 1)..] : canonical;
        switch (leaf.ToLowerInvariant())
        {
            case "latitude":
                min ??= -90m;
                max ??= 90m;
                break;
            case "longitude":
                min ??= -180m;
                max ??= 180m;
                break;
            case "sourceratio":
                min ??= 0m;
                max ??= 100m;
                break;
            case "month":
                min ??= 1m;
                max ??= 12m;
                break;
            case "day":
                min ??= 1m;
                max ??= 31m;
                break;
            case "year":
                min ??= 1900m;
                max ??= 2100m;
                break;
        }
        return (min, max);
    }

    private static bool MatchesXsdPattern(string value, string xsdPattern)
    {
        try
        {
            return Regex.IsMatch(value, $"^(?:{xsdPattern})$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
        }
        catch (RegexParseException)
        {
            return true;
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    private static bool TryNumber(string value, out decimal number) =>
        decimal.TryParse(
            value.Replace(" ", string.Empty).Replace("\u00A0", string.Empty).Replace(',', '.'),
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
            "email" => IsValidEmail(value),
            // [fix(audit-2026-12-26-v2)] Единый строгий парсер дат (ISO / ДД.ММ.ГГГГ) согласован с ValueKinds и DocumentXmlBuilder.
            "date" or "datetime" => ValueKinds.Matches(value, FieldKind.Date),
            _ => true,
        };

    private static bool IsValidEmail(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length < 5 || trimmed.Any(char.IsWhiteSpace))
            return false;

        var at = trimmed.IndexOf('@');
        if (at <= 0 || at != trimmed.LastIndexOf('@') || at == trimmed.Length - 1)
            return false;

        var domain = trimmed[(at + 1)..];
        var dot = domain.LastIndexOf('.');
        return dot > 0 && dot < domain.Length - 1;
    }

    private static string Normalize(string value) =>
        value.Trim().ToLowerInvariant().Replace("_", string.Empty).Replace("-", string.Empty);

    private static DocumentCheckIssue Issue(
        string code,
        string message,
        string sectionCode,
        SchemaField field) =>
        new(
            DocumentIssueSeverity.Error,
            code,
            message,
            DocumentSections.ParseCode(sectionCode),
            field.FieldId,
            DocumentContour.Fields,
            field.XmlPath,
            sectionCode);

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
                // Код раздела из манифеста; у разделов ПЗ он совпадает с перечислением.
                issue.SectionCode
                    ?? (issue.Section is { } section ? DocumentSections.ToCode(section) : string.Empty),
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
