using Microsoft.Extensions.Logging.Abstractions;
using PhotoBooth.Core.Exceptions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Templates;
using PhotoBooth.Infrastructure.Rendering;
using PhotoBooth.Infrastructure.Templates;
using PhotoBooth.Tests.Helpers;
using SkiaSharp;

namespace PhotoBooth.Tests;

public class SkiaStripRendererTests
{
    // Three explicit slots on a white canvas. Centres: (150,125), (150,325), (150,525).
    private static readonly SlotDefinition Slot1 = new() { X = 50, Y = 50, Width = 200, Height = 150 };
    private static readonly SlotDefinition Slot2 = new() { X = 50, Y = 250, Width = 200, Height = 150 };
    private static readonly SlotDefinition Slot3 = new() { X = 50, Y = 450, Width = 200, Height = 150 };

    private static StripTemplate Template(
        BackgroundDefinition? background = null,
        string? overlay = null,
        LogoDefinition? logo = null,
        IReadOnlyList<TextLineDefinition>? text = null,
        params SlotDefinition[] slots) => new()
    {
        Id = "test",
        Name = "Test",
        Background = background ?? new BackgroundDefinition(),
        Slots = slots.Length > 0 ? slots : [Slot1, Slot2, Slot3],
        Overlay = overlay,
        Logo = logo,
        TextLines = text ?? [],
    };

    private static SkiaStripRenderer Renderer(InMemoryTemplateRepository repo, TimeProvider? time = null) =>
        new(repo, time ?? new ManualTimeProvider(), NullLogger<SkiaStripRenderer>.Instance);

    private static IReadOnlyList<ImageData> ThreeShots() =>
    [
        ImageHelpers.Solid(255, 0, 0),
        ImageHelpers.Solid(0, 255, 0),
        ImageHelpers.Solid(0, 0, 255),
    ];

    private static async Task<SKBitmap> RenderAsync(
        StripTemplate template,
        IReadOnlyList<ImageData>? shots = null,
        FilterType filter = FilterType.None,
        params (string Path, byte[] Bytes)[] assets)
    {
        var repo = new InMemoryTemplateRepository().Add(template, assets);
        var result = await Renderer(repo).RenderAsync(shots ?? ThreeShots(), new StripSelection(template.Id, filter));
        return ImageHelpers.Decode(result);
    }

    // ------------------------------------------------------------------ the output file

    [Fact]
    public async Task The_result_is_a_600_by_1800_png_that_declares_300_dpi()
    {
        var template = Template();
        var repo = new InMemoryTemplateRepository().Add(template);

        var result = await Renderer(repo).RenderAsync(ThreeShots(), new StripSelection("test", FilterType.None));

        Assert.Equal(ImageFormat.Png, result.Format);
        Assert.Equal((600, 1800), (result.Width, result.Height));
        using var bitmap = ImageHelpers.Decode(result);
        Assert.Equal((600, 1800), (bitmap.Width, bitmap.Height));
        Assert.True(PngMetadata.TryReadDpi(result.Bytes, out var dpiX, out var dpiY));
        Assert.Equal((300, 300), (dpiX, dpiY));
    }

    // ------------------------------------------------------------------ photos

    [Fact]
    public async Task Each_photo_lands_in_its_own_slot_and_the_gaps_show_the_background()
    {
        using var bitmap = await RenderAsync(Template());

        ImageHelpers.AssertPixel(bitmap, 150, 125, 255, 0, 0);
        ImageHelpers.AssertPixel(bitmap, 150, 325, 0, 255, 0);
        ImageHelpers.AssertPixel(bitmap, 150, 525, 0, 0, 255);
        ImageHelpers.AssertPixel(bitmap, 150, 225, 255, 255, 255); // gap between slot 1 and 2
        ImageHelpers.AssertPixel(bitmap, 20, 125, 255, 255, 255);  // left margin
        ImageHelpers.AssertPixel(bitmap, 150, 1700, 255, 255, 255); // below the slots
    }

    [Fact]
    public async Task A_slot_is_filled_edge_to_edge_and_nothing_spills_outside_it()
    {
        using var bitmap = await RenderAsync(Template());

        ImageHelpers.AssertPixel(bitmap, 50, 50, 255, 0, 0);     // first pixel of the slot
        ImageHelpers.AssertPixel(bitmap, 249, 199, 255, 0, 0);   // last pixel of the slot
        ImageHelpers.AssertPixel(bitmap, 49, 50, 255, 255, 255); // just left of the slot
        ImageHelpers.AssertPixel(bitmap, 250, 50, 255, 255, 255); // just right of it
        ImageHelpers.AssertPixel(bitmap, 50, 49, 255, 255, 255); // just above
        ImageHelpers.AssertPixel(bitmap, 50, 200, 255, 255, 255); // just below
    }

