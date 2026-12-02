using System.Text.RegularExpressions;
using PhotoBooth.Core.Models;

namespace PhotoBooth.Core.Templates;

/// <summary>Checks a template without touching the file system. Returns human-readable problems; empty means valid.</summary>
public static partial class TemplateValidator
{
    private static readonly string[] AllowedImageExtensions = [".png", ".jpg", ".jpeg"];

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,39}$")]
    private static partial Regex IdPattern();

    public static IReadOnlyList<string> Validate(StripTemplate template)
    {
        var problems = new List<string>();

        if (!IdPattern().IsMatch(template.Id))
        {
            problems.Add("the id must be 1-40 characters: lower-case letters, digits and dashes");
        }

        if (string.IsNullOrWhiteSpace(template.Name))
        {
            problems.Add("the name is empty");
        }

        ValidateBackground(template.Background, problems);
        ValidateSlots(template, problems);

        if (template.Overlay is not null)
        {
            CheckAssetPath(template.Overlay, "overlay", problems);
        }

        if (template.Logo is { } logo)
        {
            CheckAssetPath(logo.Image, "logo image", problems);
            if (!new PixelRect(logo.X, logo.Y, logo.Width, logo.Height).IsInside(StripSpec.PixelWidth, StripSpec.PixelHeight))
            {
                problems.Add("the logo rectangle is empty or outside the 600x1800 canvas");
            }
        }

        for (var i = 0; i < template.TextLines.Count; i++)
        {
            ValidateTextLine(template.TextLines[i], i, problems);
        }

        return problems;
    }

    /// <summary>True for a relative path of plain folder/file names with a supported image extension.</summary>
    public static bool IsSafeAssetPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        var parts = path.Replace('\\', '/').Split('/');
        if (parts.Any(p => p.Length == 0 || p == "." || p == ".."))
        {
            return false;
        }

        return AllowedImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());
    }

    private static void ValidateBackground(BackgroundDefinition background, List<string> problems)
    {
        if (!ColorParser.TryParse(background.Color, out _))
        {
            problems.Add($"background colour '{background.Color}' is not valid");
        }

        if (background.GradientTo is not null && !ColorParser.TryParse(background.GradientTo, out _))
        {
            problems.Add($"background gradient colour '{background.GradientTo}' is not valid");
        }

        if (background.Image is not null)
        {
            CheckAssetPath(background.Image, "background image", problems);
        }
    }

    private static void ValidateSlots(StripTemplate template, List<string> problems)
    {
        var hasSlots = template.Slots is not null;
        var hasLayout = template.Layout is not null;
        if (hasSlots == hasLayout)
        {
            problems.Add("define exactly one of 'slots' and 'layout'");
            return;
        }

        if (template.SlotCount is < 3 or > 4)
        {
            problems.Add($"a strip needs 3 or 4 photo slots, not {template.SlotCount}");
            return;
        }

        var slots = LayoutEngine.ResolveSlots(template, out var problem);
        if (problem is not null)
        {
            problems.Add(problem);
            return;
        }

        foreach (var slot in slots)
        {
            var r = slot.Rect;
            if (r.Width < LayoutEngine.MinSlotSize || r.Height < LayoutEngine.MinSlotSize)
            {
                problems.Add($"slot {slot.Index + 1} is smaller than {LayoutEngine.MinSlotSize}px");
            }
            else if (!r.IsInside(StripSpec.PixelWidth, StripSpec.PixelHeight))
            {
                problems.Add($"slot {slot.Index + 1} is outside the 600x1800 canvas");
            }

            if (slot.CornerRadius < 0 || slot.CornerRadius > Math.Min(r.Width, r.Height) / 2)
            {
                problems.Add($"slot {slot.Index + 1} has an invalid corner radius");
            }
        }

        for (var i = 0; i < slots.Count; i++)
        {
            for (var j = i + 1; j < slots.Count; j++)
            {
                if (slots[i].Rect.Overlaps(slots[j].Rect))
                {
                    problems.Add($"slots {i + 1} and {j + 1} overlap");
                }
            }
        }
    }

    private static void ValidateTextLine(TextLineDefinition line, int index, List<string> problems)
    {
        var label = $"text line {index + 1}";
        if (string.IsNullOrWhiteSpace(line.Text))
        {
            problems.Add($"{label} is empty");
        }

        if (line.FontSize is < 8 or > 200)
        {
            problems.Add($"{label} has a font size outside 8-200");
        }

        if (!ColorParser.TryParse(line.Color, out _))
        {
            problems.Add($"{label} has an invalid colour '{line.Color}'");
        }

        if (line.Width <= 0 || line.X < 0 || line.X + line.Width > StripSpec.PixelWidth
            || line.Y < 0 || line.Y >= StripSpec.PixelHeight)
        {
            problems.Add($"{label} is outside the 600x1800 canvas");
        }

        if (string.IsNullOrWhiteSpace(line.FontFamily))
        {
            problems.Add($"{label} has no font family");
        }
    }

    private static void CheckAssetPath(string? path, string what, List<string> problems)
    {
        if (!IsSafeAssetPath(path))
        {
            problems.Add($"the {what} path '{path}' must be a relative .png/.jpg path inside the template folder");
        }
    }
}
