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
/// <param name="XmlPath">Путь в XML, куда попадает значение.</param>
public sealed record SchemaFieldDto(
    string FieldId,
    string Section,
    string Label,
    string Kind,
    bool Required,
    string? Dictionary,
    string? XmlPath);

public interface ISchemaVersionService
{
    /// <summary>Активные версии: по ним можно создавать документы.</summary>
    Task<Result<IReadOnlyList<SchemaVersionDto>>> GetActiveAsync(CancellationToken cancellationToken = default);

    /// <summary>Каталог полей версии: по нему редактор строит разделы и прогресс.</summary>
    Task<Result<IReadOnlyList<SchemaFieldDto>>> GetFieldsAsync(
        string code,
        CancellationToken cancellationToken = default);
}
