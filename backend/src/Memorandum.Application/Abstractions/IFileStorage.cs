namespace Memorandum.Application.Abstractions;

/// <summary>Хранилище файлов вложений: содержимое лежит вне БД.</summary>
/// <remarks>
/// Ключ — относительный путь <c>{organizationId}/{documentId}/{sha256}</c>. Один и тот же
/// файл хранится один раз: повторная загрузка пишет по тому же ключу и ничего не создаёт.
/// </remarks>
public interface IFileStorage
{
    Task WriteAsync(string key, byte[] content, CancellationToken cancellationToken = default);

    /// <summary>Содержимое файла; <c>null</c> — файла по ключу нет.</summary>
    Task<byte[]?> ReadAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Удаление файла: отсутствие файла не ошибка.</summary>
    Task<bool> DeleteAsync(string key, CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(string key, CancellationToken cancellationToken = default);
}
