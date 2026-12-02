using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Exceptions;
using PhotoBooth.Core.Imaging;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Templates;
using SkiaSharp;

namespace PhotoBooth.Infrastructure.Rendering;

/// <summary>
/// Composes the final 600x1800 strip: background, photos (cropped to fill their slots and filtered), overlay,
/// logo and text, encoded as a PNG that declares 300 DPI. Layout maths comes from Core's
/// <see cref="LayoutEngine"/>; this class only draws.
/// </summary>
public sealed class SkiaStripRenderer : IStripRenderer
{
    private readonly ITemplateRepository _templates;
    private readonly TimeProvider _time;
    private readonly ILogger<SkiaStripRenderer> _logger;

    public SkiaStripRenderer(ITemplateRepository templates, TimeProvider time, ILogger<SkiaStripRenderer> logger)
    {
        _templates = templates;
        _time = time;
        _logger = logger;
    }

    public async Task<ImageData> RenderAsync(
        IReadOnlyList<ImageData> shots, StripSelection selection, CancellationToken cancellationToken = default)
    {
        var template = await _templates.GetAsync(selection.TemplateId, cancellationToken)
            ?? throw new InvalidTemplateException(selection.TemplateId, ["there is no template with this id"]);
        var layout = LayoutEngine.Compute(template, shots.Count, _time.GetLocalNow());
        var assets = await LoadAssetsAsync(template, cancellationToken);

        var clock = Stopwatch.StartNew();
        var png = await Task.Run(
            () => Compose(template, layout, shots, selection.Filter, assets, cancellationToken), cancellationToken);
        _logger.LogInformation(
            "Rendered strip '{Template}' with filter {Filter} in {Elapsed} ms ({Bytes} bytes)",
            template.Id, selection.Filter, clock.ElapsedMilliseconds, png.Length);

        return new ImageData(png, layout.Width, layout.Height, ImageFormat.Png);
    }

    private sealed record Assets(byte[]? Background, byte[]? Overlay, byte[]? Logo);

    private async Task<Assets> LoadAssetsAsync(StripTemplate template, CancellationToken ct)
    {
        async Task<byte[]?> Load(string? path) =>
            path is null ? null : await _templates.ReadAssetAsync(template.Id, path, ct);

        return new Assets(
            await Load(template.Background.Image),
            await Load(template.Overlay),
            await Load(template.Logo?.Image));
    }

    private static byte[] Compose(
        StripTemplate template,
        StripLayout layout,
        IReadOnlyList<ImageData> shots,
        FilterType filter,
        Assets assets,
        CancellationToken ct)
    {
        var info = new SKImageInfo(layout.Width, layout.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info) ?? throw new InvalidOperationException("Could not create a drawing surface.");
        var canvas = surface.Canvas;
        var canvasRect = new SKRect(0, 0, layout.Width, layout.Height);

        DrawBackground(canvas, template.Background, assets.Background, canvasRect);

        foreach (var slot in layout.Slots)
        {
            ct.ThrowIfCancellationRequested();
            DrawPhoto(canvas, shots[slot.Index], slot, filter);
        }

        if (assets.Overlay is not null)
        {
            using var overlay = DecodeImage(assets.Overlay, "overlay");
            canvas.DrawImage(overlay, canvasRect, HighQuality);
        }

        if (layout.Logo is { } logoRect && assets.Logo is not null)
        {
            using var logo = DecodeImage(assets.Logo, "logo");
            canvas.DrawImage(logo, ToSkRect(logoRect), HighQuality);
        }

        foreach (var text in layout.Texts)
        {
            DrawText(canvas, text);
        }

        canvas.Flush();
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return PngMetadata.WithDpi(data.ToArray(), StripSpec.Dpi);
    }

    private static SKSamplingOptions HighQuality => new(SKFilterMode.Linear, SKMipmapMode.Linear);

