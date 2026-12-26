using Memorandum.Application.Common;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using System.Xml;
using System.Xml.Xsl;
using Memorandum.Application.Documents;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents.Xml;

/// <summary>
/// HTML-предпросмотр пояснительной записки.
/// </summary>
/// <remarks>
/// Если в комплекте схемы есть XSL, HTML строится по нему из того же XML, который
/// проверяется по XSD: предпросмотр и выгрузка показывают один документ. Без XSL
/// используется серверный шаблон: разделы и поля по каталогу, шапка и участники.
/// Трансформация идёт без обращения к сети: внешние документы и скрипты запрещены.
/// </remarks>
public static class DocumentPreviewRenderer
{
    /// <summary>HTML предпросмотра: <c>text/html; charset=utf-8</c>.</summary>
    public static string Render(
        DocumentPreviewDto preview,
        Document document,
        SchemaVersion? schema,
        CompiledSchema? compiled = null)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(document);

        if (schema is not null && TryTransform(document, schema, compiled, out var html))
            return html;

        return Template(preview);
    }

    /// <summary>HTML по XSL из комплекта; <c>false</c>, если XSL нет или он не сработал.</summary>
    private static bool TryTransform(
        Document document,
        SchemaVersion schema,
        CompiledSchema? compiled,
        out string html)
    {
        html = string.Empty;

        var xsl = schema.PackageFiles.FirstOrDefault(file => file.Kind == SchemaFileKind.Xsl);

        if (xsl is null)
            return false;

        var check = document.LastCheck;

        // [fix(audit-2026-12-26)] Переиспользуем XML из последней проверки только если он относится
        // к текущему DataVersion и текущей SchemaVersion; иначе собираем актуальный XML, чтобы не показывать устаревшие данные.
        var xml = check is { XmlText.Length: > 0 }
                  && check.DataVersion == document.DataVersion
                  && check.SchemaVersionId == document.SchemaVersionId
            ? check.XmlText
            : null;

        if (string.IsNullOrWhiteSpace(xml) && schema.Fields.Count > 0)
        {
            try
            {
                xml = DocumentXmlBuilder.BuildString(document.DataJson, schema, compiled, document.Object.ObjectKind);
            }
            catch (ArgumentException)
            {
                xml = null;
            }
        }

        if (string.IsNullOrWhiteSpace(xml))
            return false;

        try
        {
            using var xslReader = XmlReader.Create(
                new MemoryStream(xsl.Content),
                ReaderSettings());

            var transform = new XslCompiledTransform();
            transform.Load(xslReader, XsltSettings.Default, stylesheetResolver: null);

            using var source = XmlReader.Create(new StringReader(xml), ReaderSettings());
            using var writer = new StringWriter();
            using var output = XmlWriter.Create(writer, transform.OutputSettings);

            transform.Transform(source, output);
            html = writer.ToString();

            return !string.IsNullOrWhiteSpace(html);
        }
        catch (Exception exception) when (exception is XsltException or XmlException or InvalidOperationException)
        {
            // Сломанный XSL не должен ломать предпросмотр: покажем шаблон.
            return false;
        }
    }

    /// <summary>Разбор чужих XSL и XML: DOCTYPE и внешние ссылки запрещены.</summary>
    private static XmlReaderSettings ReaderSettings() => SafeXml.ReaderSettings();

    /// <summary>Серверный шаблон: печатная форма без внешних ресурсов.</summary>
    private static string Template(DocumentPreviewDto preview)
    {
        var html = new StringBuilder();

        html.Append("<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"utf-8\">");
        html.Append($"<title>{Escape(preview.Header.Title)}</title>");
        html.Append(
            "<style>" +
            "body{font-family:'Times New Roman',serif;margin:32px;color:#1a1a1a;line-height:1.45}" +
            "h1{font-size:22px;margin:0 0 4px}" +
            "h2{font-size:16px;margin:28px 0 8px;border-bottom:1px solid #999;padding-bottom:4px}" +
            "table{border-collapse:collapse;width:100%;margin-bottom:8px}" +
            "th,td{border:1px solid #bbb;padding:6px 8px;text-align:left;vertical-align:top;font-size:14px}" +
            "th{background:#f2f2f2;width:45%;font-weight:normal}" +
            ".meta{color:#555;font-size:13px;margin-bottom:16px}" +
            ".empty{color:#999}" +
            "</style></head><body>");

        html.Append($"<h1>{Escape(preview.Header.Title)}</h1>");
        html.Append(
            $"<div class=\"meta\">Схема {Escape(preview.Header.SchemaCode)} · {Escape(preview.Header.SchemaTitle)}" +
            $" · статус {Escape(preview.Header.Status)}</div>");

        html.Append("<table>");
        Row(html, "Проект", preview.Header.ProjectName);
        Row(html, "Организация", preview.Header.OrganizationName);
        Row(html, "Объект", preview.Header.ObjectName);
        Row(html, "Адрес", preview.Header.AddressText);
        Row(html, "ОКТМО", preview.Header.OktmoCode);
        Row(html, "Вид работ", preview.Header.WorkType);
        Row(html, "Вид объекта", preview.Header.ObjectKind);
        html.Append("</table>");

        if (preview.Participants.Count > 0)
        {
            html.Append("<h2>Участники</h2><table><tr><th>Роль</th><th>Наименование</th></tr>");

            foreach (var participant in preview.Participants)
            {
                html.Append(
                    $"<tr><td>{Escape(participant.KindCode)}</td><td>{Escape(participant.FullName)}</td></tr>");
            }

            html.Append("</table>");
        }

        foreach (var section in preview.Sections.Where(section => section.Fields.Count > 0))
        {
            html.Append($"<h2>{Escape(section.Title)}</h2>");
            html.Append("<table>");

            foreach (var field in section.Fields)
            {
                var value = field.Value.Length == 0
                    ? "<span class=\"empty\">не заполнено</span>"
                    : Escape(field.Value);

                html.Append($"<tr><th>{Escape(field.Label)}</th><td>{value}</td></tr>");
            }

            html.Append("</table>");
        }

        html.Append("</body></html>");

        return html.ToString();
    }

    private static void Row(StringBuilder html, string label, string? value) =>
        html.Append(
            $"<tr><th>{Escape(label)}</th><td>{(string.IsNullOrWhiteSpace(value) ? "<span class=\"empty\">—</span>" : Escape(value))}</td></tr>");

    /// <summary>
    /// Экранирование HTML: кириллица остаётся читаемой, служебные символы заменяются
    /// сущностями. Значения приходят из формы, поэтому экранирование обязательно.
    /// </summary>
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    private static string Escape(string value) => Encoder.Encode(value);
}
