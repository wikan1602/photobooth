using Microsoft.Extensions.Logging;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;

namespace PhotoBooth.Core.Session;

/// <summary>
/// Stores every finished session and keeps the strip PNG of paid ones. Runs off the kiosk's path: a storage failure
/// is logged and never reaches the guest.
/// </summary>
public sealed class SessionRecorder : IDisposable
{
    private readonly SessionController _controller;
    private readonly ISessionStore _store;
    private readonly IStripArchive _archive;
    private readonly ILogger<SessionRecorder> _logger;
    private readonly SemaphoreSlim _writes = new(1, 1);

    public SessionRecorder(SessionController controller, ISessionStore store, IStripArchive archive, ILogger<SessionRecorder> logger)
    {
        _controller = controller;
        _store = store;
        _archive = archive;
        _logger = logger;
        _controller.SessionEnded += OnSessionEnded;
    }

    public void Dispose() => _controller.SessionEnded -= OnSessionEnded;

    /// <summary>Saves one session (and its strip, when it was paid). Never throws.</summary>
    public async Task RecordAsync(SessionSummary summary, ImageData? strip)
    {
        await _writes.WaitAsync();
        try
        {
            string? stripPath = null;
            if (summary.Paid && strip is not null)
            {
                try
                {
                    stripPath = await _archive.SaveAsync(summary.SessionId, summary.EndedAt, strip);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Could not save the strip of session {SessionId}", summary.SessionId);
                }
            }

            await _store.AddAsync(new SessionRecord(summary, stripPath));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not store session {SessionId}", summary.SessionId);
        }
        finally
        {
            _writes.Release();
        }
    }

    // The strip of the session that just ended is still available here: it is cleared when the next one starts.
    private void OnSessionEnded(object? sender, SessionSummary summary) =>
        _ = RecordAsync(summary, _controller.PreviewStrip);
}