    private static void DrawBackground(SKCanvas canvas, BackgroundDefinition background, byte[]? imageBytes, SKRect canvasRect)
    {
        var from = ToSkColor(ColorParser.Parse(background.Color));
        using var paint = new SKPaint { IsAntialias = true };
        if (background.GradientTo is { } gradientTo)
        {
            paint.Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0),
                new SKPoint(0, canvasRect.Height),
                [from, ToSkColor(ColorParser.Parse(gradientTo))],
                null,
                SKShaderTileMode.Clamp);
        }
        else
        {
            paint.Color = from;
        }

        canvas.DrawRect(canvasRect, paint);

        if (imageBytes is not null)
        {
            using var image = DecodeImage(imageBytes, "background");
            var crop = CoverCrop.Compute(image.Width, image.Height, (int)canvasRect.Width, (int)canvasRect.Height);
            canvas.DrawImage(image, ToSkRect(crop), canvasRect, HighQuality, null);
        }
    }

    private static void DrawPhoto(SKCanvas canvas, ImageData shot, SlotLayout slot, FilterType filter)
    {
        var rect = slot.Rect;
        using var source = ToImage(shot);
        var crop = CoverCrop.Compute(source.Width, source.Height, rect.Width, rect.Height);

        // Scale the crop into a slot-sized tile first, so the filter runs on the pixels that will be printed.
        using var tile = new SKBitmap(new SKImageInfo(rect.Width, rect.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var tileCanvas = new SKCanvas(tile))
        {
            tileCanvas.Clear(SKColors.Black);
            tileCanvas.DrawImage(source, ToSkRect(crop), new SKRect(0, 0, rect.Width, rect.Height), HighQuality, null);
        }

        if (filter != FilterType.None)
        {
            if (tile.RowBytes != rect.Width * 4)
            {
                throw new InvalidOperationException("Unexpected bitmap row padding.");
            }

            PixelFilters.Apply(filter, tile.GetPixelSpan(), rect.Width, rect.Height);
        }

        canvas.Save();
        if (slot.CornerRadius > 0)
        {
            using var clip = new SKRoundRect(ToSkRect(rect), slot.CornerRadius);
            canvas.ClipRoundRect(clip, SKClipOperation.Intersect, antialias: true);
        }

        using var tileImage = SKImage.FromBitmap(tile);
        canvas.DrawImage(tileImage, rect.X, rect.Y, new SKSamplingOptions(SKFilterMode.Nearest), null);
        canvas.Restore();
    }

    private static void DrawText(SKCanvas canvas, PlacedText placed)
    {
        var line = placed.Line;
        var color = ColorParser.Parse(line.Color);
        using var typeface = SKTypeface.FromFamilyName(line.FontFamily, line.Bold ? SKFontStyle.Bold : SKFontStyle.Normal);
        using var font = new SKFont(typeface, line.FontSize);

        // Shrink long text (down to half size) so it fits its box instead of running off the strip.
        var size = (float)line.FontSize;
        while (font.MeasureText(placed.Text) > placed.Width && size > line.FontSize / 2f)
        {
            size -= 1f;
            font.Size = size;
        }

        var (x, align) = line.Align switch
        {
            TextAlign.Left => (placed.X, SKTextAlign.Left),
            TextAlign.Right => (placed.X + placed.Width, SKTextAlign.Right),
            _ => (placed.X + placed.Width / 2f, SKTextAlign.Center),
        };

        using var paint = new SKPaint { Color = ToSkColor(color), IsAntialias = true };
        var baseline = placed.Y - font.Metrics.Ascent;
        canvas.Save();
        canvas.ClipRect(new SKRect(placed.X, placed.Y - 4, placed.X + placed.Width, placed.Y + size * 1.6f));
        canvas.DrawText(placed.Text, x, baseline, align, font, paint);
        canvas.Restore();
    }

    private static SKImage ToImage(ImageData shot)
    {
        if (shot.Format == ImageFormat.Bgra32)
        {
            if (shot.Bytes.Length != shot.Width * shot.Height * 4)
            {
                throw new ArgumentException("The raw shot has the wrong number of bytes for its size.", nameof(shot));
            }

            using var bitmap = new SKBitmap(new SKImageInfo(shot.Width, shot.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            Marshal.Copy(shot.Bytes, 0, bitmap.GetPixels(), shot.Bytes.Length);
            return SKImage.FromBitmap(bitmap);
        }

        return DecodeImage(shot.Bytes, "shot");
    }

    private static SKImage DecodeImage(byte[] bytes, string what) =>
        SKImage.FromEncodedData(bytes) ?? throw new InvalidOperationException($"The {what} image could not be decoded.");

    private static SKRect ToSkRect(PixelRect r) => new(r.X, r.Y, r.Right, r.Bottom);

    private static SKColor ToSkColor(ArgbColor c) => new(c.R, c.G, c.B, c.A);
}
