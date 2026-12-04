using PhotoBooth.Core.Models;
using PhotoBooth.Core.Templates;

namespace PhotoBooth.Core.Abstractions;

/// <summary>A finished session as it is stored, with the saved strip if one was kept.</summary>
public sealed record SessionRecord(SessionSummary Summary, string? StripPath);

/// <summary>History of finished sessions (SQLite in the app).</summary>
public interface ISessionStore
{
    Task AddAsync(SessionRecord record, CancellationToken cancellationToken = default);

    /// <summary>Sessions that started in [<paramref name="from"/>, <paramref name="to"/>), oldest first.</summary>
    Task<IReadOnlyList<SessionRecord>> GetStartedBetweenAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default);

    /// <summary>The most recent sessions, newest first.</summary>
    Task<IReadOnlyList<SessionRecord>> GetRecentAsync(int count, CancellationToken cancellationToken = default);
}

/// <summary>Booth settings the operator changes in the admin dashboard.</summary>
public interface IBoothSettingsStore
{
    /// <returns>The saved settings, or null when the operator never saved any.</returns>
    Task<BoothSettings?> LoadSettingsAsync(CancellationToken cancellationToken = default);

    Task SaveSettingsAsync(BoothSettings settings, CancellationToken cancellationToken = default);
}

/// <summary>Per-template choices of the operator (enabled, default, text lines).</summary>
public interface ITemplatePreferencesStore
{
    Task<IReadOnlyList<TemplatePreference>> GetPreferencesAsync(CancellationToken cancellationToken = default);

    /// <summary>Replaces all stored preferences.</summary>
    Task SavePreferencesAsync(IReadOnlyList<TemplatePreference> preferences, CancellationToken cancellationToken = default);
}

/// <summary>Keeps the final strip PNG of paid sessions so the operator can reprint it by hand.</summary>
public interface IStripArchive
{
    /// <returns>The full path of the saved file.</returns>
    Task<string> SaveAsync(Guid sessionId, DateTimeOffset endedAt, ImageData strip, CancellationToken cancellationToken = default);
}
