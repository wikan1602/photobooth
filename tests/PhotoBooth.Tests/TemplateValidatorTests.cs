using PhotoBooth.Core.Templates;

namespace PhotoBooth.Tests;

public class TemplateValidatorTests
{
    private static StripTemplate Valid() => Templates.Auto(4);

    private static IReadOnlyList<string> Problems(StripTemplate t) => TemplateValidator.Validate(t);

    [Fact]
    public void A_plain_template_is_valid()
    {
        Assert.Empty(Problems(Valid()));
    }

    [Fact]
    public void A_fully_loaded_template_is_valid()
    {
        var template = Valid() with
        {
            Background = new BackgroundDefinition { Color = "#FFF", GradientTo = "#80112233", Image = "bg/back.jpg" },
            Overlay = "overlay.png",
            Logo = new LogoDefinition { Image = "logo.png", X = 240, Y = 1520, Width = 120, Height = 90 },
            TextLines = [new TextLineDefinition { Text = "Hi", Y = 1600, Color = "#aabbcc" }],
        };

        Assert.Empty(Problems(template));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Has Space")]
    [InlineData("UPPER")]
    [InlineData("-leading-dash")]
    [InlineData("under_score")]
    [InlineData("../escape")]
    public void Ids_must_be_simple_folder_names(string id)
    {
        Assert.Contains(Problems(Valid() with { Id = id }), p => p.Contains("id", StringComparison.Ordinal));
    }

    [Fact]
    public void A_name_is_required()
    {
        Assert.Contains(Problems(Valid() with { Name = "  " }), p => p.Contains("name", StringComparison.Ordinal));
    }

    [Fact]
    public void Exactly_one_of_slots_and_layout_is_required()
    {
        var neither = Valid() with { Layout = null };
        var both = Valid() with { Slots = [new SlotDefinition { X = 0, Y = 0, Width = 100, Height = 100 }] };

        Assert.Contains(Problems(neither), p => p.Contains("exactly one", StringComparison.Ordinal));
        Assert.Contains(Problems(both), p => p.Contains("exactly one", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(0)]
    public void A_strip_needs_three_or_four_slots(int count)
    {
        Assert.Contains(Problems(Templates.Auto(count)), p => p.Contains("3 or 4", StringComparison.Ordinal));
    }

    [Fact]
    public void Slots_must_not_overlap()
    {
        var template = Templates.Explicit(
            new SlotDefinition { X = 30, Y = 30, Width = 540, Height = 400 },
            new SlotDefinition { X = 30, Y = 400, Width = 540, Height = 400 },
            new SlotDefinition { X = 30, Y = 900, Width = 540, Height = 400 });

        Assert.Contains(Problems(template), p => p.Contains("slots 1 and 2 overlap", StringComparison.Ordinal));
    }

    [Fact]
    public void Slots_that_only_touch_are_fine()
    {
        var template = Templates.Explicit(
            new SlotDefinition { X = 30, Y = 30, Width = 540, Height = 400 },
            new SlotDefinition { X = 30, Y = 430, Width = 540, Height = 400 },
            new SlotDefinition { X = 30, Y = 830, Width = 540, Height = 400 });

        Assert.Empty(Problems(template));
    }

    [Theory]
    [InlineData(-1, 30, 540, 400)]
    [InlineData(30, -5, 540, 400)]
    [InlineData(100, 30, 540, 400)]
    [InlineData(30, 1500, 540, 400)]
    public void Slots_must_stay_inside_the_canvas(int x, int y, int w, int h)
    {
        var template = Templates.Explicit(
            new SlotDefinition { X = x, Y = y, Width = w, Height = h },
            new SlotDefinition { X = 30, Y = 500, Width = 100, Height = 100 },
            new SlotDefinition { X = 30, Y = 700, Width = 100, Height = 100 });

        Assert.Contains(Problems(template), p => p.Contains("outside", StringComparison.Ordinal));
    }

    [Fact]
    public void Tiny_slots_are_rejected()
    {
        var template = Templates.Explicit(
            new SlotDefinition { X = 30, Y = 30, Width = 20, Height = 400 },
            new SlotDefinition { X = 30, Y = 500, Width = 100, Height = 100 },
            new SlotDefinition { X = 30, Y = 700, Width = 100, Height = 100 });

        Assert.Contains(Problems(template), p => p.Contains("smaller than", StringComparison.Ordinal));
    }

    [Fact]
    public void A_corner_radius_bigger_than_half_the_slot_is_rejected()
    {
        Assert.Contains(Problems(Templates.Auto(4, cornerRadius: 9999)), p => p.Contains("corner radius", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("red")]
    [InlineData("#12")]
    [InlineData("#GGGGGG")]
    [InlineData("123456")]
    public void Bad_background_colours_are_rejected(string color)
    {
        var template = Valid() with { Background = new BackgroundDefinition { Color = color } };

        Assert.Contains(Problems(template), p => p.Contains("background colour", StringComparison.Ordinal));
    }

    [Fact]
    public void A_bad_gradient_colour_is_rejected()
    {
        var template = Valid() with { Background = new BackgroundDefinition { GradientTo = "nope" } };

        Assert.Contains(Problems(template), p => p.Contains("gradient", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("overlay.png", true)]
    [InlineData("art/overlay.PNG", true)]
    [InlineData("photo.jpeg", true)]
    [InlineData("a\\b.jpg", true)]
    [InlineData("../overlay.png", false)]
    [InlineData("a/../b.png", false)]
    [InlineData("/etc/overlay.png", false)]
    [InlineData("C:\\temp\\overlay.png", false)]
    [InlineData("C:overlay.png", false)]
    [InlineData("overlay.exe", false)]
    [InlineData("overlay", false)]
    [InlineData("", false)]
    [InlineData("a//b.png", false)]
    public void Asset_paths_must_be_relative_images_inside_the_template_folder(string path, bool safe)
    {
        Assert.Equal(safe, TemplateValidator.IsSafeAssetPath(path));
    }

    [Fact]
    public void Unsafe_overlay_and_logo_paths_are_reported()
    {
        var template = Valid() with
        {
            Overlay = "../../secret.png",
            Logo = new LogoDefinition { Image = "x.exe", X = 0, Y = 0, Width = 10, Height = 10 },
        };

        var problems = Problems(template);

        Assert.Contains(problems, p => p.Contains("overlay", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("logo image", StringComparison.Ordinal));
    }

    [Fact]
    public void A_logo_outside_the_canvas_is_rejected()
    {
        var template = Valid() with { Logo = new LogoDefinition { Image = "l.png", X = 550, Y = 1500, Width = 120, Height = 90 } };

        Assert.Contains(Problems(template), p => p.Contains("logo rectangle", StringComparison.Ordinal));
    }

    [Fact]
    public void Text_lines_are_checked()
    {
        var template = Valid() with
        {
            TextLines =
            [
                new TextLineDefinition { Text = "", Y = 100 },
                new TextLineDefinition { Text = "big", Y = 100, FontSize = 500 },
                new TextLineDefinition { Text = "colour", Y = 100, Color = "blue" },
                new TextLineDefinition { Text = "wide", X = 100, Width = 600, Y = 100 },
                new TextLineDefinition { Text = "low", Y = 1800 },
                new TextLineDefinition { Text = "font", Y = 100, FontFamily = " " },
            ],
        };

        var problems = Problems(template);

        Assert.Contains(problems, p => p.Contains("text line 1 is empty", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("text line 2 has a font size", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("text line 3 has an invalid colour", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("text line 4 is outside", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("text line 5 is outside", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("text line 6 has no font family", StringComparison.Ordinal));
    }

    [Fact]
    public void Several_problems_are_all_reported_together()
    {
        var template = Valid() with { Id = "BAD", Name = "", Overlay = "x.exe" };

        Assert.True(Problems(template).Count >= 3);
    }
}
