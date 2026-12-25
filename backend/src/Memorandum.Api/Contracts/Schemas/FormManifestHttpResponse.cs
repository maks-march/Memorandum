using Memorandum.Application.Schemas;

namespace Memorandum.Api.Contracts.Schemas;

/// <summary>Ветка группы <c>xs:choice</c>: идентификатор, подпись из XSD и имена дочерних элементов.</summary>
/// <param name="Id">Идентификатор ветки.</param>
/// <param name="Label">Подпись ветки из XSD.</param>
/// <param name="Elements">Имена дочерних элементов ветки.</param>
// [fix(form-validation)] Универсальный HTTP-контракт веток xs:choice для динамической формы без хардкода.
public sealed record FormChoiceBranchHttpResponse(
    string Id,
    string Label,
    IReadOnlyList<string> Elements)
{
    public static FormChoiceBranchHttpResponse From(FormChoiceBranchDto dto) =>
        new(dto.Id, dto.Label, dto.Elements);
}

/// <summary>Группа <c>xs:choice</c> из скомпилированной XSD.</summary>
/// <param name="ParentPath">XML-путь родительского контейнера.</param>
/// <param name="Repeatable">Признак повторяемого choice (maxOccurs &gt; 1).</param>
/// <param name="Required">Признак обязательного choice (minOccurs &gt; 0).</param>
/// <param name="Branches">Альтернативные ветки выбора.</param>
public sealed record FormChoiceGroupHttpResponse(
    string ParentPath,
    bool Repeatable,
    bool Required,
    IReadOnlyList<FormChoiceBranchHttpResponse> Branches)
{
    public static FormChoiceGroupHttpResponse From(FormChoiceGroupDto dto) =>
        new(dto.ParentPath, dto.Repeatable, dto.Required, dto.Branches.Select(FormChoiceBranchHttpResponse.From).ToArray());
}

/// <summary>Манифест формы: версия схемы и её каталог полей.</summary>
/// <param name="SchemaCode">Код версии схемы.</param>
/// <param name="SchemaTitle">Название редакции.</param>
/// <param name="Version">Версия комплекта: хеш файлов схемы.</param>
/// <param name="Fields">Поля в порядке вывода: раздел, затем порядок в разделе.</param>
/// <param name="ManifestSha256">Хеш манифеста: значение <c>ETag</c>.</param>
/// <param name="Sections">Разделы формы с полями.</param>
/// <param name="RepeatablePaths">Повторяемые XML-пути схемы (maxOccurs &gt; 1).</param>
/// <param name="DefaultValues">Значения по умолчанию из XSD по пути элемента.</param>
/// <param name="ChoiceGroups">Группы взаимоисключающих веток xs:choice.</param>
/// <param name="ChoiceSpecs">Полные спецификации групп xs:choice с подписями веток.</param>
/// <param name="Patterns">Регулярные ограничения xs:pattern по XML-пути.</param>
// [fix(form-validation)] Передаём фронтенду повторяемые пути (maxOccurs > 1), значения по умолчанию,
// полные спецификации xs:choice и XSD-шаблоны pattern.
public sealed record FormManifestHttpResponse(
    string SchemaCode,
    string SchemaTitle,
    string? Version,
    string? ManifestSha256,
    IReadOnlyList<FormManifestSectionHttpResponse> Sections,
    IReadOnlyList<SchemaFieldHttpResponse> Fields,
    IReadOnlyList<string>? RepeatablePaths = null,
    IReadOnlyDictionary<string, string>? DefaultValues = null,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? ChoiceGroups = null,
    IReadOnlyList<FormChoiceGroupHttpResponse>? ChoiceSpecs = null,
    IReadOnlyDictionary<string, string>? Patterns = null)
{
    public static FormManifestHttpResponse From(FormManifestDto dto) =>
        new(
            dto.SchemaCode,
            dto.SchemaTitle,
            dto.Version,
            dto.ManifestSha256,
            dto.Sections.Select(FormManifestSectionHttpResponse.From).ToArray(),
            dto.Fields.Select(SchemaFieldHttpResponse.From).ToArray(),
            dto.RepeatablePaths,
            dto.DefaultValues,
            dto.ChoiceGroups,
            dto.ChoiceSpecs?.Select(FormChoiceGroupHttpResponse.From).ToArray(),
            dto.Patterns);

    /// <summary>Моковый манифест для <c>/api/v1/mocks/schema-versions/{code}/form-manifest</c>.</summary>
    public static FormManifestHttpResponse Mock(string code = "01.07") =>
        new(
            code,
            $"Редакция {code}",
            new string('a', 64),
            new string('a', 64),
            [
                new("object", "Сведения об объекте", 1, SchemaFieldHttpResponse.MockList().Where(field => field.Section == "object").ToArray()),
                new("tep", "Технико-экономические показатели", 5, SchemaFieldHttpResponse.MockList().Where(field => field.Section == "tep").ToArray()),
            ],
            SchemaFieldHttpResponse.MockList());
}

/// <summary>Раздел формы: заголовок и поля.</summary>
/// <param name="Code">Код раздела документа.</param>
/// <param name="Title">Название раздела.</param>
/// <param name="Order">Порядок раздела в документе.</param>
/// <param name="Fields">Поля раздела.</param>
public sealed record FormManifestSectionHttpResponse(
    string Code,
    string Title,
    int Order,
    IReadOnlyList<SchemaFieldHttpResponse> Fields)
{
    public static FormManifestSectionHttpResponse From(FormManifestSectionDto dto) =>
        new(dto.Code, dto.Title, dto.Order, dto.Fields.Select(SchemaFieldHttpResponse.From).ToArray());
}
