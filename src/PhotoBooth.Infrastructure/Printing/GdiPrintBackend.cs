using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using PhotoBooth.Core.Exceptions;
using PhotoBooth.Core.Printing;

namespace PhotoBooth.Infrastructure.Printing;

/// <summary>Prints through GDI+ (<see cref="PrintDocument"/>). Not covered by unit tests: see the PDF print check.</summary>
public sealed class GdiPrintBackend : IPrintBackend
{
    // GDI+ reports printer sizes in hundredths of an inch.
    private const double Hundredths = 100.0;

    public string? DefaultPrinterName
    {
        get
        {
            var settings = new PrinterSettings();
            return settings.IsValid ? settings.PrinterName : null;
        }
    }

    public IReadOnlyList<string> GetInstalledPrinters() => PrinterSettings.InstalledPrinters.Cast<string>().ToList();

    public IReadOnlyList<PaperOption> GetPapers(string printerName)
    {
        var settings = new PrinterSettings { PrinterName = printerName };
        return settings.PaperSizes
            .Cast<PaperSize>()
            .Select(p => new PaperOption(p.PaperName, p.Width / Hundredths, p.Height / Hundredths))
            .ToList();
    }

    public void Print(BackendPrintJob job, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(job.ImageBytes, writable: false);
        using var image = Image.FromStream(stream);
        using var document = new PrintDocument
        {
            DocumentName = job.DocumentName,
            PrintController = new StandardPrintController(), // no "Printing page 1 of 1" dialog on a kiosk
        };

        document.PrinterSettings.PrinterName = job.PrinterName;
        if (!document.PrinterSettings.IsValid)
        {
            throw new PrinterException($"Printer '{job.PrinterName}' is not available.");
        }

        document.PrinterSettings.Copies = 1;
        document.DefaultPageSettings.Landscape = false;
        document.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);

        if (job.OutputFile is { } outputFile)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outputFile)!);
            document.PrinterSettings.PrintToFile = true;
            document.PrinterSettings.PrintFileName = outputFile;
        }

        if (job.Paper is { } paper)
        {
            var match = document.PrinterSettings.PaperSizes
                .Cast<PaperSize>()
                .FirstOrDefault(p => p.PaperName == paper.Name
                    && Math.Abs(p.Width / Hundredths - paper.WidthInches) < 0.01
                    && Math.Abs(p.Height / Hundredths - paper.HeightInches) < 0.01);
            if (match is not null)
            {
                document.DefaultPageSettings.PaperSize = match;
            }
        }

        document.PrintPage += (_, e) =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                e.Cancel = true;
                return;
            }

            var graphics = e.Graphics ?? throw new PrinterException("The printer gave no drawing surface.");
            var page = e.PageBounds;
            var placement = PrintPlanner.Place(
                page.Width / Hundredths, page.Height / Hundredths, job.StripWidthInches, job.StripHeightInches);
            var area = placement.Area;

            // The drawing surface starts at the printable area; paper coordinates start at the paper's corner.
            graphics.TranslateTransform(-e.PageSettings.HardMarginX, -e.PageSettings.HardMarginY);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.DrawImage(
                image,
                new RectangleF(
                    (float)(area.X * Hundredths),
                    (float)(area.Y * Hundredths),
                    (float)(area.Width * Hundredths),
                    (float)(area.Height * Hundredths)));
            e.HasMorePages = false;
        };

        document.Print();
    }
}
