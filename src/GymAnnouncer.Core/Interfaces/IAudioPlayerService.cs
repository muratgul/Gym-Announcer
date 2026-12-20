using GymAnnouncer.Core.Models;

namespace GymAnnouncer.Core.Interfaces;

public interface IAudioPlayerService
{
    bool FileExists(string filePath);
    Task<double> GetDurationSecondsAsync(string filePath, CancellationToken cancellationToken = default);

    Task PlayAsync(
        string filePath,
        float volume01,
        string? outputDeviceId,
        bool normalize,
        IProgress<double>? progress,
        CancellationToken cancellationToken,
        bool autoTrimSilence = false,
        AudioEffectSettings? effects = null,
        bool voiceClarity = false,
        IReadOnlyList<string>? secondaryOutputDeviceIds = null,
        string? ambientBedPath = null,
        float ambientBedVolume01 = 0.15f);
}
