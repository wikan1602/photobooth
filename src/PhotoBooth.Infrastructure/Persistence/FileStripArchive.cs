using System.Globalization;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;

namespace PhotoBooth.Infrastructure.Persistence;

/// <summary>Saves strips as <c>strips\yyyy-MM\strip-yyyyMMdd-HHmmss-&lt;session&gt;.png</c> under the data folder.</summary>
public sealed class FileStripArchive : IStripArchive
{
    private readonly string _root;

    public FileStripArchive(string root)
    {
        _root = root;
    }

    public async Task<string> SaveAsync(Guid sessionId, DateTimeOffset endedAt, ImageData strip, CancellationToken cancellationToken = default)
    {
        if (strip.Format != ImageFormat.Png)
        {
            throw new ArgumentException("Only PNG strips are archived.", nameof(strip));
        }

        var local = endedAt.ToLocalTime();
        var folder = Path.Combine(_root, local.ToString("yyyy-MM", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(
            folder,
            $"strip-{local.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{sessionId.ToString("N")[..8]}.png");
        await File.WriteAllBytesAsync(path, strip.Bytes, cancellationToken).ConfigureAwait(false);
        return path;
    }
}
