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
    string? Kind = null);

/// <summary>Итог загрузки комплекта: состояние версии и результат компиляции.</summary>
/// <param name="Version">Версия схемы с метаданными и каталогом полей.</param>
/// <param name="Existing">Комплект заменён у уже существовавшей версии.</param>
/// <param name="Changed">Комплект изменён; <c>false</c> — загружен тот же архив.</param>
/// <param name="Warnings">Замечания приёма манифеста: что не сохранилось и почему.</param>
public sealed record SchemaPackageDto(
    SchemaVersionDetailsDto Version,
    bool Existing,
    bool Changed,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Публикация комплекта схемы администратором сервиса: распаковка архива,
/// компиляция <c>XmlSchemaSet</c> и запись каталога полей.
/// </summary>
public interface ISchemaPackageService
{
    /// <summary>
    /// Загрузка комплекта. Новый код создаёт версию; код неопубликованной версии
    /// перезаписывает её комплект. Опубликованную версию заменить нельзя.
    /// </summary>
    Task<Result<SchemaPackageDto>> UploadAsync(
        UploadSchemaVersionRequest request,
        SchemaPackageFile package,
        CancellationToken cancellationToken = default);
}
