using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Templates;
using SkiaSharp;

namespace PhotoBooth.Tests.Helpers;

public static class ImageHelpers
{
    /// <summary>A raw BGRA frame filled with one colour.</summary>
    public static ImageData Solid(byte r, byte g, byte b, int width = 64, int height = 48)
    {
        var bytes = new byte[width * height * 4];
        for (var i = 0; i < bytes.Length; i += 4)
        {
            bytes[i] = b;
            bytes[i + 1] = g;
            bytes[i + 2] = r;
            bytes[i + 3] = 255;
        }

        return new ImageData(bytes, width, height, ImageFormat.Bgra32);
    }

    /// <summary>A raw BGRA frame whose left half and right half have different colours.</summary>
    public static ImageData TwoHalves(SKColor left, SKColor right, int width, int height)
    {
        var bytes = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var c = x < width / 2 ? left : right;
                var i = (y * width + x) * 4;
                bytes[i] = c.Blue;
                bytes[i + 1] = c.Green;
                bytes[i + 2] = c.Red;
                bytes[i + 3] = 255;
            }
        }

        return new ImageData(bytes, width, height, ImageFormat.Bgra32);
    }

    public static byte[] Png(int width, int height, Action<SKCanvas> draw)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        draw(surface.Canvas);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public static byte[] SolidPng(int width, int height, SKColor color) => Png(width, height, c => c.Clear(color));

    public static SKBitmap Decode(ImageData image) =>
        SKBitmap.Decode(image.Bytes) ?? throw new InvalidOperationException("The image does not decode.");

    public static SKBitmap Decode(byte[] png) =>
        SKBitmap.Decode(png) ?? throw new InvalidOperationException("The PNG does not decode.");

    /// <summary>Asserts a pixel is the given colour, allowing a small tolerance per channel.</summary>
    public static void AssertPixel(SKBitmap bitmap, int x, int y, int r, int g, int b, int tolerance = 2)
    {
        var p = bitmap.GetPixel(x, y);
        Assert.True(
            Math.Abs(p.Red - r) <= tolerance && Math.Abs(p.Green - g) <= tolerance && Math.Abs(p.Blue - b) <= tolerance,
            $"pixel ({x},{y}) was ({p.Red},{p.Green},{p.Blue}) but expected about ({r},{g},{b})");
    }

    /// <summary>Counts pixels in a rectangle that are darker than the threshold.</summary>
    public static int CountDark(SKBitmap bitmap, PixelRect area, int threshold = 100)
    {
        var count = 0;
        for (var y = area.Y; y < area.Bottom; y++)
        {
            for (var x = area.X; x < area.Right; x++)
            {
                var p = bitmap.GetPixel(x, y);
                if (p.Red < threshold && p.Green < threshold && p.Blue < threshold)
                {
                    count++;
                }
            }
        }

        return count;
    }
}

/// <summary>A template repository held in memory, for renderer tests that need exact control over assets.</summary>
public sealed class InMemoryTemplateRepository : ITemplateRepository
{
    private readonly Dictionary<string, StripTemplate> _templates = new();
    private readonly Dictionary<(string Id, string Path), byte[]> _assets = new();

    public InMemoryTemplateRepository Add(StripTemplate template, params (string Path, byte[] Bytes)[] assets)
    {
        _templates[template.Id] = template;
        foreach (var (path, bytes) in assets)
        {
            _assets[(template.Id, path)] = bytes;
        }

        return this;
    }

    public Task<IReadOnlyList<StripTemplate>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<StripTemplate>>(_templates.Values.ToList());

    public Task<StripTemplate?> GetAsync(string id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_templates.GetValueOrDefault(id));

    public Task<byte[]> ReadAssetAsync(string templateId, string relativePath, CancellationToken cancellationToken = default) =>
        _assets.TryGetValue((templateId, relativePath), out var bytes)
            ? Task.FromResult(bytes)
            : throw new FileNotFoundException(relativePath);
}

/// <summary>A scratch folder that is deleted when the test ends.</summary>
public sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "photobooth-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Write(string relativePath, string content)
    {
        var full = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    public string Write(string relativePath, byte[] content)
    {
        var full = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, content);
        return full;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: a leftover temp folder must not fail a test.
        }
    }
}
