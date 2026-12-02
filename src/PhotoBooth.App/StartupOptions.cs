using System.Globalization;

namespace PhotoBooth.App;

/// <summary>
/// Command-line switches: <c>--fake</c> runs without a webcam (test-pattern camera) and
/// <c>--camera-index N</c> picks the OpenCV device index (default 0).
/// </summary>
public sealed record StartupOptions(bool FakeDevices, int CameraIndex, IReadOnlyList<string> Warnings)
{
    public static StartupOptions Parse(IReadOnlyList<string> args)
    {
        var fake = false;
        var index = 0;
        var warnings = new List<string>();

        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--fake":
                    fake = true;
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

                default:
                    warnings.Add($"Unknown argument ignored: {args[i]}");
                    break;
            }
        }

        return new StartupOptions(fake, index, warnings);
    }
}
