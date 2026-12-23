using AIMediaNetwork.Application.Abstractions;
using Microsoft.Extensions.Configuration;

namespace AIMediaNetwork.Infrastructure.Storage;

/// <summary>Ficheiros num volume partilhado com o serviço Python. Um fornecedor S3 implementa a mesma interface.</summary>
public class FileStorage : IObjectStorage
{
    private readonly string root;

    public FileStorage(IConfiguration configuration)
    {
        root = Path.GetFullPath(configuration["Storage:Root"] ?? "data/storage");
        Directory.CreateDirectory(root);
    }

    public string PhysicalPath(string path)
    {
        var full = Path.GetFullPath(Path.Combine(root, path));
        return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? full : throw new UnauthorizedAccessException("Caminho fora do armazenamento.");
    }

    public bool Exists(string path) => File.Exists(PhysicalPath(path));

    public Task<Stream> OpenReadAsync(string path, CancellationToken ct) => Task.FromResult<Stream>(File.OpenRead(PhysicalPath(path)));

    public async Task WriteAsync(string path, Stream content, CancellationToken ct)
    {
        var full = PhysicalPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await using var file = File.Create(full);
        await content.CopyToAsync(file, ct);
    }
}