    [Fact]
    public async Task A_wide_photo_is_cropped_from_the_sides_not_squashed()
    {
        // 1280x720 photo, left half red and right half blue, into a 4:3 slot. The centred crop keeps the
        // colour boundary exactly in the middle of the slot.
        var shots = new[]
        {
            ImageHelpers.TwoHalves(SKColors.Red, SKColors.Blue, 1280, 720),
            ImageHelpers.TwoHalves(SKColors.Red, SKColors.Blue, 1280, 720),
            ImageHelpers.TwoHalves(SKColors.Red, SKColors.Blue, 1280, 720),
        };

        using var bitmap = await RenderAsync(Template(), shots);

        ImageHelpers.AssertPixel(bitmap, 60, 125, 255, 0, 0);
        ImageHelpers.AssertPixel(bitmap, 140, 125, 255, 0, 0);
        ImageHelpers.AssertPixel(bitmap, 160, 125, 0, 0, 255);
        ImageHelpers.AssertPixel(bitmap, 240, 125, 0, 0, 255);
    }

    [Fact]
    public async Task Photos_that_arrive_as_png_files_are_drawn_like_raw_ones()
    {
        var png = ImageHelpers.SolidPng(320, 240, new SKColor(10, 200, 30));
        var shots = Enumerable.Repeat(new ImageData(png, 320, 240, ImageFormat.Png), 3).ToList();

        using var bitmap = await RenderAsync(Template(), shots);

        ImageHelpers.AssertPixel(bitmap, 150, 125, 10, 200, 30);
        ImageHelpers.AssertPixel(bitmap, 150, 525, 10, 200, 30);
    }

    [Fact]
    public async Task Rounded_slots_leave_the_corners_as_background()
    {
        var rounded = new SlotDefinition { X = 50, Y = 50, Width = 200, Height = 150, CornerRadius = 40 };
        var template = Template(slots: [rounded, Slot2, Slot3]);

        using var bitmap = await RenderAsync(template);

        ImageHelpers.AssertPixel(bitmap, 51, 51, 255, 255, 255);   // inside the bounding box, outside the arc
        ImageHelpers.AssertPixel(bitmap, 248, 198, 255, 255, 255);
        ImageHelpers.AssertPixel(bitmap, 150, 125, 255, 0, 0);     // the middle is still photo
        ImageHelpers.AssertPixel(bitmap, 150, 52, 255, 0, 0);      // a straight edge is still photo
        ImageHelpers.AssertPixel(bitmap, 51, 251, 0, 255, 0);      // the square slot below keeps its corner
    }

    // ------------------------------------------------------------------ filters

    [Fact]
    public async Task Black_and_white_turns_the_photos_grey()
    {
        using var bitmap = await RenderAsync(Template(), filter: FilterType.BlackAndWhite);

        ImageHelpers.AssertPixel(bitmap, 150, 125, 76, 76, 76);   // pure red   -> luma 76
        ImageHelpers.AssertPixel(bitmap, 150, 325, 150, 150, 150); // pure green -> luma 150
        ImageHelpers.AssertPixel(bitmap, 150, 525, 29, 29, 29);   // pure blue  -> luma 29
    }

    [Fact]
    public async Task Sepia_warms_a_grey_photo()
    {
        var grey = Enumerable.Repeat(ImageHelpers.Solid(128, 128, 128), 3).ToList();

        using var bitmap = await RenderAsync(Template(), grey, FilterType.Sepia);

        ImageHelpers.AssertPixel(bitmap, 150, 125, 173, 154, 120);
    }

    [Fact]
    public async Task The_filter_changes_the_photos_but_not_the_background()
    {
        using var bitmap = await RenderAsync(Template(), filter: FilterType.Sepia);

        ImageHelpers.AssertPixel(bitmap, 150, 225, 255, 255, 255);
        ImageHelpers.AssertPixel(bitmap, 20, 20, 255, 255, 255);
    }

    [Fact]
    public async Task Vintage_darkens_a_slots_corners_more_than_its_middle()
    {
        var grey = Enumerable.Repeat(ImageHelpers.Solid(200, 200, 200), 3).ToList();

        using var bitmap = await RenderAsync(Template(), grey, FilterType.Vintage);

        var corner = bitmap.GetPixel(52, 52);
        var centre = bitmap.GetPixel(150, 125);
        Assert.True(centre.Red > corner.Red + 20, $"centre {centre.Red} should be clearly brighter than corner {corner.Red}");
    }

    // ------------------------------------------------------------------ background

