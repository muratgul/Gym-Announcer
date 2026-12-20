using GymAnnouncer.Core.Interfaces;
using Microsoft.Extensions.Logging;
using Windows.Media.Control;

namespace GymAnnouncer.Infrastructure.Audio;

public sealed class MediaTransportService : IMediaTransportService
{
    private readonly ILogger<MediaTransportService> _logger;
    private GlobalSystemMediaTransportControlsSession? _pausedSession;

    public MediaTransportService(ILogger<MediaTransportService> logger)
    {
        _logger = logger;
    }

    public async Task<bool> PauseMediaIfPlayingAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = manager?.GetCurrentSession();
            if (session == null) return false;

            var playback = session.GetPlaybackInfo();
            if (playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            {
                bool ok = await session.TryPauseAsync();
                if (ok)
                {
                    _pausedSession = session;
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "SMTC pause failed.");
        }
        return false;
    }

    public async Task ResumeMediaAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var session = _pausedSession;
            _pausedSession = null;
            if (session != null)
            {
                await session.TryPlayAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "SMTC resume failed.");
        }
    }

    public async Task<string?> GetCurrentMediaTitleAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = manager?.GetCurrentSession();
            if (session == null) return null;

            var props = await session.TryGetMediaPropertiesAsync();
            if (props == null) return null;

            if (!string.IsNullOrWhiteSpace(props.Artist) && !string.IsNullOrWhiteSpace(props.Title))
                return $"{props.Artist} — {props.Title}";

            return string.IsNullOrWhiteSpace(props.Title) ? null : props.Title;
        }
        catch
        {
            return null;
        }
    }
}
