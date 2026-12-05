using System.Globalization;
using System.IO;
using PhotoBooth.Infrastructure.Printing;

namespace PhotoBooth.App;

/// <summary>
/// Command-line switches:
/// <c>--fake</c> runs without hardware (test-pattern camera, simulated printer);
/// <c>--camera-index N</c> picks the OpenCV device index (default 0);
/// <c>--printer "name"</c> prints on that installed printer (default: the Windows default printer);
/// <c>--pdf-dir path</c> prints to PDF files in that folder (uses "Microsoft Print to PDF" unless --printer is given);
/// <c>--data-dir path</c> keeps settings, the PIN file and PDF prints there instead of under %LocalAppData%\PhotoBooth;
/// <c>--kiosk</c> runs fullscreen, always on top, without the developer panel.
/// An explicit <c>--printer</c> or <c>--pdf-dir</c> wins over <c>--fake</c>, so the fake camera can be used with real printing.
/// </summary>
public sealed record StartupOptions(
    bool FakeDevices,
    int CameraIndex,
    string? PrinterName,
    string? PdfDirectory,
    string? DataDirectory,
    IReadOnlyList<string> Warnings,
    bool Kiosk = false)
{
    public const string PdfPrinterName = "Microsoft Print to PDF";

    public bool UsesFakePrinter => FakeDevices && PrinterName is null && PdfDirectory is null;

    /// <summary>The printer to use, or null for the Windows default printer.</summary>
    public string? EffectivePrinterName => PrinterName ?? (PdfDirectory is not null ? PdfPrinterName : null);

    public string DataRoot => DataDirectory
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhotoBooth");

    public static StartupOptions Parse(IReadOnlyList<string> args)
    {
        var fake = false;
        var kiosk = false;
        var index = 0;
        string? printer = null;
        string? pdfDirectory = null;
        string? dataDirectory = null;
        var warnings = new List<string>();

        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--fake":
                    fake = true;
                    break;

                case "--kiosk":
                    kiosk = true;
                    break;

                case "--camera-index":
                    if (i + 1 < args.Count
                        && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
                    {
                        index = parsed;
                        i++;
                    }
                    else
                    {
                        warnings.Add("--camera-index needs a non-negative whole number; using 0.");
                    }

                    break;

                case "--printer":
                    printer = TakeValue(args, ref i, "--printer", warnings) ?? printer;
                    break;

                case "--pdf-dir":
                    pdfDirectory = TakeValue(args, ref i, "--pdf-dir", warnings) ?? pdfDirectory;
                    break;

                case "--data-dir":
                    dataDirectory = TakeValue(args, ref i, "--data-dir", warnings) ?? dataDirectory;
                    break;

                default:
                    warnings.Add($"Unknown argument ignored: {args[i]}");
                    break;
            }
        }

        if (pdfDirectory is not null && printer is not null && !PrinterOptions.IsFilePrinter(printer))
        {
            warnings.Add($"--pdf-dir only applies to '{PdfPrinterName}'; '{printer}' prints on paper.");
        }

        return new StartupOptions(fake, index, printer, pdfDirectory, dataDirectory, warnings, kiosk);
    }

    private static string? TakeValue(IReadOnlyList<string> args, ref int i, string name, List<string> warnings)
    {
        if (i + 1 < args.Count && !string.IsNullOrWhiteSpace(args[i + 1]) && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            i++;
            return args[i];
        }

        warnings.Add($"{name} needs a value; ignored.");
        return null;
    }
}
