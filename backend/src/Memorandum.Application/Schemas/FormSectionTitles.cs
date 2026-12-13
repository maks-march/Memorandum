using Memorandum.Domain.Documents;

namespace Memorandum.Application.Schemas;

/// <summary>
/// Названия разделов документа для формы и печати.
/// </summary>
/// <remarks>
/// В каталоге полей заголовков нет: манифест описывает поля, а разделы заданы доменом.
/// Поэтому подписи разделов живут в одном месте и одинаковы в редакторе и предпросмотре.
/// </remarks>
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
