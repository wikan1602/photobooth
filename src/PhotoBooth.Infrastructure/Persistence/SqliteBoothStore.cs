using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;
using PhotoBooth.Core.Templates;

namespace PhotoBooth.Infrastructure.Persistence;

/// <summary>Sessions, settings and template preferences in one SQLite file. A short-lived context per call.</summary>
public sealed class SqliteBoothStore : ISessionStore, IBoothSettingsStore, ITemplatePreferencesStore
{
    private readonly DbContextOptions<PhotoBoothDbContext> _options;

    public SqliteBoothStore(string databasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        _options = new DbContextOptionsBuilder<PhotoBoothDbContext>()
            .UseSqlite($"Data Source={databasePath}")
            .Options;

        using var db = Open();
        db.Database.EnsureCreated();
    }

    // ------------------------------------------------------------------ sessions

    public async Task AddAsync(SessionRecord record, CancellationToken cancellationToken = default)
    {
        var s = record.Summary;
        await using var db = Open();
        db.Sessions.Add(new SessionEntity
        {
            Id = s.SessionId,
            StartedAtUnixMs = s.StartedAt.ToUnixTimeMilliseconds(),
            EndedAtUnixMs = s.EndedAt.ToUnixTimeMilliseconds(),
            Outcome = s.Outcome.ToString(),
            Paid = s.Paid,
            PaymentId = s.PaymentId,
            AmountMinor = s.AmountMinor,
            CurrencyCode = s.CurrencyCode,
            ShotsTaken = s.ShotsTaken,
            TemplateId = s.Selection?.TemplateId,
            Filter = s.Selection?.Filter.ToString(),
            StripPath = record.StripPath,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SessionRecord>> GetStartedBetweenAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
    {
        var fromMs = from.ToUnixTimeMilliseconds();
        var toMs = to.ToUnixTimeMilliseconds();
        await using var db = Open();
        var rows = await db.Sessions.AsNoTracking()
            .Where(s => s.StartedAtUnixMs >= fromMs && s.StartedAtUnixMs < toMs)
            .OrderBy(s => s.StartedAtUnixMs)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(ToRecord).ToList();
    }

    public async Task<IReadOnlyList<SessionRecord>> GetRecentAsync(int count, CancellationToken cancellationToken = default)
    {
        await using var db = Open();
        var rows = await db.Sessions.AsNoTracking()
            .OrderByDescending(s => s.StartedAtUnixMs)
            .Take(count)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(ToRecord).ToList();
    }

    // ------------------------------------------------------------------ settings

    public async Task<BoothSettings?> LoadSettingsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = Open();
        var row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == 1, cancellationToken).ConfigureAwait(false);
        return row is null ? null : JsonSerializer.Deserialize<BoothSettings>(row.Json);
    }

    public async Task SaveSettingsAsync(BoothSettings settings, CancellationToken cancellationToken = default)
    {
        await using var db = Open();
        var row = await db.Settings.FirstOrDefaultAsync(s => s.Id == 1, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            row = new SettingsEntity { Id = 1 };
            db.Settings.Add(row);
        }

        row.Json = JsonSerializer.Serialize(settings);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ template preferences

    public async Task<IReadOnlyList<TemplatePreference>> GetPreferencesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = Open();
        var rows = await db.TemplatePreferences.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows
            .Select(r => new TemplatePreference(
                r.TemplateId, r.Enabled, r.IsDefault, JsonSerializer.Deserialize<List<string?>>(r.TextOverridesJson) ?? []))
            .ToList();
    }

    public async Task SavePreferencesAsync(IReadOnlyList<TemplatePreference> preferences, CancellationToken cancellationToken = default)
    {
        await using var db = Open();
        db.TemplatePreferences.RemoveRange(db.TemplatePreferences);
        db.TemplatePreferences.AddRange(preferences.Select(p => new TemplatePreferenceEntity
        {
            TemplateId = p.TemplateId,
            Enabled = p.Enabled,
            IsDefault = p.IsDefault,
            TextOverridesJson = JsonSerializer.Serialize(p.TextOverrides),
        }));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private PhotoBoothDbContext Open() => new(_options);

    private static SessionRecord ToRecord(SessionEntity e)
    {
        StripSelection? selection = e.TemplateId is { } id && Enum.TryParse<FilterType>(e.Filter, out var filter)
            ? new StripSelection(id, filter)
            : null;
        var summary = new SessionSummary(
            e.Id,
            DateTimeOffset.FromUnixTimeMilliseconds(e.StartedAtUnixMs),
            DateTimeOffset.FromUnixTimeMilliseconds(e.EndedAtUnixMs),
            Enum.TryParse<SessionOutcome>(e.Outcome, out var outcome) ? outcome : SessionOutcome.UnhandledError,
            e.Paid,
            e.PaymentId,
            e.AmountMinor,
            e.CurrencyCode,
            e.ShotsTaken,
            selection);
        return new SessionRecord(summary, e.StripPath);
    }
}