    [Fact]
    public async Task A_gradient_background_runs_from_top_to_bottom()
    {
        var template = Template(new BackgroundDefinition { Color = "#000000", GradientTo = "#FFFFFF" });

        using var bitmap = await RenderAsync(template);

        var top = bitmap.GetPixel(590, 5);
        var middle = bitmap.GetPixel(590, 900);
        var bottom = bitmap.GetPixel(590, 1795);
        Assert.True(top.Red < 10, $"top was {top.Red}");
        Assert.InRange(middle.Red, 110, 145);
        Assert.True(bottom.Red > 245, $"bottom was {bottom.Red}");
    }

    [Fact]
    public async Task A_background_image_covers_the_canvas()
    {
        var image = ImageHelpers.SolidPng(60, 180, new SKColor(0, 120, 200));
        var template = Template(new BackgroundDefinition { Image = "bg.png" });

        using var bitmap = await RenderAsync(template, assets: ("bg.png", image));

        ImageHelpers.AssertPixel(bitmap, 590, 5, 0, 120, 200);
        ImageHelpers.AssertPixel(bitmap, 590, 1795, 0, 120, 200);
    }

    // ------------------------------------------------------------------ overlay, logo, text

    [Fact]
    public async Task The_overlay_is_drawn_on_top_of_the_photos()
    {
        var overlay = ImageHelpers.Png(600, 1800, c =>
        {
            using var paint = new SKPaint { Color = SKColors.Black };
            c.DrawRect(new SKRect(50, 50, 90, 90), paint);
        });
        var template = Template(overlay: "overlay.png");

        using var bitmap = await RenderAsync(template, assets: ("overlay.png", overlay));

        ImageHelpers.AssertPixel(bitmap, 70, 70, 0, 0, 0);       // the overlay hides the red photo here
        ImageHelpers.AssertPixel(bitmap, 150, 125, 255, 0, 0);   // transparent parts let the photo through
    }

    [Fact]
    public async Task The_logo_is_scaled_into_its_rectangle()
    {
        var logo = ImageHelpers.SolidPng(10, 10, new SKColor(200, 0, 200));
        var template = Template(logo: new LogoDefinition { Image = "logo.png", X = 400, Y = 1000, Width = 100, Height = 100 });

        using var bitmap = await RenderAsync(template, assets: ("logo.png", logo));

        ImageHelpers.AssertPixel(bitmap, 450, 1050, 200, 0, 200);
        ImageHelpers.AssertPixel(bitmap, 350, 1050, 255, 255, 255); // outside the logo
        ImageHelpers.AssertPixel(bitmap, 450, 1150, 255, 255, 255);
    }

    [Fact]
    public async Task Text_lines_are_drawn_inside_their_box_only()
    {
        var line = new TextLineDefinition { Text = "HELLO", X = 100, Y = 1200, Width = 400, FontSize = 70, Bold = true };
        var withText = Template(text: [line]);
        var box = new PixelRect(100, 1200, 400, 120);

        using var plain = await RenderAsync(Template());
        using var drawn = await RenderAsync(withText);

        Assert.Equal(0, ImageHelpers.CountDark(plain, box));
        Assert.True(ImageHelpers.CountDark(drawn, box) > 200, "the text should leave dark pixels in its box");
        Assert.Equal(0, ImageHelpers.CountDark(drawn, new PixelRect(0, 1100, 600, 90)));  // nothing above the box
        Assert.Equal(0, ImageHelpers.CountDark(drawn, new PixelRect(0, 1360, 600, 300))); // nothing below it
    }

    [Fact]
    public async Task Long_text_is_shrunk_to_stay_inside_its_box()
    {
        var line = new TextLineDefinition
        {
            Text = "A MUCH TOO LONG LINE FOR THIS BOX", X = 150, Y = 1200, Width = 300, FontSize = 40, Bold = true,
        };

        using var bitmap = await RenderAsync(Template(text: [line]));

        Assert.True(ImageHelpers.CountDark(bitmap, new PixelRect(150, 1200, 300, 80)) > 100);
        Assert.Equal(0, ImageHelpers.CountDark(bitmap, new PixelRect(0, 1200, 150, 80)));   // nothing left of the box
        Assert.Equal(0, ImageHelpers.CountDark(bitmap, new PixelRect(450, 1200, 150, 80))); // nothing right of it
    }

    // ------------------------------------------------------------------ failures

