using Memorandum.Application.Common;

namespace Memorandum.Application.Schemas;

/// <summary>Метаданные версии из формы загрузки комплекта.</summary>
/// <param name="Code">Код версии: идентификатор в API, «01.07».</param>
/// <param name="Title">Название редакции.</param>
/// <param name="EffectiveFrom">С какой даты версия действует; <c>null</c> — с момента загрузки.</param>
/// <param name="IsActive">Версия доступна для новых документов.</param>
/// <param name="IsDefault">Сделать версию версией по умолчанию.</param>
public sealed record UploadSchemaVersionRequest(
    string? Code,
    string? Title,
    DateTime? EffectiveFrom,
    bool IsActive,
    bool IsDefault,
    string? RegistryCode = null,
    DateTime? EffectiveTo = null,
    bool? IsPublic = null,
    /// <summary>Вид документа; пусто — пояснительная записка.</summary>
    string? Kind = null,
    /// <summary>Название вида документа: показывается в списках и карточке.</summary>
    string? KindTitle = null,
    /// <summary>Корневой элемент формы; пусто — все элементы верхнего уровня схемы.</summary>
    string? RootSection = null);

/// <summary>Итог загрузки комплекта: состояние версии и результат компиляции.</summary>
/// <param name="Version">Версия схемы с метаданными и каталогом полей.</param>
/// <param name="Existing">Комплект заменён у уже существовавшей версии.</param>
/// <param name="Changed">Схема изменена; <c>false</c> — загружен тот же файл.</param>
/// <param name="Warnings">Замечания приёма манифеста: что не сохранилось и почему.</param>
public sealed record SchemaPackageDto(
    SchemaVersionDetailsDto Version,
    bool Existing,
    bool Changed,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Публикация схемы администратором сервиса: компиляция <c>XmlSchemaSet</c> и запись
/// каталога полей, собранного по структуре XSD.
/// </summary>
public interface ISchemaPackageService
{
    /// <summary>
    /// Загрузка схемы. Новый код создаёт версию; код неопубликованной версии
    /// перезаписывает её файл. Опубликованную версию заменить нельзя.
    /// </summary>
    Task<Result<SchemaPackageDto>> UploadAsync(
        UploadSchemaVersionRequest request,
        SchemaPackageFile package,
        CancellationToken cancellationToken = default);
}
