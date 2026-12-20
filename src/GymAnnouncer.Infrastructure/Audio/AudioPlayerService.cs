using System.IO;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace GymAnnouncer.Infrastructure.Audio;

public sealed class AudioPlayerService : IAudioPlayerService
{
    private readonly ILogger<AudioPlayerService> _logger;

    public AudioPlayerService(ILogger<AudioPlayerService> logger)
    {
        _logger = logger;
    }

    public bool FileExists(string filePath)
        => !string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath);

    public Task<double> GetDurationSecondsAsync(string filePath, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            if (!FileExists(filePath)) return 0.0;
            try
            {
                var reader = OpenReader(filePath, out var waveStream);
                using (waveStream)
                    return waveStream.TotalTime.TotalSeconds;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read duration for {Path}", filePath);
                return 0.0;
            }
        }, cancellationToken);
    }

    public async Task PlayAsync(
        string filePath,
        float volume01,
        string? outputDeviceId,
        bool normalize,
        IProgress<double>? progress,
        CancellationToken cancellationToken,
        bool autoTrimSilence = false,
        AudioEffectSettings? effects = null,
        bool voiceClarity = false)
    {
        if (!FileExists(filePath))
            throw new FileNotFoundException("Audio file not found", filePath);

        float gain = 1.0f;
        TimeSpan? trimStart = null;
        TimeSpan? trimLength = null;

        if (normalize || autoTrimSilence)
        {
            var analysis = await Task.Run(() => AnalyzeAudio(filePath, normalize, autoTrimSilence), cancellationToken);
            gain = analysis.Gain;
            trimStart = analysis.TrimStart;
            trimLength = analysis.TrimLength;
        }

        using var enumerator = new MMDeviceEnumerator();
        using var device = ResolveOutputDevice(enumerator, outputDeviceId);
        var reader = OpenReader(filePath, out var waveStream);
        using var _ = waveStream;

        ISampleProvider sampleProvider = reader;
        if (trimStart.HasValue && trimLength.HasValue && trimLength.Value > TimeSpan.FromMilliseconds(100))
        {
            sampleProvider = new OffsetSampleProvider(sampleProvider)
            {
                SkipOver = trimStart.Value,
                Take = trimLength.Value
            };
        }

        if (voiceClarity)
        {
            sampleProvider = new VoiceClaritySampleProvider(sampleProvider);
        }

        if (effects != null && effects.Type != AudioEffectType.None)
        {
            sampleProvider = new AudioEffectSampleProvider(sampleProvider, effects);
        }

        var effectiveVolume = Math.Clamp(volume01 * gain, 0f, 1.5f);
        var volProvider = new VolumeSampleProvider(sampleProvider) { Volume = effectiveVolume };

        using var output = new WasapiOut(device, AudioClientShareMode.Shared, true, 100);
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        output.PlaybackStopped += (_, args) =>
        {
            if (args.Exception != null)
                tcs.TrySetException(args.Exception);
            else
                tcs.TrySetResult();
        };

        output.Init(volProvider);
        output.Play();

        using var reg = cancellationToken.Register(() =>
        {
            try { output.Stop(); } catch { /* ignore */ }
            tcs.TrySetCanceled(cancellationToken);
        });

        var totalSeconds = Math.Max(0.01, waveStream.TotalTime.TotalSeconds);
        while (!tcs.Task.IsCompleted)
        {
            progress?.Report(Math.Clamp(waveStream.CurrentTime.TotalSeconds / totalSeconds, 0.0, 1.0));
            await Task.WhenAny(tcs.Task, Task.Delay(100, CancellationToken.None));
        }

        await tcs.Task;
        progress?.Report(1.0);
    }

    private MMDevice ResolveOutputDevice(MMDeviceEnumerator enumerator, string? outputDeviceId)
    {
        if (!string.IsNullOrWhiteSpace(outputDeviceId))
        {
            try
            {
                var dev = enumerator.GetDevice(outputDeviceId);
                if (dev.State == DeviceState.Active)
                    return dev;
                dev.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Selected output device {Id} unavailable; falling back to default.", outputDeviceId);
            }
        }

        return enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
    }

    private static ISampleProvider OpenReader(string filePath, out WaveStream waveStream)
    {
        var ext = Path.GetExtension(filePath);
        if (string.Equals(ext, ".ogg", StringComparison.OrdinalIgnoreCase))
        {
            var vorbis = new VorbisWaveReader(filePath);
            waveStream = vorbis;
            return vorbis;
        }

        var afr = new AudioFileReader(filePath);
        waveStream = afr;
        return afr;
    }

    private (float Gain, TimeSpan? TrimStart, TimeSpan? TrimLength) AnalyzeAudio(string filePath, bool normalize, bool autoTrim)
    {
        try
        {
            var reader = OpenReader(filePath, out var waveStream);
            using var _ = waveStream;
            int channels = reader.WaveFormat.Channels;
            int sampleRate = reader.WaveFormat.SampleRate;
            var buffer = new float[sampleRate * channels];

            float maxPeak = 0f;
            long totalFrames = 0;
            long firstSoundFrame = -1;
            long lastSoundFrame = -1;
            const float silenceThreshold = 0.008f;

            int read;
            while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                int framesInChunk = read / channels;
                for (int f = 0; f < framesInChunk; f++)
                {
                    float frameMax = 0f;
                    for (int c = 0; c < channels; c++)
                    {
                        var abs = Math.Abs(buffer[f * channels + c]);
                        if (abs > frameMax) frameMax = abs;
                    }

                    if (frameMax > maxPeak) maxPeak = frameMax;
                    if (autoTrim && frameMax > silenceThreshold)
                    {
                        if (firstSoundFrame < 0) firstSoundFrame = totalFrames + f;
                        lastSoundFrame = totalFrames + f;
                    }
                }
                totalFrames += framesInChunk;
            }

            float gain = 1.0f;
            if (normalize && maxPeak >= 0.01f)
                gain = Math.Clamp(0.90f / maxPeak, 0.5f, 2.5f);

            TimeSpan? trimStart = null;
            TimeSpan? trimLength = null;
            if (autoTrim && firstSoundFrame >= 0 && lastSoundFrame > firstSoundFrame)
            {
                trimStart = TimeSpan.FromSeconds((double)firstSoundFrame / sampleRate);
                trimLength = TimeSpan.FromSeconds((double)(lastSoundFrame - firstSoundFrame) / sampleRate);
            }

            return (gain, trimStart, trimLength);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Audio analysis failed for {Path}", filePath);
            return (1.0f, null, null);
        }
    }
}
