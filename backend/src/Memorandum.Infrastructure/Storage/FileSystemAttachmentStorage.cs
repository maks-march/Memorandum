using Memorandum.Application.Abstractions;
using Microsoft.Extensions.Options;

namespace Memorandum.Infrastructure.Storage;

/// <summary>Настройки хранения вложений: каталог и предельный размер файла.</summary>
public sealed class AttachmentStorageOptions
{
    public const string SectionName = "Attachments";

    /// <summary>Корневой каталог: в compose это том <c>/data/attachments</c>.</summary>
    public string RootPath { get; set; } = "attachments";

    public int MaxFileMb { get; set; } = 20;
}

/// <summary>
/// Вложения на диске: <c>{RootPath}/{orgId}/{docId}/{sha256}</c>.
/// </summary>
/// <remarks>
/// Файлы пишутся вне каталога публикации и отдаются только через API: прямого доступа
/// по URL у них нет. Ключ собирается из организации и документа, поэтому файл одного
/// документа не перепутается с чужим. Запись атомарна: сначала временный файл, потом
/// переименование, иначе оборванная загрузка оставит половину файла под верным хешем.
/// </remarks>
public sealed class FileSystemAttachmentStorage(IOptions<AttachmentStorageOptions> options) : IFileStorage
{
    private readonly string _root = Path.GetFullPath(options.Value.RootPath);

    public async Task WriteAsync(string key, byte[] content, CancellationToken cancellationToken = default)
    {
        var path = PathOf(key);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        if (File.Exists(path))
            return;

        // [fix(audit-2026-12-26-v2)] Уникальное имя временного файла исключает гонки при параллельной записи того же хеша.
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";

        await File.WriteAllBytesAsync(temporary, content, cancellationToken);
        File.Move(temporary, path, overwrite: true);
    }

    public async Task<byte[]?> ReadAsync(string key, CancellationToken cancellationToken = default)
    {
        var path = PathOf(key);

        return File.Exists(path) ? await File.ReadAllBytesAsync(path, cancellationToken) : null;
    }

    public Task<bool> DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        var path = PathOf(key);

        if (!File.Exists(path))
            return Task.FromResult(false);

        File.Delete(path);
        return Task.FromResult(true);
    }

    public Task<bool> ExistsAsync(string key, CancellationToken cancellationToken = default) =>
        Task.FromResult(File.Exists(PathOf(key)));

    /// <summary>Путь по ключу: ключ не может выйти за корневой каталог.</summary>
    private string PathOf(string key)
    {
        var path = Path.GetFullPath(Path.Combine(_root, key));

        return path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? path
            : throw new InvalidOperationException($"Ключ файла «{key}» выходит за каталог вложений.");
    }
}
