using Memorandum.Application.Schemas;

namespace Memorandum.Api.Contracts.Schemas;

/// <summary>Версия XML-схемы Минстроя для радио-кнопок на экране создания документа.</summary>
/// <param name="Code">Код версии, например «01.07».</param>
/// <param name="Title">Название редакции.</param>
/// <param name="EffectiveFrom">С какого момента версия действует.</param>
/// <param name="IsDefault">Версия по умолчанию — интерфейс подписывает её «актуальная».</param>
public sealed record SchemaVersionHttpResponse(
    string Code,
    string Title,
    DateTime EffectiveFrom,
    bool IsDefault)
{
    public static SchemaVersionHttpResponse From(SchemaVersionDto dto) =>
        new(dto.Code, dto.Title, dto.EffectiveFrom, dto.IsDefault);
}
