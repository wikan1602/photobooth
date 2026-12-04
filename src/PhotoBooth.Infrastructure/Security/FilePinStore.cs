using System.Text.Json;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Security;

namespace PhotoBooth.Infrastructure.Security;

/// <summary>
/// Keeps the hashed operator PIN in a small JSON file. The file is written to a temporary name first and then moved
/// into place, so a crash in the middle of a save never leaves a half-written PIN behind.
/// </summary>
public sealed class FilePinStore : IPinStore
{
    private const int FormatVersion = 1;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string _path;

    public FilePinStore(string path)
    {
        _path = path;
    }

    public async Task<PinCredential?> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_path))
        {
            return null;
        }

        try
        {
            await using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var file = await JsonSerializer.DeserializeAsync<PinFile>(stream, Json, cancellationToken);
            if (file is not { Version: FormatVersion, Algorithm: not null, Salt: not null, Hash: not null })
            {
                throw Damaged();
            }

            var credential = new PinCredential(
                file.Algorithm, file.Iterations, Convert.FromBase64String(file.Salt), Convert.FromBase64String(file.Hash));
            return PinHasher.IsUsable(credential) ? credential : throw Damaged();
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            throw Damaged(ex);
        }
    }

    public async Task SaveAsync(PinCredential credential, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);

        var file = new PinFile(
            FormatVersion, credential.Algorithm, credential.Iterations,
            Convert.ToBase64String(credential.Salt), Convert.ToBase64String(credential.Hash));

        var temp = _path + ".tmp";
        await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(stream, file, Json, cancellationToken);
        }

        File.Move(temp, _path, overwrite: true);
    }

    private InvalidDataException Damaged(Exception? inner = null) => new(
        $"The operator PIN file '{_path}' is damaged. Delete it to set a new PIN.", inner);

    private sealed record PinFile(int Version, string? Algorithm, int Iterations, string? Salt, string? Hash);
}
