// Prints one sample strip through the real SystemPrinterService + GDI+ backend and checks the output.
// With "Microsoft Print to PDF" (the default here) the result is a PDF whose page size and page count are verified.
//
//   dotnet run --project tools/PrintCheck -- templates <output-folder> ["Printer name"]
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;
using PhotoBooth.Infrastructure.Printing;
using PhotoBooth.Infrastructure.Rendering;
using PhotoBooth.Infrastructure.Templates;
using SkiaSharp;

var templatesRoot = args.Length > 0 ? args[0] : "templates";
var outputDirectory = Path.GetFullPath(args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "photobooth-printcheck"));
var printerName = args.Length > 2 ? args[2] : "Microsoft Print to PDF";

var repository = new JsonTemplateRepository(templatesRoot, NullLogger<JsonTemplateRepository>.Instance);
var renderer = new SkiaStripRenderer(repository, TimeProvider.System, NullLogger<SkiaStripRenderer>.Instance);
var strip = await renderer.RenderAsync(
    Enumerable.Range(0, 4).Select(Shot).ToList(), new StripSelection("classic", FilterType.None));
Console.WriteLine($"strip rendered: {strip.Width}x{strip.Height} {strip.Format}");

var printer = new SystemPrinterService(
    new PrinterOptions { PrinterName = printerName, OutputDirectory = outputDirectory },
    new GdiPrintBackend(), TimeProvider.System, NullLogger<SystemPrinterService>.Instance);

await printer.PrintAsync(new PrintJob(Guid.NewGuid(), strip, StripSpec.WidthInches, StripSpec.HeightInches, StripSpec.Dpi));

if (printer.LastOutputFile is not { } file)
{
    Console.WriteLine($"sent to '{printerName}' (no file to check)");
    return 0;
}

var bytes = await File.ReadAllBytesAsync(file);
var text = Encoding.Latin1.GetString(bytes);
var header = text.StartsWith("%PDF-", StringComparison.Ordinal);
var pages = Regex.Matches(text, @"/Type\s*/Page(?![a-zA-Z])").Count;
var box = Regex.Match(text, @"/MediaBox\s*\[\s*([\d.]+)\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)\s*\]");
Console.WriteLine($"file: {file} ({bytes.Length:N0} bytes)");
Console.WriteLine($"PDF header: {header}, pages: {pages}");
if (box.Success)
{
    var w = double.Parse(box.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture) - double.Parse(box.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    var h = double.Parse(box.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture) - double.Parse(box.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
    Console.WriteLine($"MediaBox: {w:0.##} x {h:0.##} pt = {w / 72:0.##} x {h / 72:0.##} in");
}
else
{
    Console.WriteLine("MediaBox: not found in plain text (object streams?)");
}

// Where is the strip on the page? Microsoft's PDF writer puts the image in a deflated content stream as
// "w 0 0 h x y cm /Image1 Do", scaled by a leading "0.75 0 0 -0.75 ... cm" (96 DPI pixels to points).
var placementOk = false;
foreach (var stream in InflatedStreams(bytes, text))
{
    var cms = Regex.Matches(stream, @"([-\d.]+) ([-\d.]+) ([-\d.]+) ([-\d.]+) ([-\d.]+) ([-\d.]+) cm");
    if (cms.Count < 2 || !stream.Contains("/Image1 Do", StringComparison.Ordinal))
    {
        continue;
    }

    var page = cms[0];
    var image = cms[^1];
    var scale = Num(page, 1);
    var imageWidth = Num(image, 1) * scale / 72;
    var imageHeight = Math.Abs(Num(image, 4)) * scale / 72;
    var left = Num(image, 5) * scale / 72;
    Console.WriteLine($"strip on the page: {imageWidth:0.##} x {imageHeight:0.##} in, {left:0.##} in from the left edge");
    placementOk = Math.Abs(imageWidth - StripSpec.WidthInches) < 0.05 && Math.Abs(imageHeight - StripSpec.HeightInches) < 0.05;
}

Console.WriteLine($"true size 2 x 6 in: {placementOk}");
return header && pages == 1 && placementOk ? 0 : 1;

static double Num(Match match, int group) => double.Parse(match.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);

static IEnumerable<string> InflatedStreams(byte[] bytes, string text)
{
    foreach (Match m in Regex.Matches(text, @"stream\r?\n"))
    {
        var start = m.Index + m.Length;
        var end = text.IndexOf("endstream", start, StringComparison.Ordinal);
        if (end - start < 4 || end - start > 20_000)
        {
            continue;
        }

        string? content = null;
        try
        {
            using var input = new MemoryStream(bytes, start + 2, end - start - 2); // skip the 2-byte zlib header
            using var deflate = new System.IO.Compression.DeflateStream(input, System.IO.Compression.CompressionMode.Decompress);
            using var reader = new StreamReader(deflate, Encoding.Latin1);
            content = reader.ReadToEnd();
        }
        catch (InvalidDataException)
        {
            // Not a deflated stream (an image, a font): nothing to inspect.
        }

        if (content is not null)
        {
            yield return content;
        }
    }
}

static ImageData Shot(int index)
{
    const int w = 1280, h = 720;
    SKColor[] tops = [new(70, 130, 220), new(250, 150, 90), new(60, 60, 130), new(120, 200, 190)];
    using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
    using var paint = new SKPaint
    {
        Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(w, h), [tops[index % 4], SKColors.White], null, SKShaderTileMode.Clamp),
    };
    surface.Canvas.DrawRect(0, 0, w, h, paint);
    using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
    using var image = surface.Snapshot();
    image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0);
    return new ImageData(bitmap.Bytes, w, h, ImageFormat.Bgra32);
}
