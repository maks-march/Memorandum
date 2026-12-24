using Memorandum.Application.Common;

namespace Memorandum.Application.Schemas;

/// <summary>Версия XML-схемы для выбора при создании документа.</summary>
public sealed record SchemaVersionDto(
    string Code,
    string Title,
    DateTime EffectiveFrom,
    bool IsDefault,
    string Kind,
    string KindTitle,
    DateTime? EffectiveTo);

/// <summary>
/// Поле каталога версии схемы: из него редактор строит форму и считает прогресс.
/// </summary>
/// <param name="FieldId">Идентификатор поля: «раздел.поле».</param>
/// <param name="Section">Код раздела документа.</param>
/// <param name="Label">Подпись поля.</param>
/// <param name="Kind">Виджет: String, Text, Number, Date, Boolean, Reference, Table.</param>
/// <param name="Required">Поле обязательно для проверки.</param>
/// <param name="Dictionary">Справочник для Reference и Table.</param>
/// <param name="Format">Формат значения: digits, inn, snils, date.</param>
/// <param name="Hint">Подсказка под полем.</param>
/// <param name="Group">Группа полей внутри раздела.</param>
/// <param name="XmlPath">Путь в XML, куда попадает значение.</param>
/// <param name="SortOrder">Порядок поля в разделе.</param>
public sealed record SchemaFieldDto(
    string FieldId,
    string Section,
    string Label,
    string Kind,
    bool Required,
    string? Dictionary,
    string? Format,
    string? Hint,
    string? Group,
    string? XmlPath,
    int SortOrder,
    string? Rules = null,
    decimal? Min = null,
    decimal? Max = null,
    int? MaxLength = null,
    string? SerializerVersion = null);

/// <summary>
/// Манифест формы: версия схемы и её каталог полей, сгруппированный по разделам.
/// </summary>
/// <param name="SchemaCode">Код версии схемы.</param>
/// <param name="SchemaTitle">Название редакции.</param>
/// <param name="Version">Версия комплекта (хеш), по которой читается форма.</param>
/// <param name="ManifestSha256">Хеш манифеста: значение <c>ETag</c> для кеша формы.</param>
/// <param name="Sections">Разделы в порядке вывода документа.</param>
/// <param name="Fields">Плоский каталог полей: удобен для поиска по <c>fieldId</c>.</param>
// [fix(form-validation)] Универсальное описание ветки и группы xs:choice из XSD для динамической формы без хардкода.
public sealed record FormChoiceBranchDto(
    string Id,
    string Label,
    IReadOnlyList<string> Elements);

public sealed record FormChoiceGroupDto(
    string ParentPath,
    bool Repeatable,
    bool Required,
    IReadOnlyList<FormChoiceBranchDto> Branches);

// [fix(form-validation)] Добавлены метаданные из скомпилированной XSD (повторяемые пути, значения по умолчанию, xs:choice, шаблоны pattern).
public sealed record FormManifestDto(
    string SchemaCode,
    string SchemaTitle,
    string? Version,
    string? ManifestSha256,
    IReadOnlyList<FormManifestSectionDto> Sections,
    IReadOnlyList<SchemaFieldDto> Fields,
    IReadOnlyList<string>? RepeatablePaths = null,
    IReadOnlyDictionary<string, string>? DefaultValues = null,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? ChoiceGroups = null,
    IReadOnlyList<FormChoiceGroupDto>? ChoiceSpecs = null,
    IReadOnlyDictionary<string, string>? Patterns = null);

/// <summary>Раздел формы: заголовок и его поля.</summary>
/// <param name="Code">Код раздела документа.</param>
/// <param name="Title">Название раздела для формы.</param>
/// <param name="Order">Порядок раздела в документе.</param>
/// <param name="Fields">Поля раздела в порядке каталога.</param>
public sealed record FormManifestSectionDto(
    string Code,
    string Title,
    int Order,
    IReadOnlyList<SchemaFieldDto> Fields);

/// <summary>Раздел версии схемы: код, подпись и порядок вывода.</summary>
/// <param name="Code">Код раздела в содержимом документа.</param>
/// <param name="Title">Название раздела для заголовка формы.</param>
/// <param name="Order">Порядок раздела в документе, с единицы.</param>
public sealed record SchemaSectionDto(string Code, string Title, int Order);

/// <summary>Файл комплекта версии схемы.</summary>
/// <param name="Kind">Xsd, Xsl или Other.</param>
/// <param name="Path">Путь внутри комплекта.</param>
/// <param name="SizeBytes">Размер файла.</param>
/// <param name="Sha256">Хеш файла: по нему видно подмену.</param>
public sealed record SchemaPackageFileDto(string Kind, string Path, long SizeBytes, string Sha256);

