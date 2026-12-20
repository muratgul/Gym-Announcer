using GymAnnouncer.Core.Models;

namespace GymAnnouncer.Core.Interfaces;

public interface IMediaTransportService
{
    Task<bool> PauseMediaIfPlayingAsync(CancellationToken cancellationToken = default);
    Task ResumeMediaAsync(CancellationToken cancellationToken = default);
    Task<string?> GetCurrentMediaTitleAsync(CancellationToken cancellationToken = default);
}

public interface IExternalNotificationService
{
    Task SendAlertAsync(NotificationConfig config, string title, string message, CancellationToken cancellationToken = default);
}

public interface IAudioRecorderService
{
    bool IsRecording { get; }
    IReadOnlyList<AudioDeviceInfo> GetInputDevices();
    void StartRecording(string outputWavPath, int deviceIndex = 0);
    Task<string> StopRecordingAsync();
}
