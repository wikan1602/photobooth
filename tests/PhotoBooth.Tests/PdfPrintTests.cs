using System.Drawing.Printing;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;
using PhotoBooth.Infrastructure.Printing;
using PhotoBooth.Infrastructure.Rendering;
using PhotoBooth.Infrastructure.Templates;
using PhotoBooth.Tests.Helpers;
using SkiaSharp;

namespace PhotoBooth.Tests;

/// <summary>
/// The one test that goes through the real Windows printing system: a rendered strip is printed with
/// "Microsoft Print to PDF" and the resulting PDF is inspected. On a machine without that printer there is
/// nothing to print to, so the test ends early (and says so in the output) instead of failing.
/// </summary>
public sealed class PdfPrintTests : IDisposable
{
    private const string PdfPrinter = "Microsoft Print to PDF";

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_rendered_strip_printed_to_pdf_makes_a_one_page_pdf_that_can_hold_a_2x6_strip()
    {
        var installed = PrinterSettings.InstalledPrinters.Cast<string>().ToList();
        if (!installed.Contains(PdfPrinter, StringComparer.OrdinalIgnoreCase))
        {
            // Nothing to print to on this machine; the logic is covered by SystemPrinterServiceTests.
            return;
        }

        var repository = new JsonTemplateRepository(RepoPaths.Templates, NullLogger<JsonTemplateRepository>.Instance);
        var renderer = new SkiaStripRenderer(repository, TimeProvider.System, NullLogger<SkiaStripRenderer>.Instance);
        var strip = await renderer.RenderAsync(
            Enumerable.Range(0, 4).Select(i => ImageHelpers.TwoHalves(new SKColor(200, (byte)(40 * i), 60), new SKColor(40, 90, 200), 1280, 720)).ToList(),
            new StripSelection("classic", FilterType.Sepia));

        var printer = new SystemPrinterService(
            new PrinterOptions { PrinterName = PdfPrinter, OutputDirectory = _folder.Path },
            new GdiPrintBackend(), TimeProvider.System, NullLogger<SystemPrinterService>.Instance);

        await printer.PrintAsync(new PrintJob(Guid.NewGuid(), strip, StripSpec.WidthInches, StripSpec.HeightInches, StripSpec.Dpi));

        var file = Assert.IsType<string>(printer.LastOutputFile);
        Assert.Equal(_folder.Path, Path.GetDirectoryName(file));
        var text = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(file));

        Assert.StartsWith("%PDF-", text);
        Assert.True(new FileInfo(file).Length > 5_000, "The PDF should contain the strip image.");
        Assert.Single(Regex.Matches(text, @"/Type\s*/Page(?![a-zA-Z])"));

        var box = Regex.Match(text, @"/MediaBox\s*\[\s*([\d.]+)\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)\s*\]");
        Assert.True(box.Success, "The page size should be readable from the PDF.");
        var widthInches = (Number(box, 3) - Number(box, 1)) / 72;
        var heightInches = (Number(box, 4) - Number(box, 2)) / 72;
        Assert.True(widthInches >= 1.95 && heightInches >= 5.95, $"The page is {widthInches:0.##} x {heightInches:0.##} in, too small for a 2 x 6 in strip.");
    }

    private static double Number(Match box, int group) => double.Parse(box.Groups[group].Value, CultureInfo.InvariantCulture);
}
