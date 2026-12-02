// Draws the placeholder overlays and logos for the sample templates.
// Usage: dotnet run --project tools/TemplateAssetGenerator -- <path to the templates folder>
// Every shape is drawn here from scratch: no stock art, fonts or branded assets are used.

using SkiaSharp;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: TemplateAssetGenerator <templates folder>");
    return 1;
}

var root = Path.GetFullPath(args[0]);
const int W = 600, H = 1800;

Save("classic", "overlay.png", W, H, c =>
{
    using var outer = Stroke(new SKColor(0x2B, 0x2B, 0x2B), 6);
    using var inner = Stroke(new SKColor(0x2B, 0x2B, 0x2B), 2);
    c.DrawRoundRect(new SKRect(8, 8, W - 8, H - 8), 18, 18, outer);
    c.DrawRoundRect(new SKRect(16, 16, W - 16, H - 16), 12, 12, inner);
});

Save("classic", "logo.png", 240, 180, c =>
{
    using var body = Fill(new SKColor(0x2B, 0x2B, 0x2B));
    using var light = Fill(SKColors.White);
    using var accent = Fill(new SKColor(0xC9, 0x8B, 0x3D));
    c.DrawRoundRect(new SKRect(20, 40, 220, 170), 22, 22, body);
    c.DrawRoundRect(new SKRect(70, 18, 130, 50), 8, 8, body);
    c.DrawCircle(120, 105, 48, light);
    c.DrawCircle(120, 105, 36, body);
    c.DrawCircle(120, 105, 18, accent);
    c.DrawCircle(190, 66, 8, accent);
});

Save("film", "overlay.png", W, H, c =>
{
    using var hole = Fill(new SKColor(0xE8, 0xE8, 0xE8));
    for (var y = 22; y < H - 30; y += 56)
    {
        c.DrawRoundRect(new SKRect(20, y, 48, y + 34), 6, 6, hole);
        c.DrawRoundRect(new SKRect(W - 48, y, W - 20, y + 34), 6, 6, hole);
    }

    using var frame = Stroke(new SKColor(0xF2, 0xA9, 0x3B), 3);
    foreach (var y in new[] { 50, 404, 758, 1112 })
    {
        c.DrawRect(new SKRect(66, y - 4, 534, y + 334), frame);
    }
});

Save("film", "logo.png", 200, 200, c =>
{
    using var amber = Fill(new SKColor(0xF2, 0xA9, 0x3B));
    using var path = new SKPath();
    for (var i = 0; i < 10; i++)
    {
        var radius = i % 2 == 0 ? 92f : 38f;
        var angle = -Math.PI / 2 + i * Math.PI / 5;
        var point = new SKPoint(100 + (float)(radius * Math.Cos(angle)), 104 + (float)(radius * Math.Sin(angle)));
        if (i == 0) path.MoveTo(point); else path.LineTo(point);
    }

    path.Close();
    c.DrawPath(path, amber);
});

Save("sunset", "overlay.png", W, H, c =>
{
    using var soft = Fill(new SKColor(255, 255, 255, 70));
    using var strong = Fill(new SKColor(255, 255, 255, 120));
    var circles = new (float X, float Y, float R, bool Strong)[]
    {
        (18, 120, 10, true), (580, 300, 14, false), (14, 620, 8, false), (582, 860, 11, true),
        (20, 1180, 13, false), (578, 1420, 9, true), (60, 1520, 16, false), (540, 1760, 20, true),
        (110, 1770, 12, false), (300, 14, 9, false), (470, 1600, 12, false), (150, 1590, 7, true),
    };
    foreach (var (x, y, r, isStrong) in circles)
    {
        c.DrawCircle(x, y, r, isStrong ? strong : soft);
    }
});

Save("sunset", "logo.png", 220, 220, c =>
{
    using var sun = Fill(new SKColor(0xFF, 0xF1, 0xB8));
    using var ray = Stroke(new SKColor(0xFF, 0xF1, 0xB8), 10);
    ray.StrokeCap = SKStrokeCap.Round;
    c.DrawCircle(110, 110, 48, sun);
    for (var i = 0; i < 12; i++)
    {
        var a = i * Math.PI / 6;
        c.DrawLine(
            110 + (float)(66 * Math.Cos(a)), 110 + (float)(66 * Math.Sin(a)),
            110 + (float)(94 * Math.Cos(a)), 110 + (float)(94 * Math.Sin(a)),
            ray);
    }
});

Save("trio", "overlay.png", W, H, c =>
{
    using var dashed = Stroke(new SKColor(0x5F, 0xA0, 0x8A), 4);
    dashed.PathEffect = SKPathEffect.CreateDash([18f, 12f], 0);
    c.DrawRoundRect(new SKRect(12, 12, W - 12, H - 12), 28, 28, dashed);
});

Save("trio", "logo.png", 200, 180, c =>
{
    using var heart = Fill(new SKColor(0xE2, 0x6D, 0x7E));
    using var path = new SKPath();
    path.MoveTo(100, 160);
    path.CubicTo(10, 100, 12, 20, 70, 20);
    path.CubicTo(90, 20, 100, 38, 100, 48);
    path.CubicTo(100, 38, 110, 20, 130, 20);
    path.CubicTo(188, 20, 190, 100, 100, 160);
    path.Close();
    c.DrawPath(path, heart);
});

Console.WriteLine("Done.");
return 0;

void Save(string template, string file, int width, int height, Action<SKCanvas> draw)
{
    using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
    surface.Canvas.Clear(SKColors.Transparent);
    draw(surface.Canvas);
    using var image = surface.Snapshot();
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    var folder = Path.Combine(root, template);
    Directory.CreateDirectory(folder);
    var path = Path.Combine(folder, file);
    File.WriteAllBytes(path, data.ToArray());
    Console.WriteLine($"wrote {Path.GetRelativePath(root, path)} ({width}x{height})");
}

static SKPaint Fill(SKColor color) => new() { Color = color, IsAntialias = true, Style = SKPaintStyle.Fill };

static SKPaint Stroke(SKColor color, float width) =>
    new() { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width };
