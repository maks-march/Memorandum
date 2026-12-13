namespace Memorandum.Api.Contracts.Documents;

/// <summary>Собранный XML: хеш и размер, по которым видно, что ушло в экспертизу.</summary>
/// <param name="Id">Идентификатор артефакта.</param>
/// <param name="CheckId">Проверка, по которой собран XML.</param>
/// <param name="FileName">Имя файла для скачивания.</param>
/// <param name="Sha256">Хеш содержимого.</param>
/// <param name="SizeBytes">Размер файла.</param>
/// <param name="GeneratedAt">Когда собран.</param>
/// <param name="SchemaCode">Версия схемы, по которой собран файл.</param>
/// <param name="SerializerVersion">Версия правил сериализации.</param>
/// <param name="DataVersion">Номер правки содержимого.</param>
/// <param name="Location">Адрес именно этой выгрузки.</param>
public sealed record DocumentXmlArtifactHttpResponse(
    long Id,
    long CheckId,
    string FileName,
    string Sha256,
    long SizeBytes,
    DateTime GeneratedAt,
    string SchemaCode = "",
    int SerializerVersion = 0,
    int DataVersion = 0,
    string Location = "")
{
    /// <summary>
    /// Артефакт по сценарию: содержимое XML в ответ на сохранение не отдаётся,
    /// файл скачивается отдельным запросом.
    /// </summary>
    public static DocumentXmlArtifactHttpResponse From(
        Memorandum.Application.Documents.DocumentXmlDto dto) =>
        new(
            dto.Id,
            dto.CheckId,
            dto.FileName,
            dto.Sha256,
            dto.SizeBytes,
            dto.GeneratedAt,
            dto.SchemaCode,
            dto.SerializerVersion,
            dto.DataVersion,
            dto.Location);

    /// <summary>Моковый артефакт для <c>/api/v1/mocks/documents/{id}/xml</c>.</summary>
    public static DocumentXmlArtifactHttpResponse Mock(long id = 1) =>
        new(
            id,
            CheckId: 1,
            "ПЗ-01.07-1-9f2c1d3b.xml",
            "9f2c1d3b4a5e6f708192a3b4c5d6e7f8091a2b3c4d5e6f708192a3b4c5d6e7f8",
            SizeBytes: 48213,
            new DateTime(2026, 9, 4, 15, 2, 0, DateTimeKind.Utc),
            "01.07",
            SerializerVersion: 2,
            DataVersion: 17,
            Location: $"/documents/{id}/xml/9f2c1d3b4a5e6f708192a3b4c5d6e7f8091a2b3c4d5e6f708192a3b4c5d6e7f8");

    /// <summary>Моковый список артефактов.</summary>
    public static IReadOnlyList<DocumentXmlArtifactHttpResponse> MockList() => [Mock(1)];
}
