using Microsoft.Extensions.Logging.Abstractions;
using PhotoBooth.Core.Templates;
using PhotoBooth.Infrastructure.Templates;
using PhotoBooth.Tests.Helpers;

namespace PhotoBooth.Tests;

public class JsonTemplateRepositoryTests
{
    private const string GoodJson = """
        {
          "id": "good",
          "name": "Good",
          "layout": { "count": 3 }
        }
        """;

    private static JsonTemplateRepository Create(string root) => new(root, NullLogger<JsonTemplateRepository>.Instance);

    // ------------------------------------------------------------------ the templates that ship with the app

    [Fact]
    public async Task The_shipped_templates_all_load_without_errors()
    {
        var repo = Create(RepoPaths.Templates);

        var all = await repo.GetAllAsync();

        Assert.Empty(repo.LoadErrors);
        Assert.Equal(["classic", "film", "sunset", "trio"], all.Select(t => t.Id));
        Assert.Equal([4, 4, 4, 3], all.Select(t => t.SlotCount));
        Assert.All(all, t => Assert.False(string.IsNullOrWhiteSpace(t.Name)));
    }

    [Fact]
    public async Task Every_image_a_shipped_template_refers_to_can_be_read_and_decoded()
    {
        var repo = Create(RepoPaths.Templates);

        foreach (var template in await repo.GetAllAsync())
        {
            var paths = new[] { template.Overlay, template.Logo?.Image, template.Background.Image }.OfType<string>().ToList();
            Assert.NotEmpty(paths);
            foreach (var path in paths)
            {
                var bytes = await repo.ReadAssetAsync(template.Id, path);
                Assert.NotNull(SkiaSharp.SKBitmap.Decode(bytes));
            }
        }
    }

    [Fact]
    public async Task The_shipped_templates_have_original_placeholder_artwork_only()
    {
        // Guards the "no copyrighted or branded assets" rule: the only files allowed are our generated
        // images and the JSON definitions.
        var files = Directory.EnumerateFiles(RepoPaths.Templates, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetFileName(f))
            .Distinct()
            .Order()
            .ToList();

        Assert.Equal(["logo.png", "overlay.png", "template.json"], files);
        await Task.CompletedTask;
    }

    // ------------------------------------------------------------------ parsing

    [Fact]
    public async Task Comments_trailing_commas_and_enum_names_are_accepted()
    {
        using var temp = new TempFolder();
        temp.Write("fancy/template.json", """
            {
              // a comment
              "id": "fancy",
              "name": "Fancy",
              "layout": { "count": 4, },
              "textLines": [ { "text": "Hi", "y": 100, "align": "right", "bold": true, }, ],
            }
            """);
        var repo = Create(temp.Path);

        var template = await repo.GetAsync("fancy");

        Assert.NotNull(template);
        Assert.Equal(TextAlign.Right, template.TextLines[0].Align);
        Assert.True(template.TextLines[0].Bold);
        Assert.Empty(repo.LoadErrors);
    }

    [Fact]
    public async Task Defaults_are_applied_for_omitted_properties()
    {
        using var temp = new TempFolder();
        temp.Write("good/template.json", GoodJson);

        var template = await Create(temp.Path).GetAsync("good");

        Assert.NotNull(template);
        Assert.Equal("#FFFFFF", template.Background.Color);
        Assert.Equal(30, template.Layout!.Margin);
        Assert.Null(template.Overlay);
        Assert.Empty(template.TextLines);
    }

    [Fact]
    public async Task Unknown_ids_return_null()
    {
        using var temp = new TempFolder();
        temp.Write("good/template.json", GoodJson);

        Assert.Null(await Create(temp.Path).GetAsync("nope"));
    }

    // ------------------------------------------------------------------ one bad template never hides the good ones