    [Fact]
    public async Task An_unknown_template_is_rejected()
    {
        var renderer = Renderer(new InMemoryTemplateRepository());

        var ex = await Assert.ThrowsAsync<InvalidTemplateException>(
            () => renderer.RenderAsync(ThreeShots(), new StripSelection("missing", FilterType.None)));

        Assert.Equal("missing", ex.TemplateId);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task The_number_of_photos_must_match_the_number_of_slots(int shotCount)
    {
        var repo = new InMemoryTemplateRepository().Add(Template());
        var shots = Enumerable.Repeat(ImageHelpers.Solid(1, 2, 3), shotCount).ToList();

        await Assert.ThrowsAsync<InvalidTemplateException>(
            () => Renderer(repo).RenderAsync(shots, new StripSelection("test", FilterType.None)));
    }

    [Fact]
    public async Task A_raw_photo_with_the_wrong_byte_count_is_rejected()
    {
        var repo = new InMemoryTemplateRepository().Add(Template());
        var broken = new ImageData(new byte[10], 64, 48, ImageFormat.Bgra32);

        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => Renderer(repo).RenderAsync([ImageHelpers.Solid(1, 2, 3), broken, ImageHelpers.Solid(1, 2, 3)],
                new StripSelection("test", FilterType.None)));
    }

    [Fact]
    public async Task Undecodable_png_data_is_an_error_not_a_blank_strip()
    {
        var repo = new InMemoryTemplateRepository().Add(Template());
        var garbage = new ImageData([1, 2, 3, 4], 10, 10, ImageFormat.Png);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Renderer(repo).RenderAsync([garbage, garbage, garbage], new StripSelection("test", FilterType.None)));
    }

    [Fact]
    public async Task A_missing_overlay_file_is_an_error()
    {
        var repo = new InMemoryTemplateRepository().Add(Template(overlay: "overlay.png"));

        await Assert.ThrowsAsync<FileNotFoundException>(
            () => Renderer(repo).RenderAsync(ThreeShots(), new StripSelection("test", FilterType.None)));
    }

    [Fact]
    public async Task A_cancelled_render_throws_instead_of_returning_a_strip()
    {
        var repo = new InMemoryTemplateRepository().Add(Template());
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Renderer(repo).RenderAsync(ThreeShots(), new StripSelection("test", FilterType.None), cts.Token));
    }

    // ------------------------------------------------------------------ the templates that ship with the app

    [Fact]
    public async Task Every_shipped_template_renders_with_every_filter()
    {
        var repo = new JsonTemplateRepository(RepoPaths.Templates, NullLogger<JsonTemplateRepository>.Instance);
        var renderer = new SkiaStripRenderer(repo, new ManualTimeProvider(), NullLogger<SkiaStripRenderer>.Instance);
        var templates = await repo.GetAllAsync();
        Assert.NotEmpty(templates);

        foreach (var template in templates)
        {
            var shots = Enumerable.Range(0, template.SlotCount)
                .Select(i => ImageHelpers.TwoHalves(SKColors.OrangeRed, SKColors.SteelBlue, 1280, 720))
                .ToList();

            foreach (var filter in Enum.GetValues<FilterType>())
            {
                var result = await renderer.RenderAsync(shots, new StripSelection(template.Id, filter));

                Assert.Equal((600, 1800), (result.Width, result.Height));
                using var bitmap = ImageHelpers.Decode(result);
                Assert.Equal((600, 1800), (bitmap.Width, bitmap.Height));
                Assert.True(PngMetadata.TryReadDpi(result.Bytes, out var dpi, out _), $"{template.Id}/{filter}");
                Assert.Equal(300, dpi);
            }
        }
    }

    [Fact]
    public async Task A_shipped_template_puts_a_photo_in_every_slot()
    {
        var repo = new JsonTemplateRepository(RepoPaths.Templates, NullLogger<JsonTemplateRepository>.Instance);
        var renderer = new SkiaStripRenderer(repo, new ManualTimeProvider(), NullLogger<SkiaStripRenderer>.Instance);
        var classic = await repo.GetAsync("classic");
        Assert.NotNull(classic);
        var shots = Enumerable.Repeat(ImageHelpers.Solid(250, 20, 20, 1280, 720), classic.SlotCount).ToList();

        var result = await renderer.RenderAsync(shots, new StripSelection("classic", FilterType.None));

        using var bitmap = ImageHelpers.Decode(result);
        foreach (var slot in LayoutEngine.Compute(classic, shots.Count, DateTimeOffset.UnixEpoch).Slots)
        {
            var cx = slot.Rect.X + slot.Rect.Width / 2;
            var cy = slot.Rect.Y + slot.Rect.Height / 2;
            var p = bitmap.GetPixel(cx, cy);
            Assert.True(p.Red > 200 && p.Green < 80 && p.Blue < 80, $"slot {slot.Index} centre was ({p.Red},{p.Green},{p.Blue})");
        }
    }
}
