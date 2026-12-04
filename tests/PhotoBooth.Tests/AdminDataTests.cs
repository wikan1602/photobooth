using Microsoft.Extensions.Logging.Abstractions;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Reports;
using PhotoBooth.Core.Session;
using PhotoBooth.Core.Templates;
using PhotoBooth.Infrastructure.Persistence;
using PhotoBooth.Tests.Helpers;

namespace PhotoBooth.Tests;

internal static class Sessions
{
    // The booth runs in UTC+7 (Jakarta) in these tests.
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("UTC+7", TimeSpan.FromHours(7), "UTC+7", "UTC+7");

    public static SessionRecord At(
        string localTime, SessionOutcome outcome = SessionOutcome.Completed, bool paid = true, long amount = 25_000, string? strip = null)
    {
        var start = DateTimeOffset.Parse(localTime + " +07:00", System.Globalization.CultureInfo.InvariantCulture);
        return new SessionRecord(
            new SessionSummary(Guid.NewGuid(), start, start.AddMinutes(3), outcome, paid, paid ? "PAY-1" : null,
                paid ? amount : 0, "IDR", paid ? 4 : 0, paid ? new StripSelection("classic", FilterType.Sepia) : null),
            strip);
    }
}

public class SalesReportTests
{
    [Fact]
    public void Revenue_counts_paid_sessions_only_and_flags_paid_ones_that_did_not_print()
    {
        var records = new[]
        {
            Sessions.At("2026-12-03 10:00"),
            Sessions.At("2026-12-03 11:00", SessionOutcome.PrinterError),
            Sessions.At("2026-12-03 12:00", SessionOutcome.InactivityTimeout, paid: false),
            Sessions.At("2026-12-03 13:00", SessionOutcome.Cancelled, paid: false),
        };

        var day = Assert.Single(SalesReport.Daily(records, Sessions.Zone, new DateOnly(2026, 12, 3), new DateOnly(2026, 12, 3)));

        Assert.Equal(4, day.Sessions);
        Assert.Equal(2, day.PaidSessions);
        Assert.Equal(1, day.Printed);
        Assert.Equal(50_000, day.RevenueMinor);
        Assert.Equal(1, day.NeedsAttention);
    }

    [Fact]
    public void Days_follow_the_booth_local_time_and_empty_days_are_listed()
    {
        var records = new[]
        {
            Sessions.At("2026-12-01 23:50"), // 16:50 UTC on Dec 1: still Dec 1 locally
            Sessions.At("2026-12-02 00:10"), // 17:10 UTC on Dec 1, but Dec 2 locally
        };

        var days = SalesReport.Daily(records, Sessions.Zone, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 3));

        Assert.Equal([new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 3)], days.Select(d => d.PeriodStart));
        Assert.Equal([1, 1, 0], days.Select(d => d.Sessions));
        Assert.Equal(0, days[2].RevenueMinor);
    }

    [Fact]
    public void Months_add_up_their_days()
    {
        var records = new[]
        {
            Sessions.At("2026-10-31 20:00", amount: 20_000),
            Sessions.At("2026-11-01 09:00", amount: 25_000),
            Sessions.At("2026-11-30 21:00", amount: 30_000),
            Sessions.At("2026-12-02 10:00", amount: 25_000),
        };

        var months = SalesReport.Monthly(records, Sessions.Zone, new DateOnly(2026, 10, 15), new DateOnly(2026, 12, 4));

        Assert.Equal([new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1)], months.Select(m => m.PeriodStart));
        Assert.Equal([20_000L, 55_000L, 25_000L], months.Select(m => m.RevenueMinor));
    }
}

public class TemplatePreferenceTests
{
    private static StripTemplate Template(string id, string name, int slots, params string[] lines) => new()
    {
        Id = id,
        Name = name,
        Layout = new AutoLayoutDefinition { Count = slots },
        TextLines = lines.Select(t => new TextLineDefinition { Text = t }).ToList(),
    };