/// <summary>
/// Версия схемы целиком: состояние публикации и файлы комплекта.
/// Нужна админке сервиса после загрузки схемы и при разборе ошибок компиляции.
/// </summary>
/// <param name="Code">Код версии.</param>
/// <param name="Title">Название редакции.</param>
/// <param name="EffectiveFrom">С какой даты действует.</param>
/// <param name="PublishedAt">Когда комплект опубликован; <c>null</c> — не опубликован.</param>
/// <param name="IsActive">Версия доступна для новых документов.</param>
/// <param name="IsDefault">Версия по умолчанию.</param>
/// <param name="Sha256">Хеш комплекта.</param>
/// <param name="EntryPoint">Корневой XSD комплекта.</param>
/// <param name="TargetNamespace">Целевое пространство имён.</param>
/// <param name="CompileMessage">Ошибка последней компиляции; <c>null</c> — ошибок нет.</param>
/// <param name="CompiledAt">Когда компилировали.</param>
/// <param name="Files">Файлы комплекта.</param>
/// <param name="FieldCount">Сколько полей в каталоге версии.</param>
public sealed record SchemaVersionDetailsDto(
    string Code,
    string Title,
    string Kind,
    string KindTitle,
    DateTime EffectiveFrom,
    DateTime? PublishedAt,
    bool IsActive,
    bool IsDefault,
    string? Sha256,
    string? EntryPoint,
    string? TargetNamespace,
    string? CompileMessage,
    DateTime? CompiledAt,
    IReadOnlyList<SchemaPackageFileDto> Files,
    int FieldCount,
    string? RegistryCode = null,
    DateTime? EffectiveTo = null,
    bool IsPublic = true);

/// <summary>Вид документа в перечне API: код и название.</summary>
/// <param name="Code">Код вида: <c>explanatory-note</c>, <c>expert-opinion</c>.</param>
/// <param name="Title">Название вида для списка и формы.</param>
public sealed record DocumentKindDto(string Code, string Title);

public interface ISchemaVersionService
{
    /// <summary>
    /// Виды документа, у которых есть активные версии схемы: встроенные первыми,
    /// остальные — по коду. Перечень нужен форме создания документа.
    /// </summary>
    Task<Result<IReadOnlyList<DocumentKindDto>>> GetKindsAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Активные версии: по ним можно создавать документы. <paramref name="kind"/> —
    /// вид документа; <c>null</c> — все виды (совместимость со старым клиентом).
    /// </summary>
    Task<Result<IReadOnlyList<SchemaVersionDto>>> GetActiveAsync(
        string? kind = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Разделы версии: из манифеста комплекта, а без объявленных разделов — десять
    /// разделов пояснительной записки. По ним строятся форма, прогресс и предпросмотр.
    /// </summary>
    Task<Result<IReadOnlyList<SchemaSectionDto>>> GetSectionsAsync(
        string code,
        string? kind = null,
        CancellationToken cancellationToken = default);

    /// <summary>Каталог полей версии: по нему редактор строит разделы и прогресс.</summary>
    Task<Result<IReadOnlyList<SchemaFieldDto>>> GetFieldsAsync(
        string code,
        string? kind = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Манифест формы: каталог полей вместе с версией комплекта. Версия нужна
    /// клиенту для кеша: правка каталога меняет манифест.
    /// </summary>
    Task<Result<FormManifestDto>> GetFormManifestAsync(
        string code,
        string? kind = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Правка сведений версии: код реестра, срок действия и публичность.
    /// Комплект и каталог полей так не меняются — они приходят только архивом.
    /// </summary>
    Task<Result<SchemaVersionDetailsDto>> UpdateAsync(
        string code,
        UpdateSchemaVersionRequest request,
        string? kind = null,
        CancellationToken cancellationToken = default);

    Task<Result<SchemaVersionDetailsDto>> SetDefaultAsync(
        string code, string kind, CancellationToken cancellationToken = default);
}

/// <summary>Сведения версии, которые правятся без перезагрузки комплекта.</summary>
/// <param name="RegistryCode">Код в реестре Минстроя; пустая строка снимает значение.</param>
/// <param name="EffectiveTo">Последняя дата действия; <c>null</c> — бессрочно.</param>
/// <param name="IsPublic">Версия видна организациям.</param>
public sealed record UpdateSchemaVersionRequest(
    string? RegistryCode = null,
    DateTime? EffectiveTo = null,
    bool? IsPublic = null);
