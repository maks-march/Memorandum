using Memorandum.Domain.Documents;

namespace Memorandum.Application.Schemas;

/// <summary>
/// Названия разделов документа для формы и печати.
/// </summary>
/// <remarks>
/// Подписи нужны только комплектам без разделов в манифесте: у них разделы — десять
/// разделов пояснительной записки. Как только комплект объявляет <c>sections</c>,
/// подписи и порядок приходят из манифеста, и этот класс не используется.
/// </remarks>
[Obsolete("Подписи разделов берутся из манифеста схемы; класс нужен только комплектам без sections.")]
public static class FormSectionTitles
{
    public static string Of(DocumentSectionCode section) => section switch
    {
        DocumentSectionCode.Object => "Сведения об объекте",
        DocumentSectionCode.Participants => "Участники",
        DocumentSectionCode.Specialists => "Ответственные специалисты",
        DocumentSectionCode.Basis => "Основания для разработки",
        DocumentSectionCode.Tep => "Технико-экономические показатели",
        DocumentSectionCode.Composition => "Состав проектной документации",
        DocumentSectionCode.Normatives => "Нормативные документы",
        DocumentSectionCode.Surveys => "Инженерные изыскания",
        DocumentSectionCode.Climate => "Климатическая характеристика",
        DocumentSectionCode.Extra => "Прочие сведения",
        _ => section.ToString(),
    };
}