    [Fact]
    public void Text_overrides_replace_only_the_lines_that_were_changed()
    {
        var template = Template("classic", "Classic", 4, "Photo Booth", "{date}");
        var preference = new TemplatePreference("classic", true, false, ["Rina & Dimas"]);

        var applied = TemplatePreferences.Apply(template, preference);

        Assert.Equal(["Rina & Dimas", "{date}"], applied.TextLines.Select(l => l.Text));
        Assert.Equal("Photo Booth", template.TextLines[0].Text); // the original is untouched
    }

    [Fact]
    public void Guests_see_enabled_templates_with_the_right_photo_count_and_the_default_first()
    {
        var templates = new[]
        {
            Template("classic", "Classic", 4),
            Template("film", "Film Night", 4),
            Template("sunset", "Sunset", 4),
            Template("trio", "Mint Trio", 3),
        };
        var preferences = new[]
        {
            new TemplatePreference("film", Enabled: false, IsDefault: false, []),
            new TemplatePreference("sunset", Enabled: true, IsDefault: true, []),
        };

        var shown = TemplatePreferences.ForGuests(templates, preferences, shotCount: 4);

        Assert.Equal(["sunset", "classic"], shown.Select(t => t.Id));
    }

    [Fact]
    public async Task The_renderer_gets_the_operator_text_through_the_preferred_repository()
    {
        var files = new InMemoryTemplateRepository().Add(Template("classic", "Classic", 4, "Photo Booth"));
        var store = new FixedPreferences([new TemplatePreference("classic", true, false, ["Happy Birthday"])]);

        var template = await new PreferredTemplateRepository(files, store).GetAsync("classic");

        Assert.Equal("Happy Birthday", template!.TextLines.Single().Text);
    }

    private sealed class FixedPreferences(IReadOnlyList<TemplatePreference> preferences) : ITemplatePreferencesStore
    {
        public Task<IReadOnlyList<TemplatePreference>> GetPreferencesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(preferences);

        public Task SavePreferencesAsync(IReadOnlyList<TemplatePreference> p, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}

public sealed class SqliteBoothStoreTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); // release the file so the folder can be deleted
        _folder.Dispose();
    }

    private SqliteBoothStore NewStore() => new(Path.Combine(_folder.Path, "photobooth.db"));

    [Fact]
    public async Task Sessions_round_trip_and_can_be_queried_by_start_time()
    {
        var store = NewStore();
        var early = Sessions.At("2026-12-03 09:00", strip: @"C:\strips\a.png");
        var late = Sessions.At("2026-12-03 18:00", SessionOutcome.PrinterError);
        await store.AddAsync(early);
        await store.AddAsync(late);

        var morning = await store.GetStartedBetweenAsync(
            early.Summary.StartedAt.AddMinutes(-1), early.Summary.StartedAt.AddHours(1));
        var recent = await NewStore().GetRecentAsync(10);

        var stored = Assert.Single(morning);
        Assert.Equal(early.Summary, stored.Summary);
        Assert.Equal(@"C:\strips\a.png", stored.StripPath);
        Assert.Equal([late.Summary.SessionId, early.Summary.SessionId], recent.Select(r => r.Summary.SessionId));
    }

    [Fact]
    public async Task Settings_are_empty_until_saved_and_then_come_back()
    {
        var store = NewStore();
        Assert.Null(await store.LoadSettingsAsync());

        await store.SaveSettingsAsync(new BoothSettings { PriceMinor = 30_000, ShotCount = 3 });
        await store.SaveSettingsAsync(new BoothSettings { PriceMinor = 35_000, ShotCount = 3, CountdownSeconds = 5 });

        var loaded = await NewStore().LoadSettingsAsync();
        Assert.Equal(new BoothSettings { PriceMinor = 35_000, ShotCount = 3, CountdownSeconds = 5 }, loaded);
    }

    [Fact]
    public async Task Template_preferences_are_replaced_as_a_whole()
    {
        var store = NewStore();
        await store.SavePreferencesAsync([new TemplatePreference("film", false, false, [])]);
        await store.SavePreferencesAsync([new TemplatePreference("classic", true, true, ["Rina & Dimas", null])]);

        var loaded = Assert.Single(await NewStore().GetPreferencesAsync());
        Assert.Equal("classic", loaded.TemplateId);
        Assert.True(loaded.IsDefault);
        Assert.Equal(["Rina & Dimas", null], loaded.TextOverrides);
    }
}

