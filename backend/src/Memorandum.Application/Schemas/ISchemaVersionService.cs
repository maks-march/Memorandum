using Memorandum.Application.Common;

namespace Memorandum.Application.Schemas;

/// <summary>Версия XML-схемы для выбора при создании документа.</summary>
public sealed record SchemaVersionDto(string Code, string Title, DateTime EffectiveFrom, bool IsDefault);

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
    int SortOrder);

/// <summary>
/// Манифест формы: версия схемы и её каталог полей.
/// </summary>
/// <param name="SchemaCode">Код версии схемы.</param>
/// <param name="SchemaTitle">Название редакции.</param>
/// <param name="Version">Версия комплекта (хеш), по которой читается форма.</param>
/// <param name="Fields">Поля в порядке вывода.</param>
public sealed record FormManifestDto(
    string SchemaCode,
    string SchemaTitle,
    string? Version,
    IReadOnlyList<SchemaFieldDto> Fields);

/// <summary>Файл комплекта версии схемы.</summary>
/// <param name="Kind">Xsd, Xsl или Other.</param>
/// <param name="Path">Путь внутри комплекта.</param>
/// <param name="SizeBytes">Размер файла.</param>
/// <param name="Sha256">Хеш файла: по нему видно подмену.</param>
public sealed record SchemaPackageFileDto(string Kind, string Path, long SizeBytes, string Sha256);

/// <summary>
/// Версия схемы целиком: состояние публикации и файлы комплекта.
/// Нужна админке сервиса после загрузки архива и при разборе ошибок компиляции.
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
    int FieldCount);

public interface ISchemaVersionService
{
    /// <summary>Активные версии: по ним можно создавать документы.</summary>
    Task<Result<IReadOnlyList<SchemaVersionDto>>> GetActiveAsync(CancellationToken cancellationToken = default);

    /// <summary>Каталог полей версии: по нему редактор строит разделы и прогресс.</summary>
    Task<Result<IReadOnlyList<SchemaFieldDto>>> GetFieldsAsync(
        string code,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Манифест формы: каталог полей вместе с версией комплекта. Версия нужна
    /// клиенту для кеша: правка каталога меняет манифест.
    /// </summary>
    Task<Result<FormManifestDto>> GetFormManifestAsync(
        string code,
        CancellationToken cancellationToken = default);
}
