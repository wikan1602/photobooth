namespace PhotoBooth.Core.Templates;

public enum TextAlign
{
    Left,
    Center,
    Right,
}

/// <summary>A photo position, in pixels on the 600x1800 canvas.</summary>
public sealed record SlotDefinition
{
    public int X { get; init; }

    public int Y { get; init; }

    public int Width { get; init; }

    public int Height { get; init; }

    public int CornerRadius { get; init; }
}

/// <summary>
/// Evenly stacked, equal-width photo slots. The slot area runs from <c>Margin + TopReserve</c> down to
/// <c>1800 - BottomReserve</c>, is <c>600 - 2 * Margin</c> wide, and has <c>Gap</c> pixels between slots.
/// </summary>
public sealed record AutoLayoutDefinition
{
    public int Count { get; init; } = 4;

    public int Margin { get; init; } = 30;

    public int Gap { get; init; } = 24;

    public int TopReserve { get; init; }

    public int BottomReserve { get; init; } = 300;

    public int CornerRadius { get; init; }
}

public sealed record BackgroundDefinition
{
    /// <summary>#RGB, #RRGGBB or #AARRGGBB.</summary>
    public string Color { get; init; } = "#FFFFFF";

    /// <summary>When set, the background is a top-to-bottom gradient from <see cref="Color"/> to this colour.</summary>
    public string? GradientTo { get; init; }

    /// <summary>Optional image (relative to the template folder), scaled to cover the canvas. Drawn over the colour.</summary>
    public string? Image { get; init; }
}

public sealed record LogoDefinition
{
    public string Image { get; init; } = string.Empty;

    public int X { get; init; }

    public int Y { get; init; }

    public int Width { get; init; }

    public int Height { get; init; }
}

public sealed record TextLineDefinition
{
    /// <summary>Plain text. <c>{date}</c> and <c>{time}</c> are replaced when the strip is rendered.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Left edge of the text box.</summary>
    public int X { get; init; }

    /// <summary>Top edge of the text line.</summary>
    public int Y { get; init; }

    /// <summary>Width of the text box; text is aligned inside it and shrunk to fit if needed.</summary>
    public int Width { get; init; } = 600;

    public int FontSize { get; init; } = 40;

    public string Color { get; init; } = "#000000";

    public TextAlign Align { get; init; } = TextAlign.Center;

    public bool Bold { get; init; }

    public string FontFamily { get; init; } = "Segoe UI";
}

/// <summary>A strip layout loaded from a JSON file. Exactly one of <see cref="Slots"/> and <see cref="Layout"/> is set.</summary>
public sealed record StripTemplate
{
    /// <summary>Lower-case letters, digits and dashes; also the template's folder name.</summary>
    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public BackgroundDefinition Background { get; init; } = new();

    public IReadOnlyList<SlotDefinition>? Slots { get; init; }

    public AutoLayoutDefinition? Layout { get; init; }

    /// <summary>A transparent PNG frame drawn over the photos (and under the logo and text).</summary>
    public string? Overlay { get; init; }

    public LogoDefinition? Logo { get; init; }

    public IReadOnlyList<TextLineDefinition> TextLines { get; init; } = [];

    /// <summary>How many photos this template needs.</summary>
    public int SlotCount => Slots?.Count ?? Layout?.Count ?? 0;
}
