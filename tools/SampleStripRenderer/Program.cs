// Renders docs/samples/templates.png and docs/samples/filters.png.
// The "photos" are scenes drawn here in code, so the samples contain no real people and no third-party images.
//
//   dotnet run --project tools/SampleStripRenderer -- templates docs/samples
using Microsoft.Extensions.Logging.Abstractions;
using PhotoBooth.Core.Models;
using PhotoBooth.Infrastructure.Rendering;
using PhotoBooth.Infrastructure.Templates;
using SkiaSharp;

var templatesRoot = args.Length > 0 ? args[0] : "templates";
var outputRoot = args.Length > 1 ? args[1] : Path.Combine("docs", "samples");
Directory.CreateDirectory(outputRoot);

var repository = new JsonTemplateRepository(templatesRoot, NullLogger<JsonTemplateRepository>.Instance);
var renderer = new SkiaStripRenderer(
    repository,
    new FixedTime(new DateTimeOffset(2026, 12, 2, 19, 45, 0, TimeSpan.FromHours(7))),
    NullLogger<SkiaStripRenderer>.Instance);

var templates = await repository.GetAllAsync();
foreach (var error in repository.LoadErrors)
{
    Console.Error.WriteLine($"template skipped: {error}");
}

// One strip per template, no filter.
var templateStrips = new List<(string Label, byte[] Png)>();
foreach (var template in templates)
{
    var strip = await renderer.RenderAsync(Scenes(template.SlotCount), new StripSelection(template.Id, FilterType.None));
    templateStrips.Add((template.Name, strip.Bytes));
}

SaveSheet(Path.Combine(outputRoot, "templates.png"), templateStrips);

// One template, every filter.
var filterStrips = new List<(string Label, byte[] Png)>();
foreach (var filter in Enum.GetValues<FilterType>())
{
    var strip = await renderer.RenderAsync(Scenes(4), new StripSelection("classic", filter));
    filterStrips.Add((filter.ToString(), strip.Bytes));
}

SaveSheet(Path.Combine(outputRoot, "filters.png"), filterStrips);
Console.WriteLine($"wrote {Path.GetFullPath(outputRoot)}");

// ---------------------------------------------------------------------------------------------

static IReadOnlyList<ImageData> Scenes(int count) =>
    Enumerable.Range(0, count).Select(Scene).ToList();

/// <summary>A drawn 1280x720 landscape; each shot has a different sky and sun position.</summary>
static ImageData Scene(int index)
{
    const int w = 1280, h = 720;
    SKColor[] skyTop = [new(70, 130, 220), new(250, 150, 90), new(60, 60, 130), new(120, 200, 190)];
    SKColor[] skyBottom = [new(190, 225, 250), new(255, 220, 150), new(220, 140, 170), new(230, 245, 210)];

    using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
    var canvas = surface.Canvas;

    using (var sky = new SKPaint())
    {
        sky.Shader = SKShader.CreateLinearGradient(
            new SKPoint(0, 0), new SKPoint(0, h), [skyTop[index % 4], skyBottom[index % 4]], null, SKShaderTileMode.Clamp);
        canvas.DrawRect(0, 0, w, h, sky);
    }

    using var paint = new SKPaint { IsAntialias = true };
    paint.Color = new SKColor(255, 244, 200);
    canvas.DrawCircle(220 + index * 260, 190 + (index % 2) * 40, 90, paint);

    paint.Color = new SKColor(60, 110, 80);
    using (var far = new SKPath())
    {
        far.MoveTo(0, 520);
        far.CubicTo(250, 380, 520, 560, 800, 430);
        far.CubicTo(980, 360, 1150, 470, 1280, 410);
        far.LineTo(1280, 720);
        far.LineTo(0, 720);
        far.Close();
        canvas.DrawPath(far, paint);
    }

    paint.Color = new SKColor(35, 80, 60);
    using (var near = new SKPath())
    {
        near.MoveTo(0, 640);
        near.CubicTo(300, 540, 640, 700, 960, 590);
        near.CubicTo(1100, 545, 1200, 600, 1280, 570);
        near.LineTo(1280, 720);
        near.LineTo(0, 720);
        near.Close();
        canvas.DrawPath(near, paint);
    }

    using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
    using var image = surface.Snapshot();
    image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0);
    return new ImageData(bitmap.Bytes, w, h, ImageFormat.Bgra32);
}

static void SaveSheet(string path, IReadOnlyList<(string Label, byte[] Png)> strips)
{
    const int pad = 36, labelHeight = 70, scaleDivisor = 2; // strips are drawn at half size: 300x900
    var stripW = StripSpec.PixelWidth / scaleDivisor;
    var stripH = StripSpec.PixelHeight / scaleDivisor;
    var width = pad + strips.Count * (stripW + pad);
    var height = pad + stripH + labelHeight + pad / 2;

    using var surface = SKSurface.Create(new SKImageInfo(width, height));
    var canvas = surface.Canvas;
    canvas.Clear(new SKColor(32, 34, 40));

    using var font = new SKFont(SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold), 30);
    using var text = new SKPaint { Color = new SKColor(235, 235, 235), IsAntialias = true };

    for (var i = 0; i < strips.Count; i++)
    {
        var x = pad + i * (stripW + pad);
        using var image = SKImage.FromEncodedData(strips[i].Png);
        canvas.DrawImage(
            image, new SKRect(x, pad, x + stripW, pad + stripH), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        canvas.DrawText(strips[i].Label, x + stripW / 2f, pad + stripH + 44, SKTextAlign.Center, font, text);
    }

    using var data = surface.Snapshot().Encode(SKEncodedImageFormat.Png, 100);
    File.WriteAllBytes(path, data.ToArray());
}

internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.CreateCustomTimeZone("fixed", now.Offset, "fixed", "fixed");
}