public sealed class SessionRecorderTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly BoothHarness _booth = new();
    private readonly ListStore _store = new();

    public void Dispose()
    {
        _booth.Dispose();
        _folder.Dispose();
    }

    private SessionRecorder Recorder() =>
        new(_booth.Controller, _store, new FileStripArchive(_folder.Path), NullLogger<SessionRecorder>.Instance);

    [Fact]
    public async Task A_paid_session_is_stored_with_its_strip_saved_as_png()
    {
        using var recorder = Recorder();
        var strip = new ImageData([137, 80, 78, 71], 600, 1800, ImageFormat.Png);
        var summary = Sessions.At("2026-12-03 10:00").Summary;

        await recorder.RecordAsync(summary, strip);

        var record = Assert.Single(_store.Records);
        Assert.Equal(summary, record.Summary);
        Assert.True(File.Exists(record.StripPath));
        Assert.Equal(strip.Bytes, await File.ReadAllBytesAsync(record.StripPath!));
    }

    [Fact]
    public async Task An_unpaid_session_is_stored_without_keeping_any_image()
    {
        using var recorder = Recorder();

        await recorder.RecordAsync(Sessions.At("2026-12-03 10:00", SessionOutcome.Cancelled, paid: false).Summary,
            new ImageData([1], 600, 1800, ImageFormat.Png));

        Assert.Null(Assert.Single(_store.Records).StripPath);
        Assert.Empty(Directory.GetFiles(_folder.Path, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_finished_session_on_the_controller_is_recorded_and_a_storage_failure_never_throws()
    {
        using var recorder = Recorder();
        await _booth.ToReviewAsync();
        _booth.Controller.Cancel();

        await TestWait.UntilAsync(() => _store.Records.Count == 1, "the cancelled session should be stored");
        Assert.Equal(SessionOutcome.Cancelled, _store.Records[0].Summary.Outcome);

        _store.Fail = true;
        await recorder.RecordAsync(Sessions.At("2026-12-03 11:00").Summary, null); // logged, not thrown
    }

    private sealed class ListStore : ISessionStore
    {
        public List<SessionRecord> Records { get; } = [];

        public bool Fail { get; set; }

        public Task AddAsync(SessionRecord record, CancellationToken cancellationToken = default)
        {
            if (Fail)
            {
                throw new IOException("disk full");
            }

            Records.Add(record);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<SessionRecord>> GetStartedBetweenAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SessionRecord>>(Records);

        public Task<IReadOnlyList<SessionRecord>> GetRecentAsync(int count, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SessionRecord>>(Records);
    }
}

public class SettingsChangeTests
{
    [Fact]
    public async Task New_settings_apply_from_the_next_session_not_the_running_one()
    {
        using var booth = new BoothHarness();
        await booth.ToAwaitingPaymentAsync();

        booth.Controller.ApplySettings(booth.Settings with { PriceMinor = 40_000 });

        Assert.Equal(booth.Settings.PriceMinor, booth.Controller.CurrentPayment!.AmountMinor);
        booth.Controller.Cancel();
        Assert.Equal(40_000, booth.Controller.Settings.PriceMinor);
        await booth.ToAwaitingPaymentAsync();
        Assert.Equal(40_000, booth.Controller.CurrentPayment!.AmountMinor);
    }

    [Fact]
    public void Invalid_settings_are_refused()
    {
        using var booth = new BoothHarness();

        Assert.Throws<ArgumentException>(() => booth.Controller.ApplySettings(booth.Settings with { ShotCount = 7 }));
    }
}
