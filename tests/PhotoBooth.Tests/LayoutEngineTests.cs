using PhotoBooth.Core.Exceptions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Templates;

namespace PhotoBooth.Tests;

public class LayoutEngineTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 19, 45, 0, TimeSpan.FromHours(7));

    // ------------------------------------------------------------------ canvas

    [Fact]
    public void The_strip_is_two_by_six_inches_at_300_dpi()
    {
        Assert.Equal(600, StripSpec.PixelWidth);
        Assert.Equal(1800, StripSpec.PixelHeight);
        Assert.Equal(StripSpec.WidthInches * StripSpec.Dpi, StripSpec.PixelWidth);
        Assert.Equal(StripSpec.HeightInches * StripSpec.Dpi, StripSpec.PixelHeight);
    }

    [Fact]
    public void Layout_always_reports_the_full_canvas_size()
    {
        var layout = LayoutEngine.Compute(Templates.Auto(4), 4, Now);

        Assert.Equal(600, layout.Width);
        Assert.Equal(1800, layout.Height);
    }

    // ------------------------------------------------------------------ auto layout

    [Fact]
    public void Auto_layout_gives_exact_slot_positions_for_the_classic_numbers()
    {
        // 4 slots, margin 30, gap 20, bottom reserve 300: 1470px of height minus 60px of gaps = 1410px,
        // which is 352.5 per slot, so the first two slots get one extra pixel.
        var slots = LayoutEngine.Compute(Templates.Auto(4, margin: 30, gap: 20, bottomReserve: 300), 4, Now).Slots;

        Assert.Equal(new PixelRect(30, 30, 540, 353), slots[0].Rect);
        Assert.Equal(new PixelRect(30, 403, 540, 353), slots[1].Rect);
        Assert.Equal(new PixelRect(30, 776, 540, 352), slots[2].Rect);
        Assert.Equal(new PixelRect(30, 1148, 540, 352), slots[3].Rect);
    }

    [Theory]
    [InlineData(3, 36, 28, 0, 340)]
    [InlineData(3, 30, 20, 0, 300)]
    [InlineData(4, 30, 24, 0, 300)]
    [InlineData(4, 0, 0, 0, 0)]
    [InlineData(4, 40, 33, 100, 211)]
    public void Auto_layout_fills_the_area_exactly_without_overlap(int count, int margin, int gap, int top, int bottom)
    {
        var slots = LayoutEngine.Compute(Templates.Auto(count, margin, gap, bottom, top), count, Now).Slots;

        Assert.Equal(count, slots.Count);
        Assert.Equal(margin + top, slots[0].Rect.Y);
        Assert.Equal(1800 - bottom, slots[^1].Rect.Bottom);
        for (var i = 0; i < count; i++)
        {
            Assert.Equal(margin, slots[i].Rect.X);
            Assert.Equal(600 - 2 * margin, slots[i].Rect.Width);
            Assert.Equal(i, slots[i].Index);
            if (i > 0)
            {
                Assert.Equal(gap, slots[i].Rect.Y - slots[i - 1].Rect.Bottom);
            }
        }

        // Equal within one pixel: leftover pixels are spread over the first slots.
        Assert.InRange(slots.Max(s => s.Rect.Height) - slots.Min(s => s.Rect.Height), 0, 1);
    }

    [Fact]
    public void Auto_layout_that_leaves_no_room_is_rejected()
    {
        var template = Templates.Auto(4, bottomReserve: 1700);

        var ex = Assert.Throws<InvalidTemplateException>(() => LayoutEngine.Compute(template, 4, Now));

        Assert.Contains(ex.Problems, p => p.Contains("less than", StringComparison.Ordinal));
    }

    [Fact]
    public void Corner_radius_is_carried_to_every_slot()
    {
        var slots = LayoutEngine.Compute(Templates.Auto(3, cornerRadius: 18), 3, Now).Slots;

        Assert.All(slots, s => Assert.Equal(18, s.CornerRadius));
    }

    // ------------------------------------------------------------------ explicit slots

    [Fact]
    public void Explicit_slots_are_used_as_written()
    {
        var template = Templates.Explicit(
            new SlotDefinition { X = 70, Y = 50, Width = 460, Height = 330 },
            new SlotDefinition { X = 70, Y = 404, Width = 460, Height = 330, CornerRadius = 20 },
            new SlotDefinition { X = 70, Y = 758, Width = 460, Height = 330 });

        var slots = LayoutEngine.Compute(template, 3, Now).Slots;

        Assert.Equal(new PixelRect(70, 50, 460, 330), slots[0].Rect);
        Assert.Equal(new PixelRect(70, 404, 460, 330), slots[1].Rect);
        Assert.Equal(20, slots[1].CornerRadius);
        Assert.Equal(new PixelRect(70, 758, 460, 330), slots[2].Rect);
    }

    // ------------------------------------------------------------------ photo count

    [Theory]
    [InlineData(3, 4)]
    [InlineData(4, 3)]
    public void The_number_of_photos_must_match_the_number_of_slots(int slots, int shots)
    {
        var ex = Assert.Throws<InvalidTemplateException>(() => LayoutEngine.Compute(Templates.Auto(slots), shots, Now));

        Assert.Contains(ex.Problems, p => p.Contains("photos were taken", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ logo and text

    [Fact]
    public void Logo_and_text_positions_are_passed_through_with_tokens_resolved()
    {
        var template = Templates.Auto(4) with
        {
            Logo = new LogoDefinition { Image = "logo.png", X = 240, Y = 1520, Width = 120, Height = 90 },
            TextLines =
            [
                new TextLineDefinition { Text = "PHOTO BOOTH", Y = 1620 },
                new TextLineDefinition { Text = "{date} at {time}", X = 50, Y = 1700, Width = 500 },
            ],
        };

        var layout = LayoutEngine.Compute(template, 4, Now);

        Assert.Equal(new PixelRect(240, 1520, 120, 90), layout.Logo);
        Assert.Equal(2, layout.Texts.Count);
        Assert.Equal("PHOTO BOOTH", layout.Texts[0].Text);
        Assert.Equal((0, 1620, 600), (layout.Texts[0].X, layout.Texts[0].Y, layout.Texts[0].Width));
        Assert.Equal("2026-12-02 at 19:45", layout.Texts[1].Text);
        Assert.Equal((50, 1700, 500), (layout.Texts[1].X, layout.Texts[1].Y, layout.Texts[1].Width));
    }

    [Fact]
    public void A_template_without_a_logo_has_no_logo_rectangle()
    {
        Assert.Null(LayoutEngine.Compute(Templates.Auto(4), 4, Now).Logo);
    }

    [Theory]
    [InlineData("Hello", "Hello")]
    [InlineData("{date}", "2026-12-02")]
    [InlineData("{time}", "19:45")]
    [InlineData("{unknown}", "{unknown}")]
    [InlineData("{date}{date}", "2026-12-022026-12-02")]
    public void Text_tokens_are_replaced(string input, string expected)
    {
        Assert.Equal(expected, LayoutEngine.ResolveText(input, Now));
    }
}

/// <summary>Small builders for valid templates, shared by the layout and validator tests.</summary>
internal static class Templates
{
    public static StripTemplate Auto(
        int count, int margin = 30, int gap = 24, int bottomReserve = 300, int topReserve = 0, int cornerRadius = 0) => new()
    {
        Id = "test",
        Name = "Test",
        Layout = new AutoLayoutDefinition
        {
            Count = count, Margin = margin, Gap = gap, BottomReserve = bottomReserve, TopReserve = topReserve, CornerRadius = cornerRadius,
        },
    };

    public static StripTemplate Explicit(params SlotDefinition[] slots) => new()
    {
        Id = "test",
        Name = "Test",
        Slots = slots,
    };
}
