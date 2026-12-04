namespace PhotoBooth.Core.Printing;

/// <summary>A paper size a printer offers, in inches (portrait: width is the short side).</summary>
public sealed record PaperOption(string Name, double WidthInches, double HeightInches);

/// <summary>A rectangle on the page, in inches from the top-left corner of the paper.</summary>
public readonly record struct InchRect(double X, double Y, double Width, double Height);

/// <param name="Area">Where the strip is drawn.</param>
/// <param name="Scaled">True when the strip had to be shrunk to fit, so it is no longer printed at its true size.</param>
public sealed record PrintPlacement(InchRect Area, bool Scaled);

/// <summary>
/// Pure decisions for printing a strip: which paper to use and where to put the strip on it.
/// The GDI+ code in Infrastructure only carries these decisions out.
/// </summary>
public static class PrintPlanner
{
    /// <summary>Paper within this many inches of the strip's size counts as an exact fit (drivers round sizes).</summary>
    public const double Tolerance = 0.05;

    /// <summary>
    /// Picks the paper for a strip: an exact 2 x 6 in size if the printer has one, otherwise the smallest paper that
    /// still holds the strip at its true size. Null means "nothing suitable": use the driver's default paper.
    /// </summary>
    public static PaperOption? ChoosePaper(IReadOnlyList<PaperOption> papers, double stripWidthInches, double stripHeightInches)
    {
        ArgumentNullException.ThrowIfNull(papers);
        var usable = papers.Where(p => p.WidthInches > 0 && p.HeightInches > 0).ToList();

        var exact = usable
            .Where(p => IsExact(p.WidthInches, p.HeightInches, stripWidthInches, stripHeightInches))
            .OrderBy(p => Math.Abs(p.WidthInches - stripWidthInches) + Math.Abs(p.HeightInches - stripHeightInches))
            .FirstOrDefault();
        if (exact is not null)
        {
            return exact;
        }

        return usable
            .Where(p => p.WidthInches >= stripWidthInches - Tolerance && p.HeightInches >= stripHeightInches - Tolerance)
            .OrderBy(p => p.WidthInches * p.HeightInches)
            .FirstOrDefault();
    }

    /// <summary>
    /// Places the strip on a page: the whole page for an exact fit, centred at true size when the page is bigger,
    /// and shrunk (keeping the aspect ratio) and centred when the page is too small.
    /// </summary>
    public static PrintPlacement Place(double pageWidthInches, double pageHeightInches, double stripWidthInches, double stripHeightInches)
    {
        if (pageWidthInches <= 0 || pageHeightInches <= 0 || stripWidthInches <= 0 || stripHeightInches <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pageWidthInches), "Page and strip sizes must be positive.");
        }

        if (IsExact(pageWidthInches, pageHeightInches, stripWidthInches, stripHeightInches))
        {
            return new PrintPlacement(new InchRect(0, 0, pageWidthInches, pageHeightInches), Scaled: false);
        }

        var fits = stripWidthInches <= pageWidthInches + Tolerance && stripHeightInches <= pageHeightInches + Tolerance;
        var factor = fits ? 1.0 : Math.Min(pageWidthInches / stripWidthInches, pageHeightInches / stripHeightInches);
        var width = stripWidthInches * factor;
        var height = stripHeightInches * factor;

        return new PrintPlacement(
            new InchRect((pageWidthInches - width) / 2, (pageHeightInches - height) / 2, width, height),
            Scaled: !fits);
    }

    private static bool IsExact(double paperWidth, double paperHeight, double stripWidth, double stripHeight) =>
        Math.Abs(paperWidth - stripWidth) <= Tolerance && Math.Abs(paperHeight - stripHeight) <= Tolerance;
}
