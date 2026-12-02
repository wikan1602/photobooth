using PhotoBooth.Core.Models;

namespace PhotoBooth.App.ViewModels;

/// <summary>A template the guest can pick on the choose screen.</summary>
public sealed record TemplateOption(string Id, string Name, int SlotCount)
{
    public string Caption => $"{SlotCount} photos";

    // Lists show (and UI Automation reads) the name, not the record dump.
    public override string ToString() => Name;
}

/// <summary>A filter the guest can pick, with a friendly name instead of the enum identifier.</summary>
public sealed record FilterOption(FilterType Value, string Name)
{
    public override string ToString() => Name;

    public static IReadOnlyList<FilterOption> All { get; } =
    [
        new(FilterType.None, "No filter"),
        new(FilterType.BlackAndWhite, "Black & white"),
        new(FilterType.Sepia, "Sepia"),
        new(FilterType.Vintage, "Vintage"),
    ];
}
