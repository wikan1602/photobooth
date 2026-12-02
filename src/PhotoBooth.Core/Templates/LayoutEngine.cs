using System.Globalization;
using PhotoBooth.Core.Exceptions;
using PhotoBooth.Core.Models;

namespace PhotoBooth.Core.Templates;

public sealed record SlotLayout(int Index, PixelRect Rect, int CornerRadius);

public sealed record PlacedText(TextLineDefinition Line, string Text, int X, int Y, int Width);

/// <summary>Everything a renderer needs to know about where things go, in whole pixels on the strip canvas.</summary>
public sealed record StripLayout(
    int Width,
    int Height,
    IReadOnlyList<SlotLayout> Slots,
    PixelRect? Logo,
    IReadOnlyList<PlacedText> Texts);

/// <summary>
/// Turns a <see cref="StripTemplate"/> into concrete pixel positions. Pure geometry: no drawing, no files.
/// </summary>
public static class LayoutEngine
{
    public const int MinSlotSize = 50;

    public static StripLayout Compute(StripTemplate template, int shotCount, DateTimeOffset now)
    {
        var problems = TemplateValidator.Validate(template).ToList();
        if (problems.Count == 0 && template.SlotCount != shotCount)
        {
            problems.Add($"it has {template.SlotCount} photo slots but {shotCount} photos were taken");
        }

        if (problems.Count > 0)
        {
            throw new InvalidTemplateException(template.Id, problems);
        }

        var slots = ResolveSlots(template, out _)
            .Select((s, i) => new SlotLayout(i, s.Rect, s.CornerRadius))
            .ToList();

        PixelRect? logo = template.Logo is { } l ? new PixelRect(l.X, l.Y, l.Width, l.Height) : null;
        var texts = template.TextLines
            .Select(t => new PlacedText(t, ResolveText(t.Text, now), t.X, t.Y, t.Width))
            .ToList();

        return new StripLayout(StripSpec.PixelWidth, StripSpec.PixelHeight, slots, logo, texts);
    }

    /// <summary>
    /// Slot rectangles for a template, whether they were written out or generated from an auto layout.
    /// Returns an empty list and sets <paramref name="problem"/> when the auto layout cannot fit.
    /// </summary>
    public static IReadOnlyList<SlotLayout> ResolveSlots(StripTemplate template, out string? problem)
    {
        problem = null;

        if (template.Slots is { } explicitSlots)
        {
            return explicitSlots
                .Select((s, i) => new SlotLayout(i, new PixelRect(s.X, s.Y, s.Width, s.Height), s.CornerRadius))
                .ToList();
        }

        if (template.Layout is { } auto)
        {
            return ResolveAutoLayout(auto, out problem);
        }

        problem = "it defines neither 'slots' nor 'layout'";
        return [];
    }

    /// <summary>
    /// Splits the vertical space into <c>Count</c> equal slots. When the height does not divide evenly, the
    /// leftover pixels go one each to the first slots, so the stack always fills the area exactly.
    /// </summary>
    public static IReadOnlyList<SlotLayout> ResolveAutoLayout(AutoLayoutDefinition auto, out string? problem)
    {
        problem = null;
        var x = auto.Margin;
        var width = StripSpec.PixelWidth - 2 * auto.Margin;
        var top = auto.Margin + auto.TopReserve;
        var bottom = StripSpec.PixelHeight - auto.BottomReserve;
        var available = bottom - top - (auto.Count - 1) * auto.Gap;

        if (auto.Count <= 0 || auto.Margin < 0 || auto.Gap < 0 || auto.TopReserve < 0 || auto.BottomReserve < 0)
        {
            problem = "the auto layout has a negative or zero value";
            return [];
        }

        if (width < MinSlotSize || available < auto.Count * MinSlotSize)
        {
            problem = $"the auto layout leaves less than {MinSlotSize}px for each photo";
            return [];
        }

        var baseHeight = available / auto.Count;
        var remainder = available % auto.Count;
        var slots = new List<SlotLayout>(auto.Count);
        var y = top;
        for (var i = 0; i < auto.Count; i++)
        {
            var height = baseHeight + (i < remainder ? 1 : 0);
            slots.Add(new SlotLayout(i, new PixelRect(x, y, width, height), auto.CornerRadius));
            y += height + auto.Gap;
        }

        return slots;
    }

    public static string ResolveText(string text, DateTimeOffset now) => text
        .Replace("{date}", now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("{time}", now.ToString("HH:mm", CultureInfo.InvariantCulture), StringComparison.Ordinal);
}
