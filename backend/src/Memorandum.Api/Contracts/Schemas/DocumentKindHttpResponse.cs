using Memorandum.Application.Schemas;

namespace Memorandum.Api.Contracts.Schemas;

/// <summary>Вид документа в перечне: код и название для формы создания документа.</summary>
/// <param name="Code">Код вида: <c>explanatory-note</c>, <c>expert-opinion</c>.</param>
/// <param name="Title">Название вида для списка и подписи.</param>
public sealed record DocumentKindHttpResponse(string Code, string Title)
{
    public static DocumentKindHttpResponse From(DocumentKindDto dto) => new(dto.Code, dto.Title);
}
