namespace PhotoBooth.Core.Models;

public enum FilterType
{
    None,
    BlackAndWhite,
    Sepia,
    Vintage,
}

/// <summary>The guest's choice on the "choose template and filter" screen.</summary>
public sealed record StripSelection(string TemplateId, FilterType Filter);
