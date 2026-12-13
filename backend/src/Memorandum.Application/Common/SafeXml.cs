using System.Xml;

namespace Memorandum.Application.Common;

/// <summary>
/// Настройки разбора чужого XML: документа, схемы, XSL и манифеста.
/// </summary>
/// <remarks>
/// Одно место на весь сервис: DOCTYPE запрещён (XXE и «billion laughs» отсекаются до
/// чтения сущностей), внешние ссылки не разрешаются — <c>file://</c> и сетевые адреса
/// недоступны, <c>xsi:schemaLocation</c> из входного XML ничего не подгружает.
/// Предел символов защищает от документа, раздутого сущностями.
/// </remarks>
public static class SafeXml
{
    /// <summary>Предел символов в одном XML-документе: схемы Минстроя на порядки меньше.</summary>
    public const int MaxCharacters = 16 * 1024 * 1024;

    /// <summary>Чтение без схемы: документ, XSL, фрагменты.</summary>
    public static XmlReaderSettings ReaderSettings() => Settings(ValidationType.None);

    /// <summary>Чтение с проверкой по схеме: импорт XML и проверка выгрузки.</summary>
    public static XmlReaderSettings ValidatedSettings() => Settings(ValidationType.Schema);

    /// <summary>Набор схем: внешние ссылки запрещены, схема не тянет файлы из сети.</summary>
    public static System.Xml.Schema.XmlSchemaSet SchemaSet() =>
        new() { XmlResolver = null };

    private static XmlReaderSettings Settings(ValidationType validation) => new()
    {
        // DOCTYPE запрещён целиком: сущности не объявить, внешний файл не прочитать.
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersFromEntities = 0,
        MaxCharactersInDocument = MaxCharacters,
        IgnoreWhitespace = false,
        CloseInput = true,
        ValidationType = validation,
    };
}
