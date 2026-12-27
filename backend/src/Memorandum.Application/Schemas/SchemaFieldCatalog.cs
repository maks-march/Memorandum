using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Schema;
using Memorandum.Domain.Common;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Schemas;

/// <summary>Итог разбора структуры схемы: каталог полей, разделы и словари.</summary>
/// <param name="Fields">Поля в порядке объявления: он же порядок формы.</param>
/// <param name="Sections">Разделы формы: ветви структуры и их подписи.</param>
/// <param name="Dictionaries">Значения справочников из <c>xs:enumeration</c>.</param>
/// <param name="Warnings">Что не сохранено и почему: форма при этом рабочая.</param>
internal sealed record SchemaCatalogResult(
    IReadOnlyList<SchemaField> Fields,
    IReadOnlyList<SchemaSection> Sections,
    IReadOnlyList<SchemaDictionaryValue> Dictionaries,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Каталог полей по структуре XSD: путь в XML, тип, обязательность, предел длины
/// и подпись из <c>xs:documentation</c>.
/// </summary>
/// <remarks>
/// Единственный источник шаблона — схема: манифеста нет. Элемент схемы даёт поле,
/// его вложенность — раздел формы, <c>minOccurs</c> — обязательность,
/// <c>xs:maxLength</c> — предел длины, <c>xs:enumeration</c> — справочник.
/// Сложные элементы с потомками полем не становятся: их показывают дочерние поля,
/// поэтому в каталоге остаются только значения, которые можно заполнить.
/// </remarks>
internal static class SchemaFieldCatalog
{
    /// <summary>
    /// [fix(form-validation)] Предел строки, после которого поле показывается многострочным:
    /// поднят до 501, чтобы поля string500 (Country «Страна», DocumentName и др.) оставались однострочными.
    /// </summary>
    private const int TextLength = 501;

    /// <summary>Заголовок раздела, если в схеме нет <c>xs:documentation</c>.</summary>
    private const string DefaultSectionTitle = "Данные документа";

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Транслитерация кириллицы для кодов разделов и справочников.</summary>
    private static readonly IReadOnlyDictionary<char, string> Transliteration = new Dictionary<char, string>
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e",
        ['ё'] = "e", ['ж'] = "zh", ['з'] = "z", ['и'] = "i", ['й'] = "y", ['к'] = "k",
        ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r",
        ['с'] = "s", ['т'] = "t", ['у'] = "u", ['ф'] = "f", ['х'] = "h", ['ц'] = "ts",
        ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sch", ['ъ'] = "", ['ы'] = "y", ['ь'] = "",
        ['э'] = "e", ['ю'] = "yu", ['я'] = "ya",
    };

    /// <summary>
    /// Собирает каталог по объявлениям схемы. <paramref name="rootSection"/> — имя
    /// корневого элемента формы: прочие объявления верхнего уровня пропускаются.
    /// </summary>
    public static SchemaCatalogResult Read(XmlSchema schema, string? rootSection)
    {
        ArgumentNullException.ThrowIfNull(schema);

        var builder = new Builder();

        var roots = Roots(schema, rootSection, builder);

        if (roots.Count == 0)
        {
            builder.Warn("В схеме нет объявленных элементов: заполнять нечего.");
            return builder.Build();
        }

        // [fix(form-validation)] Пропускаем глобальные переиспользуемые xs:attribute (например ElectronicBudgetObjectCode),
        // если они уже используются через ref внутри сложных типов схемы — иначе создаётся дублирующее корневое поле.
        var referencedGlobalAttributes = CollectReferencedAttributes(schema);
        foreach (var attribute in schema.Items.OfType<XmlSchemaAttribute>())
        {
            var attrName = NameOf(attribute);
            if (attrName.Length == 0 || referencedGlobalAttributes.Contains(attrName))
                continue;

            builder.Field(
                attribute,
                $"@{attrName}",
                string.Empty,
                [$"@{attrName}"],
                builder.Section,
                required: attribute.Use == XmlSchemaUse.Required);
        }

        foreach (var root in roots)
        {
            var name = NameOf(root);

            if (name.Length == 0)
                continue;

            // Корень — не поле, а раздел формы: его подпись задаёт заголовок раздела.
            builder.BeginSection(builder.SectionCode(name), Label(root), name);
            builder.Walk(root, string.Empty, string.Empty, [], builder.Section, depth: 0, required: true);
        }

        return builder.Build();
    }

    /// <summary>
    /// Корневые объявления: указанный в форме элемент, иначе все элементы верхнего
    /// уровня. Неизвестное имя — замечание и весь набор: лучше показать весь каталог.
    /// </summary>
    private static IReadOnlyList<XmlSchemaElement> Roots(XmlSchema schema, string? rootSection, Builder builder)
    {
        var elements = schema.Items.OfType<XmlSchemaElement>().ToArray();

        if (string.IsNullOrWhiteSpace(rootSection))
            return elements;

        var name = rootSection.Trim();

        var matched = elements
            .Where(element => string.Equals(NameOf(element), name, StringComparison.OrdinalIgnoreCase)
                              || string.Equals(Label(element), name, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (matched.Length > 0)
            return matched;

        builder.Warn($"В схеме нет элемента «{name}»: взят весь каталог верхнего уровня.");
        return elements;
    }

    /// <summary>Сборщик каталога: держит пределы, уникальность ключей и замечания.</summary>
    private sealed class Builder
    {
        private readonly List<SchemaField> _fields = [];
        private readonly List<SchemaSection> _sections = [];
        private readonly List<SchemaDictionaryValue> _dictionaries = [];
        private readonly List<string> _warnings = [];
        private readonly HashSet<string> _fieldIds = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _sectionCodes = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _dictionaryCodes = new(StringComparer.OrdinalIgnoreCase);
        // [fix(form-validation)] Храним наборы значений зарегистрированных справочников, чтобы
        // одноимённые анонимные xs:simpleType (например Meta/File/Type=['ПЗ'] и Legal/Main/Type=['ГСН',...]) не перезатирали друг друга.
        private readonly Dictionary<string, string[]> _dictionaryValueSets = new(StringComparer.OrdinalIgnoreCase);
        // [fix(audit-2026-12-26-v2)] Защита от циклических XSD-типов (экспоненциального CPU DoS) в Walk.
        private readonly HashSet<XmlSchemaType> _activeTypes = [];

        private bool _limitReported;

        /// <summary>Текущий раздел: ветвь верхнего уровня, внутри которой идёт обход.</summary>
        public string Section { get; private set; } = Slug(DefaultSectionTitle);

        public void BeginSection(string code, string? title, string elementName)
        {
            Section = code;

            if (_sectionCodes.Add(code))
                _sections.Add(SchemaSection.Define(
                    code,
                    NormalizeSectionTitle(title, elementName),
                    _sections.Count + 1));
        }

        /// <summary>Код раздела из имени: латиница, иначе номер — код обязан быть латинским.</summary>
        public string SectionCode(string name)
        {
            var slug = Slug(name);

            return slug.Length > 0
                ? slug
                : $"section-{_sections.Count + _dictionaryCodes.Count + 1}";
        }

        public void Warn(string message)
        {
            // Замечаний в ответе немного: администратор читает их глазами.
            if (_warnings.Count < 100)
                _warnings.Add(message);
        }

        /// <summary>Обход элемента: сложный элемент раскрывается, простой становится полем.</summary>
        public void Walk(
            XmlSchemaElement element,
            string parentPath,
            string parentFieldId,
            IReadOnlyList<string> names,
            string section,
            int depth,
            bool required)
        {
            var name = NameOf(element);

            if (name.Length == 0)
                return;

            // [fix(audit-2026-12-26-v2)] Ранний выход при достижении лимита полей, чтобы не тратить CPU впустую.
            if (_fields.Count >= SchemaPackage.MaxFields)
            {
                if (!_limitReported)
                {
                    Warn($"Полей больше {SchemaPackage.MaxFields}: остальные не сохранены, каталог обрезан.");
                    _limitReported = true;
                }
                return;
            }

            var path = $"{parentPath}/{name}";
            var fieldId = Join(parentFieldId, name);

            if (depth > SchemaPackage.MaxDepth)
            {
                Warn($"Ветвь «{Trim(path)}» глубже {SchemaPackage.MaxDepth} уровней — поля не сохранены.");
                return;
            }

            if (path.Length > SchemaPackage.MaxPathLength)
            {
                Warn($"Путь «{Trim(path)}» длиннее {SchemaPackage.MaxPathLength} символов — поле не сохранено.");
                return;
            }

            var type = element.ElementSchemaType;
            var isRequired = required && element.MinOccurs != 0;

            if (type is XmlSchemaComplexType complex && HasFields(complex))
            {
                // [fix(audit-2026-12-26-v2)] Прерываем рекурсию при повторном входе в тот же сложный XSD-тип в текущем стеке.
                if (!_activeTypes.Add(complex))
                    return;

                try
                {
                    // Сложный элемент — не поле: значения несут его потомки и атрибуты.
                    var children = new List<string>(names) { name };

                    // [fix(form-validation)] Для mixed="true" (tTextBlockWithLinks, tCell) и simpleContent с атрибутами (tSRO)
                    // добавляем текстовое поле содержимого элемента (#text), иначе в форме некуда ввести текст абзаца/ячейки.
                    if (complex.IsMixed || complex.ContentType == XmlSchemaContentType.TextOnly)
                    {
                        MixedTextField(
                            element,
                            complex,
                            $"{path}/#text",
                            fieldId,
                            [.. children, "#text"],
                            section,
                            required: false);
                    }

                    foreach (var attribute in complex.AttributeUses.Values.OfType<XmlSchemaAttribute>())
                    {
                        // [fix(form-validation)] Используем NameOf(attribute): у ref-атрибутов attribute.Name == null, имя живёт в QualifiedName.Name.
                        var attrName = NameOf(attribute);
                        if (attrName.Length == 0)
                            continue;

                        Field(
                            attribute,
                            $"{path}/@{attrName}",
                            fieldId,
                            [.. children, $"@{attrName}"],
                            section,
                            isRequired && attribute.Use == XmlSchemaUse.Required);
                    }

                    // [fix(form-validation)] Универсальная обработка xs:choice без хардкода имён элементов:
                    // в повторяющемся xs:choice (maxOccurs > 1, например FinanceSource/DesignerNote) ветки не могут быть
                    // все одновременно обязательными; в одиночном xs:choice обязательность сохраняется внутри каждой ветки,
                    // а на уровне проверки/сборки неактивные ветки отфильтровываются обобщённым SchemaChoiceResolver.
                    foreach (var (child, inRepeatableChoice) in ChildrenWithChoice(complex))
                        Walk(child, path, fieldId, children, section, depth + 1, inRepeatableChoice ? false : isRequired);
                }
                finally
                {
                    _activeTypes.Remove(complex);
                }

                return;
            }

            Field(element, path, parentFieldId, [.. names, name], section, isRequired);
        }

        /// <summary>
        /// Поле каталога по объявлению элемента или атрибута: путь, подпись, тип
        /// и правила значения берутся из схемы.
        /// </summary>
        public void Field(
            XmlSchemaAnnotated annotated,
            string path,
            string parentFieldId,
            IReadOnlyList<string> names,
            string section,
            bool required)
        {
            if (path.Length > SchemaPackage.MaxPathLength)
            {
                Warn($"Путь «{Trim(path)}» длиннее {SchemaPackage.MaxPathLength} символов — поле не сохранено.");
                return;
            }

            if (_fields.Count >= SchemaPackage.MaxFields)
            {
                if (!_limitReported)
                {
                    Warn($"Полей больше {SchemaPackage.MaxFields}: остальные не сохранены, каталог обрезан.");
                    _limitReported = true;
                }

                return;
            }

            var name = NameOf(annotated);
            var type = TypeOf(annotated);
            var values = Values(type);
            var limit = Limit(type);
            var label = Trim(Label(annotated) ?? Humanize(name));

            var dictionary = values.Count > 0
                ? Dictionary(type, name.Length > 0 ? name : Trim(path), values)
                : null;

            var fieldId = Unique(string.Join('.', names));
            // [fix(form-validation)] Номер версии схемы (Meta/File/Version с default="4.01") — текстовое поле, а не числовой счётчик.
            var kind = IsSchemaVersionField(annotated, name, label)
                ? FieldKind.String
                : KindOf(type, values.Count > 0, limit);
            var min = Bound(type, inclusive: true) ?? DefaultMinFor(name);
            var max = Bound(type, inclusive: false) ?? DefaultMaxFor(name);
            var hint = BuildHint(type, name);

            try
            {
                _fields.Add(SchemaField.Define(
                    fieldId,
                    section,
                    label,
                    kind,
                    required,
                    _fields.Count + 1,
                    dictionary: dictionary,
                    format: FormatOf(type, name),
                    hint: hint is { Length: > 0 } ? Trim(hint, SchemaField.HintMaxLength) : null,
                    // [fix(form-validation)] Усекаем Group строго до GroupMaxLength (100), а не LabelMaxLength (300),
                    // иначе глубокие поля (ObjectPart/TechnicalEconomicIndicators, ForeignOrganization/Address) молча отбрасывались DomainException.
                    group: parentFieldId.Length > 0 ? Trim(parentFieldId, SchemaField.GroupMaxLength) : null,
                    xmlPath: path,
                    min: min,
                    max: max,
                    maxLength: limit));
            }
            catch (DomainException exception)
            {
                Warn($"Поле «{Trim(path)}» не сохранено: {exception.Message}");
            }
        }

        /// <summary>
        /// [fix(form-validation)] Текстовое содержимое mixed="true" или simpleContent-элемента (#text).
        /// </summary>
        public void MixedTextField(
            XmlSchemaElement element,
            XmlSchemaComplexType complex,
            string path,
            string parentFieldId,
            IReadOnlyList<string> names,
            string section,
            bool required)
        {
            if (path.Length > SchemaPackage.MaxPathLength)
                return;

            if (_fields.Count >= SchemaPackage.MaxFields)
                return;

            var name = NameOf(element);
            var baseType = complex.BaseXmlSchemaType;
            // [fix(audit-2026-12-26-v2)] Читаем перечисления и числовые границы базового типа simpleContent.
            var values = complex.IsMixed ? [] : Values(baseType);
            var dictionary = values.Count > 0
                ? Dictionary(baseType, name.Length > 0 ? name : Trim(path), values)
                : null;
            var limit = Limit(baseType);
            var label = Trim(Label(element) ?? Humanize(name));
            var fieldId = Unique(string.Join('.', names));
            var kind = complex.IsMixed
                ? FieldKind.Text
                : KindOf(baseType, isReference: values.Count > 0, limit);
            var min = complex.IsMixed ? null : Bound(baseType, inclusive: true) ?? DefaultMinFor(name);
            var max = complex.IsMixed ? null : Bound(baseType, inclusive: false) ?? DefaultMaxFor(name);
            var hint = BuildHint(baseType, name);

            try
            {
                _fields.Add(SchemaField.Define(
                    fieldId,
                    section,
                    label,
                    kind,
                    required,
                    _fields.Count + 1,
                    dictionary: dictionary,
                    format: FormatOf(baseType, name),
                    hint: hint is { Length: > 0 } ? Trim(hint, SchemaField.HintMaxLength) : null,
                    group: parentFieldId.Length > 0 ? Trim(parentFieldId, SchemaField.GroupMaxLength) : null,
                    xmlPath: path,
                    min: min,
                    max: max,
                    maxLength: limit));
            }
            catch (DomainException exception)
            {
                Warn($"Поле «{Trim(path)}» не сохранено: {exception.Message}");
            }
        }

        public SchemaCatalogResult Build()
        {
            // Раздел без полей форме не нужен: он пуст и только занимает место.
            var used = _sections
                .Where(section => _fields.Any(field =>
                    string.Equals(field.Section, section.Code, StringComparison.OrdinalIgnoreCase)))
                .ToArray();

            var sections = used.Length > 0
                ? used
                : _fields
                    .Select(field => field.Section)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select((code, index) => SchemaSection.Define(code, Humanize(code), index + 1))
                    .ToArray();

            return new SchemaCatalogResult(_fields, sections, _dictionaries, _warnings);
        }

        /// <summary>
        /// Код справочника для перечисления: одно перечисление — один справочник,
        /// повторное поле с тем же набором значений ссылается на него же; при коллизии
        /// одноимённых анонимных типов выдаётся отдельный суффикс.
        /// </summary>
        private string Dictionary(object? type, string name, IReadOnlyList<(string Value, string Label)> values)
        {
            var baseCode = Slug(
                type is XmlSchemaSimpleType { QualifiedName.Name.Length: > 0 } simple
                    ? simple.QualifiedName.Name
                    : name);

            if (baseCode.Length == 0)
                baseCode = $"values-{_dictionaryCodes.Count + 1}";

            var valueSet = values.Select(v => v.Value).ToArray();

            // [fix(form-validation)] Переиспользуем код только если набор значений совпадает; иначе выделяем уникальный код.
            var code = baseCode;
            var suffix = 2;
            while (_dictionaryValueSets.TryGetValue(code, out var existingSet)
                   && !existingSet.SequenceEqual(valueSet, StringComparer.Ordinal))
            {
                var tag = $"-{suffix++}";
                code = baseCode.Length + tag.Length <= SchemaField.DictionaryMaxLength
                    ? baseCode + tag
                    : baseCode[..(SchemaField.DictionaryMaxLength - tag.Length)] + tag;
            }

            if (_dictionaryCodes.Add(code))
            {
                _dictionaryValueSets[code] = valueSet;
                var title = Documentation(type as XmlSchemaAnnotated) ?? Humanize(code);

                for (var index = 0; index < values.Count; index++)
                    _dictionaries.Add(new SchemaDictionaryValue(code, title, values[index].Value, values[index].Label, index + 1));
            }

            return code;
        }

        /// <summary>
        /// Идентификатор поля: уникален и не длиннее колонки. Хвост пути заменяется
        /// суффиксом <c>~N</c>, чтобы одинаковые хвосты не совпали молча.
        /// </summary>
        private string Unique(string fieldId)
        {
            var value = fieldId.Length <= SchemaField.FieldIdMaxLength
                ? fieldId
                : $"{fieldId[..(SchemaField.FieldIdMaxLength - 5)]}~{fieldId.Length}";

            var candidate = value;
            var attempt = 1;

            while (!_fieldIds.Add(candidate))
            {
                attempt++;

                var suffix = $"~{attempt}";
                candidate = value.Length + suffix.Length <= SchemaField.FieldIdMaxLength
                    ? value + suffix
                    : value[..(SchemaField.FieldIdMaxLength - suffix.Length)] + suffix;
            }

            return candidate;
        }
    }

    /// <summary>Потомки сложного типа с признаком вхождения в повторяющийся многовариантный xs:choice (maxOccurs &gt; 1).</summary>
    private static IEnumerable<(XmlSchemaElement Element, bool InRepeatableChoice)> ChildrenWithChoice(XmlSchemaComplexType type) =>
        type.ContentTypeParticle is null
            ? Enumerable.Empty<(XmlSchemaElement, bool)>()
            : ElementsWithChoice(type.ContentTypeParticle, inRepeatableChoice: false);

    private static IEnumerable<(XmlSchemaElement Element, bool InRepeatableChoice)> ElementsWithChoice(
        XmlSchemaParticle particle,
        bool inRepeatableChoice)
    {
        switch (particle)
        {
            case XmlSchemaElement element:
                yield return (element, inRepeatableChoice);
                break;

            case XmlSchemaChoice choice:
            {
                var repeatable = choice.Items.Count > 1
                    && (choice.MaxOccurs > 1
                        || string.Equals(choice.MaxOccursString, "unbounded", StringComparison.OrdinalIgnoreCase));
                foreach (var item in choice.Items.OfType<XmlSchemaParticle>())
                {
                    foreach (var pair in ElementsWithChoice(item, inRepeatableChoice || repeatable))
                        yield return pair;
                }
                break;
            }

            case XmlSchemaGroupBase group:
                foreach (var item in group.Items.OfType<XmlSchemaParticle>())
                {
                    foreach (var pair in ElementsWithChoice(item, inRepeatableChoice))
                        yield return pair;
                }
                break;

            // [fix(audit-2026-12-26-v2)] Поддержка <xs:group ref="..."/> в каталоге формы.
            case XmlSchemaGroupRef { Particle: { } inner }:
                foreach (var pair in ElementsWithChoice(inner, inRepeatableChoice))
                    yield return pair;
                break;
        }
    }

    private static HashSet<string> CollectReferencedAttributes(XmlSchema schema)
    {
        var refs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<XmlSchemaComplexType>();

        void ScanComplex(XmlSchemaComplexType? complex)
        {
            if (complex is null || !visited.Add(complex))
                return;

            foreach (var attr in complex.AttributeUses.Values.OfType<XmlSchemaAttribute>())
            {
                var attrName = NameOf(attr);
                if (attrName.Length > 0)
                    refs.Add(attrName);
            }

            foreach (var child in Children(complex))
                ScanComplex(child.ElementSchemaType as XmlSchemaComplexType);
        }

        foreach (var root in schema.Items.OfType<XmlSchemaElement>())
            ScanComplex(root.ElementSchemaType as XmlSchemaComplexType);

        foreach (var ct in schema.Items.OfType<XmlSchemaComplexType>())
            ScanComplex(ct);

        return refs;
    }

    private static bool IsSchemaVersionField(XmlSchemaAnnotated annotated, string name, string label) =>
        string.Equals(name, "Version", StringComparison.OrdinalIgnoreCase)
        && ((annotated is XmlSchemaElement element && !string.IsNullOrWhiteSpace(element.DefaultValue))
            || label.Contains("версии схемы", StringComparison.OrdinalIgnoreCase));

    // [fix(form-validation)] Дефолтные диапазоны по спецификации Минстроя (координаты, доля финансирования %, дата TDate).
    private static decimal? DefaultMinFor(string name) => name.ToLowerInvariant() switch
    {
        "latitude" => -90m,
        "longitude" => -180m,
        "sourceratio" => 0m,
        "month" => 1m,
        "day" => 1m,
        "year" => 1900m,
        _ => null,
    };

    private static decimal? DefaultMaxFor(string name) => name.ToLowerInvariant() switch
    {
        "latitude" => 90m,
        "longitude" => 180m,
        "sourceratio" => 100m,
        "month" => 12m,
        "day" => 31m,
        "year" => 2100m,
        _ => null,
    };

    private static string? BuildHint(XmlSchemaType? type, string name)
    {
        var baseHint = Description(type);
        var typeName = type?.QualifiedName.Name ?? string.Empty;

        if (string.Equals(typeName, "tRegionsRF", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(baseHint)
                ? "Код субъекта РФ — 2 цифры (например, 66 или 77)"
                : $"{baseHint} (2 цифры, например 66 или 77)";

        if (string.Equals(typeName, "tGUID", StringComparison.OrdinalIgnoreCase))
            return "UUID в формате xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx";

        if (string.Equals(typeName, "tFunctionsClass", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(baseHint)
                ? "Код классификатора (например, 01.01.001)"
                : $"{baseHint} (формат 01.01.001)";

        if (string.Equals(typeName, "tElectronicBudgetObjectCode", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(baseHint)
                ? "18 цифр (код объекта в системе «Электронный бюджет»)"
                : $"{baseHint} (18 цифр)";

        if (string.Equals(typeName, "tOrgINN", StringComparison.OrdinalIgnoreCase))
            return "10 цифр (ИНН организации)";

        if (string.Equals(typeName, "tOrgKPP", StringComparison.OrdinalIgnoreCase))
            return "9 цифр (КПП организации)";

        if (string.Equals(name, "FileChecksum", StringComparison.OrdinalIgnoreCase))
            return "Контрольная сумма файла — 32 hex-символа (MD5)";

        if (string.Equals(name, "SourceRatio", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(baseHint)
                ? "Доля финансирования в процентах (от 0 до 100)"
                : $"{baseHint} (от 0 до 100%)";

        return baseHint;
    }

    /// <summary>Потомки сложного типа: элементы групп, в том числе вложенных.</summary>
    private static IEnumerable<XmlSchemaElement> Children(XmlSchemaComplexType type) =>
        type.ContentTypeParticle is null
            ? Enumerable.Empty<XmlSchemaElement>()
            : Elements(type.ContentTypeParticle);

    private static IEnumerable<XmlSchemaElement> Elements(XmlSchemaParticle particle)
    {
        switch (particle)
        {
            case XmlSchemaElement element:
                yield return element;
                break;

            case XmlSchemaGroupBase group:
                foreach (var item in group.Items.OfType<XmlSchemaParticle>())
                {
                    foreach (var element in Elements(item))
                        yield return element;
                }

                break;

            case XmlSchemaGroupRef { Particle: { } inner }:
                foreach (var element in Elements(inner))
                    yield return element;
                break;
        }
    }

    /// <summary>У сложного типа есть что показывать в форме: потомки или атрибуты.</summary>
    private static bool HasFields(XmlSchemaComplexType type) =>
        type.AttributeUses.Count > 0 || type.ContentTypeParticle is not null && Elements(type.ContentTypeParticle).Any();

    private static string NameOf(XmlSchemaAnnotated annotated) => annotated switch
    {
        XmlSchemaElement element => NonEmpty(element.QualifiedName.Name, element.Name),
        XmlSchemaAttribute attribute => NonEmpty(attribute.QualifiedName.Name, attribute.Name),
        _ => string.Empty,
    };

    private static string NonEmpty(string? qualified, string? name) =>
        !string.IsNullOrEmpty(qualified) ? qualified : name ?? string.Empty;

    private static XmlSchemaType? TypeOf(XmlSchemaAnnotated annotated) => annotated switch
    {
        XmlSchemaElement element => element.ElementSchemaType,
        XmlSchemaAttribute attribute => attribute.AttributeSchemaType,
        _ => null,
    };

    /// <summary>
    /// Заголовок корневого раздела: длинное описание заменяется первым предложением;
    /// если оно не подходит для подписи, используется короткое имя элемента.
    /// </summary>
    private static string NormalizeSectionTitle(string? documentation, string elementName)
    {
        var normalized = string.IsNullOrWhiteSpace(documentation)
            ? null
            : Whitespace.Replace(documentation, " ").Trim();

        if (!string.IsNullOrEmpty(normalized) && normalized.Length <= SchemaSection.TitleMaxLength)
            return normalized;

        if (!string.IsNullOrEmpty(normalized))
        {
            var end = normalized.IndexOfAny(['.', '!', '?', '…']);
            var sentence = end >= 0 ? normalized[..(end + 1)].Trim() : normalized;

            if (sentence.Length > 0 && sentence.Length <= SchemaSection.TitleMaxLength)
                return sentence;
        }

        var humanizedName = Humanize(elementName);
        var fallback = $"Корневой элемент {humanizedName}.";

        if (fallback.Length > SchemaSection.TitleMaxLength)
            fallback = fallback[..SchemaSection.TitleMaxLength].TrimEnd();

        return string.IsNullOrWhiteSpace(fallback)
            ? "Корневой элемент схемы."
            : fallback;
    }

    /// <summary>Подпись из <c>xs:documentation</c>: у элемента своя, иначе — у типа.</summary>
    private static string? Label(XmlSchemaAnnotated annotated) =>
        Documentation(annotated) ?? Documentation(TypeOf(annotated) as XmlSchemaAnnotated);

    /// <summary>Описание типа: подсказка под полем, если у элемента своей подписи нет.</summary>
    private static string? Description(XmlSchemaType? type) =>
        type is XmlSchemaAnnotated annotated ? Documentation(annotated) : null;

    /// <summary>Текст пояснения: первая непустая <c>xs:documentation</c> объявления.</summary>
    private static string? Documentation(XmlSchemaAnnotated? annotated)
    {
        if (annotated?.Annotation is not { } annotation)
            return null;

        foreach (var documentation in annotation.Items.OfType<XmlSchemaDocumentation>())
        {
            var text = Whitespace.Replace(
                string.Concat((documentation.Markup ?? []).Select(node => node!.InnerText)),
                " ").Trim();

            if (text.Length > 0)
                return text;
        }

        return null;
    }

    /// <summary>Значения перечисления: ближайшее <c>xs:restriction</c> по цепочке типов.</summary>
    private static IReadOnlyList<(string Value, string Label)> Values(XmlSchemaType? type)
    {
        var result = new List<(string, string)>();

        foreach (var restriction in Restrictions(type))
        {
            foreach (var facet in restriction.Facets.OfType<XmlSchemaEnumerationFacet>())
            {
                var value = facet.Value?.Trim();

                if (string.IsNullOrEmpty(value)
                    || result.Exists(item => string.Equals(item.Item1, value, StringComparison.Ordinal)))
                    continue;

                result.Add((value, Documentation(facet) ?? value));
            }

            // Перечисление берётся ближайшее: базовое описывает другой набор значений.
            if (result.Count > 0)
                break;
        }

        return result;
    }

    /// <summary>Ближайший предел длины: <c>xs:maxLength</c> или <c>xs:length</c>.</summary>
    private static int? Limit(XmlSchemaType? type)
    {
        foreach (var restriction in Restrictions(type))
        {
            var value = restriction.Facets.OfType<XmlSchemaLengthFacet>().Select(facet => facet.Value).FirstOrDefault()
                        ?? restriction.Facets.OfType<XmlSchemaMaxLengthFacet>().Select(facet => facet.Value).FirstOrDefault();

            if (value is not null && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var limit) && limit > 0)
                return limit;
        }

        return null;
    }

    /// <summary>Граница числа: <c>xs:minInclusive</c>/<c>xs:maxInclusive</c> по цепочке и встроенные XSD-границы.</summary>
    private static decimal? Bound(XmlSchemaType? type, bool inclusive)
    {
        foreach (var restriction in Restrictions(type))
        {
            var value = inclusive
                ? restriction.Facets.OfType<XmlSchemaMinInclusiveFacet>().Select(facet => facet.Value).FirstOrDefault()
                : restriction.Facets.OfType<XmlSchemaMaxInclusiveFacet>().Select(facet => facet.Value).FirstOrDefault();

            if (value is not null
                && decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var bound))
                return bound;
        }

        // [fix(form-validation)] Встроенные нижние границы XSD-типов (positiveInteger >= 1, unsigned* >= 0).
        if (inclusive)
        {
            return BuiltIn(type).ToLowerInvariant() switch
            {
                "positiveinteger" => 1m,
                "nonnegativeinteger" or "unsignedlong" or "unsignedint" or "unsignedshort" or "unsignedbyte" => 0m,
                _ => null,
            };
        }

        return null;
    }

    /// <summary>Ограничения типов в порядке цепочки: от ближайшего к базовому.</summary>
    private static IEnumerable<XmlSchemaSimpleTypeRestriction> Restrictions(XmlSchemaType? type)
    {
        var seen = new HashSet<XmlSchemaType>();
        var current = type as XmlSchemaSimpleType;

        while (current is not null && seen.Add(current))
        {
            if (current.Content is not XmlSchemaSimpleTypeRestriction restriction)
                yield break;

            yield return restriction;

            // [fix(form-validation)] Идём по скомпилированной цепочке BaseXmlSchemaType (не обрывая на именованном типе схемы,
            // например TerritorySign -> string200), чтобы унаследовать maxLength и числовые границы.
            var next = current.BaseXmlSchemaType as XmlSchemaSimpleType;
            current = next is not null && next.QualifiedName.Namespace != XmlSchema.Namespace
                ? next
                : restriction.BaseType as XmlSchemaSimpleType;
        }
    }

    /// <summary>Встроенный тип схемы: <c>string</c>, <c>date</c>, <c>decimal</c>.</summary>
    private static string BuiltIn(XmlSchemaType? type)
    {
        var seen = new HashSet<XmlSchemaType>();
        var current = type;

        while (current is not null && seen.Add(current))
        {
            // Встроенный тип схемы — это и есть ответ: имени у него нет, есть пространство имён.
            if (current.QualifiedName.Namespace == XmlSchema.Namespace)
                return current.QualifiedName.Name;

            if (current is XmlSchemaComplexType complex)
                current = complex.ContentType == XmlSchemaContentType.TextOnly ? complex.BaseXmlSchemaType : null;
            else if (current is XmlSchemaSimpleType simple)
            {
                if (simple.Content is XmlSchemaSimpleTypeRestriction restriction)
                {
                    // [fix(audit-2026-12-26-v2)] Возвращаем BaseTypeName только для встроенных XSD-типов (XmlSchema.Namespace);
                    // для пользовательских цепочек ограничений (tDerivedDec -> tBaseDec -> xs:decimal) спускаемся глубже.
                    if (restriction.BaseTypeName.Namespace == XmlSchema.Namespace
                        && restriction.BaseTypeName.Name is { Length: > 0 } name)
                        return name;

                    current = simple.BaseXmlSchemaType ?? restriction.BaseType;
                }
                else
                    current = null;
            }
            else
                current = null;
        }

        return string.Empty;
    }

    /// <summary>Виджет поля: от типа значения и объявленных правил.</summary>
    private static FieldKind KindOf(XmlSchemaType? type, bool isReference, int? limit)
    {
        if (isReference)
            return FieldKind.Reference;

        return BuiltIn(type).ToLowerInvariant() switch
        {
            "decimal" or "float" or "double" or "integer" or "int" or "long" or "short" or "byte"
                or "nonnegativeinteger" or "positiveinteger" or "negativeinteger" or "nonpositiveinteger"
                or "unsignedlong" or "unsignedint" or "unsignedshort" or "unsignedbyte" => FieldKind.Number,
            "date" or "datetime" or "time" or "gyear" or "gyearmonth" or "duration" => FieldKind.Date,
            "boolean" => FieldKind.Boolean,
            _ => limit >= TextLength ? FieldKind.Text : FieldKind.String,
        };
    }

    /// <summary>
    /// Формат значения: <c>date</c>, <c>snils</c>, <c>inn</c>. Проверяется контуром
    /// правил, поэтому ставится только там, где значение опознаётся однозначно.
    /// </summary>
    private static string? FormatOf(XmlSchemaType? type, string name)
    {
        // [fix(form-validation)] Различаем xs:dateTime ("datetime") и xs:date ("date"),
        // иначе ExportDateTime рендерится как date и падает в XSD-валидации.
        var builtIn = BuiltIn(type).ToLowerInvariant();
        if (builtIn == "datetime")
            return "datetime";
        if (builtIn == "date")
            return "date";

        var normalized = name.Replace("-", string.Empty).Replace("_", string.Empty).ToLowerInvariant();

        // Имена в выгрузке Минстроя русские: формат опознаётся по латинице и по кириллице.
        if (normalized.Contains("snils", StringComparison.Ordinal)
            || normalized.Contains("снилс", StringComparison.Ordinal))
            return "snils";

        if (normalized.EndsWith("inn", StringComparison.Ordinal)
            || normalized.EndsWith("инн", StringComparison.Ordinal))
            return "inn";

        // [fix(form-validation)] Поддержка формата email (tEmail и поля электронной почты).
        var typeName = type?.QualifiedName.Name ?? string.Empty;
        if (string.Equals(typeName, "tEmail", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("email", StringComparison.Ordinal)
            || normalized.Contains("элпочт", StringComparison.Ordinal))
            return "email";

        return null;
    }

    /// <summary>
    /// Код из имени: строчные латинские буквы, цифры и дефис. Кириллица
    /// транслитерируется: код попадает в адреса и в ключи содержимого документа.
    /// </summary>
    public static string Slug(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var builder = new StringBuilder(value.Length);
        var dash = false;

        foreach (var symbol in value)
        {
            if (char.IsAsciiLetterOrDigit(symbol))
            {
                builder.Append(char.ToLowerInvariant(symbol));
                dash = false;
                continue;
            }

            // Имя элемента в выгрузке Минстроя русское, а код раздела — латинский.
            if (Transliteration.TryGetValue(char.ToLowerInvariant(symbol), out var latin))
            {
                foreach (var letter in latin)
                {
                    builder.Append(letter);
                    dash = false;
                }

                continue;
            }

            if (!dash && builder.Length > 0)
            {
                builder.Append('-');
                dash = true;
            }
        }

        var slug = builder.ToString().Trim('-');

        if (slug.Length > SchemaSection.CodeMaxLength)
            slug = slug[..SchemaSection.CodeMaxLength].Trim('-');

        return slug;
    }

    /// <summary>Подпись из имени: <c>objectKind</c> → «Object kind».</summary>
    private static string Humanize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return DefaultSectionTitle;

        var builder = new StringBuilder(name.Length + 8);

        for (var index = 0; index < name.Length; index++)
        {
            var symbol = name[index];

            if (symbol is '-' or '_')
            {
                builder.Append(' ');
                continue;
            }

            if (index > 0 && char.IsUpper(symbol) && !char.IsUpper(name[index - 1]))
                builder.Append(' ');

            builder.Append(symbol);
        }

        var text = builder.ToString().Trim();

        return text.Length == 0 ? DefaultSectionTitle : char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static string Join(string parent, string name) =>
        parent.Length == 0 ? name : $"{parent}.{name}";

    private static string Trim(string value, int length = SchemaField.LabelMaxLength) =>
        value.Length <= length ? value : value[..length];
}
