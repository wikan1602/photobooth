using PhotoBooth.Core.Printing;

namespace PhotoBooth.Tests;

public class PrintPlannerTests
{
    private static readonly PaperOption Strip = new("2x6", 2, 6);
    private static readonly PaperOption FourBySix = new("4x6", 4, 6);
    private static readonly PaperOption Letter = new("Letter", 8.5, 11);
    private static readonly PaperOption A4 = new("A4", 8.27, 11.69);

    [Fact]
    public void An_exact_2x6_paper_wins_over_bigger_ones()
    {
        var chosen = PrintPlanner.ChoosePaper([Letter, FourBySix, Strip], 2, 6);

        Assert.Equal(Strip, chosen);
    }

    [Fact]
    public void Without_an_exact_paper_the_smallest_one_that_holds_the_strip_is_used()
    {
        var chosen = PrintPlanner.ChoosePaper([Letter, A4, FourBySix], 2, 6);

        Assert.Equal(FourBySix, chosen);
    }

    [Fact]
    public void Drivers_that_round_the_size_a_little_still_count_as_exact()
    {
        var rounded = new PaperOption("Photo strip", 2.02, 6.01);

        Assert.Equal(rounded, PrintPlanner.ChoosePaper([Letter, rounded], 2, 6));
    }

    [Fact]
    public void Paper_that_is_too_small_is_never_chosen()
    {
        var label = new PaperOption("Label", 2, 4);

        Assert.Null(PrintPlanner.ChoosePaper([label], 2, 6));
    }

    [Fact]
    public void An_empty_list_and_nonsense_sizes_choose_nothing()
    {
        Assert.Null(PrintPlanner.ChoosePaper([], 2, 6));
        Assert.Null(PrintPlanner.ChoosePaper([new PaperOption("Broken", 0, 0), new PaperOption("Negative", -4, 6)], 2, 6));
    }

    [Fact]
    public void An_exact_page_is_filled_completely()
    {
        var placement = PrintPlanner.Place(2, 6, 2, 6);

        Assert.Equal(new InchRect(0, 0, 2, 6), placement.Area);
        Assert.False(placement.Scaled);
    }

    [Fact]
    public void A_bigger_page_gets_the_strip_at_true_size_in_the_middle()
    {
        var placement = PrintPlanner.Place(4, 6, 2, 6);

        Assert.Equal(new InchRect(1, 0, 2, 6), placement.Area);
        Assert.False(placement.Scaled);

        var letter = PrintPlanner.Place(8.5, 11, 2, 6).Area;
        Assert.Equal(3.25, letter.X, 6);
        Assert.Equal(2.5, letter.Y, 6);
        Assert.Equal(2, letter.Width, 6);
        Assert.Equal(6, letter.Height, 6);
    }

    [Fact]
    public void A_page_that_is_too_small_shrinks_the_strip_and_keeps_its_shape()
    {
        var placement = PrintPlanner.Place(2, 4, 2, 6);

        Assert.True(placement.Scaled);
        Assert.Equal(4.0 / 6.0 * 2, placement.Area.Width, 6);
        Assert.Equal(4, placement.Area.Height, 6);
        Assert.Equal((2 - placement.Area.Width) / 2, placement.Area.X, 6);
        Assert.Equal(0, placement.Area.Y, 6);
        Assert.Equal(2.0 / 6.0, placement.Area.Width / placement.Area.Height, 6);
    }

    [Theory]
    [InlineData(0, 6, 2, 6)]
    [InlineData(4, -1, 2, 6)]
    [InlineData(4, 6, 0, 6)]
    [InlineData(4, 6, 2, 0)]
    public void Sizes_must_be_positive(double pageW, double pageH, double stripW, double stripH)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PrintPlanner.Place(pageW, pageH, stripW, stripH));
    }
}
