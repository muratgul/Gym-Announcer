using GymAnnouncer.Core.Models;

namespace GymAnnouncer.Core.Interfaces;

public sealed record AudioPlaybackSegment(
    string FilePath,
    float Volume01,
    bool Normalize = false,
    bool AutoTrimSilence = false,
    AudioEffectSettings? Effects = null,
    bool VoiceClarity = false,
    string? AmbientBedPath = null,
    float AmbientBedVolume01 = 0.15f,
    int PreSilenceMs = 0,
    IProgress<double>? Progress = null);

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

    async Task PlaySequenceAsync(
        IReadOnlyList<AudioPlaybackSegment> segments,
        string? outputDeviceId,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? secondaryOutputDeviceIds = null)
    {
        foreach (var seg in segments)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (seg.PreSilenceMs > 0)
                await Task.Delay(seg.PreSilenceMs, cancellationToken);

            await PlayAsync(
                seg.FilePath,
                seg.Volume01,
                outputDeviceId,
                seg.Normalize,
                seg.Progress,
                cancellationToken,
                seg.AutoTrimSilence,
                seg.Effects,
                seg.VoiceClarity,
                secondaryOutputDeviceIds,
                seg.AmbientBedPath,
                seg.AmbientBedVolume01);
        }
    }
}
