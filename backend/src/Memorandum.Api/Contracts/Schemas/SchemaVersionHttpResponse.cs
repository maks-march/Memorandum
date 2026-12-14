using Memorandum.Application.Schemas;

namespace Memorandum.Api.Contracts.Schemas;

/// <summary>Версия XML-схемы Минстроя для радио-кнопок на экране создания документа.</summary>
/// <param name="Code">Код версии, например «01.07».</param>
/// <param name="Title">Название редакции.</param>
/// <param name="EffectiveFrom">С какого момента версия действует.</param>
/// <param name="IsDefault">Версия по умолчанию — интерфейс подписывает её «актуальная».</param>
/// <param name="Kind">Вид документа: код для запросов.</param>
/// <param name="KindTitle">Название вида для подписи рядом с кодом схемы.</param>
/// <param name="EffectiveTo">Последняя дата действия; <c>null</c> — бессрочно.</param>
public sealed record SchemaVersionHttpResponse(
    string Code,
    string Title,
    DateTime EffectiveFrom,
    bool IsDefault,
    string Kind,
    string KindTitle,
    DateTime? EffectiveTo)
{
    public static SchemaVersionHttpResponse From(SchemaVersionDto dto) =>
        new(dto.Code, dto.Title, dto.EffectiveFrom, dto.IsDefault, dto.Kind, dto.KindTitle, dto.EffectiveTo);
}