    [Fact]
    public async Task A_broken_template_is_skipped_and_reported_while_good_ones_still_load()
    {
        using var temp = new TempFolder();
        temp.Write("good/template.json", GoodJson);
        temp.Write("broken/template.json", "{ this is not json");

        var repo = Create(temp.Path);
        var all = await repo.GetAllAsync();

        Assert.Equal(["good"], all.Select(t => t.Id));
        Assert.Single(repo.LoadErrors);
        Assert.StartsWith("broken:", repo.LoadErrors[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_misspelled_property_is_an_error_instead_of_being_silently_ignored()
    {
        using var temp = new TempFolder();
        temp.Write("typo/template.json", """
            { "id": "typo", "name": "Typo", "layout": { "count": 4, "cornerRadious": 10 } }
            """);
        var repo = Create(temp.Path);

        Assert.Empty(await repo.GetAllAsync());
        Assert.Contains("cornerRadious", Assert.Single(repo.LoadErrors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_template_whose_id_does_not_match_its_folder_is_skipped()
    {
        using var temp = new TempFolder();
        temp.Write("folder-name/template.json", GoodJson); // id is "good"
        var repo = Create(temp.Path);

        Assert.Empty(await repo.GetAllAsync());
        Assert.Contains("must match the folder", Assert.Single(repo.LoadErrors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_template_that_fails_validation_is_skipped_with_the_reason()
    {
        using var temp = new TempFolder();
        temp.Write("tiny/template.json", """
            { "id": "tiny", "name": "Tiny", "layout": { "count": 2 } }
            """);
        var repo = Create(temp.Path);

        Assert.Empty(await repo.GetAllAsync());
        Assert.Contains("3 or 4", Assert.Single(repo.LoadErrors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_template_that_refers_to_a_missing_image_is_skipped()
    {
        using var temp = new TempFolder();
        temp.Write("pic/template.json", """
            { "id": "pic", "name": "Pic", "layout": { "count": 4 }, "overlay": "frame.png" }
            """);
        var repo = Create(temp.Path);

        Assert.Empty(await repo.GetAllAsync());
        Assert.Contains("frame.png", Assert.Single(repo.LoadErrors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_templates_folder_gives_an_empty_list_and_an_error()
    {
        var repo = Create(Path.Combine(Path.GetTempPath(), "photobooth-tests", "does-not-exist"));

        Assert.Empty(await repo.GetAllAsync());
        Assert.Single(repo.LoadErrors);
    }

    [Fact]
    public async Task Folders_without_a_template_file_are_ignored_quietly()
    {
        using var temp = new TempFolder();
        Directory.CreateDirectory(Path.Combine(temp.Path, "empty-folder"));
        temp.Write("good/template.json", GoodJson);
        var repo = Create(temp.Path);

        Assert.Single(await repo.GetAllAsync());
        Assert.Empty(repo.LoadErrors);
    }

    // ------------------------------------------------------------------ assets

    [Fact]
    public async Task Assets_are_read_from_inside_the_template_folder()
    {
        using var temp = new TempFolder();
        temp.Write("good/template.json", GoodJson);
        temp.Write("good/art/frame.png", [1, 2, 3]);
        var repo = Create(temp.Path);

        Assert.Equal([1, 2, 3], await repo.ReadAssetAsync("good", "art/frame.png"));
    }

    [Theory]
    [InlineData("../other/secret.png")]
    [InlineData("..\\other\\secret.png")]
    [InlineData("/windows/secret.png")]
    [InlineData("C:\\secret.png")]
    [InlineData("frame.exe")]
    [InlineData("a/../../b.png")]
    public async Task Assets_outside_the_template_folder_cannot_be_read(string path)
    {
        using var temp = new TempFolder();
        temp.Write("good/template.json", GoodJson);
        temp.Write("other/secret.png", [9]);
        var repo = Create(temp.Path);

        await Assert.ThrowsAsync<ArgumentException>(() => repo.ReadAssetAsync("good", path));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("..\\other")]
    public async Task A_template_id_cannot_climb_out_of_the_root(string id)
    {
        using var temp = new TempFolder();
        temp.Write("good/frame.png", [1]);
        var repo = Create(Path.Combine(temp.Path, "good"));

        await Assert.ThrowsAsync<ArgumentException>(() => repo.ReadAssetAsync(id, "frame.png"));
    }

    // ------------------------------------------------------------------ reload

    [Fact]
    public async Task Reload_picks_up_templates_added_later()
    {
        using var temp = new TempFolder();
        temp.Write("good/template.json", GoodJson);
        var repo = Create(temp.Path);
        Assert.Single(await repo.GetAllAsync());

        temp.Write("later/template.json", GoodJson.Replace("good", "later", StringComparison.Ordinal));
        Assert.Single(await repo.GetAllAsync()); // cached until asked to reload

        await repo.ReloadAsync();

        Assert.Equal(["good", "later"], (await repo.GetAllAsync()).Select(t => t.Id));
    }

    [Fact]
    public async Task Templates_are_returned_in_a_stable_order()
    {
        using var temp = new TempFolder();
        foreach (var id in new[] { "zeta", "alpha", "mid"})
        {
            temp.Write($"{id}/template.json", GoodJson.Replace("good", id, StringComparison.Ordinal));
        }

        var all = await Create(temp.Path).GetAllAsync();

        Assert.Equal(["alpha", "mid", "zeta"], all.Select(t => t.Id));
    }
}
