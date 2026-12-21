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

    public Task PlayAsync(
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
        float ambientBedVolume01 = 0.15f)
    {
        if (!FileExists(filePath))
            throw new FileNotFoundException("Audio file not found", filePath);

        var segments = new[]
        {
            new AudioPlaybackSegment(
                filePath,
                volume01,
                normalize,
                autoTrimSilence,
                effects,
                voiceClarity,
                ambientBedPath,
                ambientBedVolume01,
                PreSilenceMs: 0,
                Progress: progress)
        };

        return PlaySequenceAsync(segments, outputDeviceId, cancellationToken, secondaryOutputDeviceIds);
    }

    public async Task PlaySequenceAsync(
        IReadOnlyList<AudioPlaybackSegment> segments,
        string? outputDeviceId,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? secondaryOutputDeviceIds = null)
    {
        if (segments == null || segments.Count == 0)
            return;

        foreach (var seg in segments)
        {
            if (!FileExists(seg.FilePath))
                throw new FileNotFoundException("Audio file not found", seg.FilePath);
        }

        var analyses = new (float Gain, TimeSpan? TrimStart, TimeSpan? TrimLength)[segments.Count];
        for (int i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            if (seg.Normalize || seg.AutoTrimSilence)
            {
                var path = seg.FilePath;
                bool norm = seg.Normalize;
                bool trim = seg.AutoTrimSilence;
                analyses[i] = await Task.Run(() => AnalyzeAudio(path, norm, trim), cancellationToken);
            }
            else
            {
                analyses[i] = (1.0f, null, null);
            }
        }

        var extraDevices = secondaryOutputDeviceIds?
            .Where(id => !string.IsNullOrWhiteSpace(id) && !string.Equals(id, outputDeviceId, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (extraDevices == null || extraDevices.Count == 0)
        {
            await PlaySegmentsOnDeviceAsync(segments, analyses, outputDeviceId, reportProgress: true, cancellationToken);
            return;
        }

        var tasks = new List<Task>(1 + extraDevices.Count)
        {
            PlaySegmentsOnDeviceAsync(segments, analyses, outputDeviceId, reportProgress: true, cancellationToken)
        };

        foreach (var extraId in extraDevices)
        {
            tasks.Add(PlaySegmentsOnDeviceAsync(segments, analyses, extraId, reportProgress: false, cancellationToken));
        }

        await Task.WhenAll(tasks);
    }

    private async Task PlaySegmentsOnDeviceAsync(
        IReadOnlyList<AudioPlaybackSegment> segments,
        (float Gain, TimeSpan? TrimStart, TimeSpan? TrimLength)[] analyses,
        string? outputDeviceId,
        bool reportProgress,
        CancellationToken cancellationToken)
    {
        using var enumerator = new MMDeviceEnumerator();
        using var device = ResolveOutputDevice(enumerator, outputDeviceId);
        var disposables = new List<IDisposable>();

        try
        {
            WaveFormat? targetFormat = null;
            try { targetFormat = device.AudioClient.MixFormat; } catch { /* fallback below */ }

            var segmentEntries = new List<(ISampleProvider Provider, WaveStream Stream, IProgress<double>? Progress)>(segments.Count);

            for (int i = 0; i < segments.Count; i++)
            {
                var seg = segments[i];
                var (gain, trimStart, trimLength) = analyses[i];

                var reader = OpenReader(seg.FilePath, out var waveStream);
                disposables.Add(waveStream);

                ISampleProvider sampleProvider = reader;
                if (trimStart.HasValue && trimLength.HasValue && trimLength.Value > TimeSpan.FromMilliseconds(100))
                {
                    sampleProvider = new OffsetSampleProvider(sampleProvider)
                    {
                        SkipOver = trimStart.Value,
                        Take = trimLength.Value
                    };
                }

                targetFormat ??= sampleProvider.WaveFormat;
                sampleProvider = MatchFormat(sampleProvider, targetFormat);

                if (seg.VoiceClarity)
                {
                    sampleProvider = new VoiceClaritySampleProvider(sampleProvider);
                }

                if (seg.Effects != null && seg.Effects.Type != AudioEffectType.None)
                {
                    sampleProvider = new AudioEffectSampleProvider(sampleProvider, seg.Effects);
                }

                var effectiveVolume = Math.Clamp(seg.Volume01 * gain, 0f, 1.5f);
                ISampleProvider segProvider = new VolumeSampleProvider(sampleProvider) { Volume = effectiveVolume };

                if (!string.IsNullOrWhiteSpace(seg.AmbientBedPath) && FileExists(seg.AmbientBedPath) && seg.AmbientBedVolume01 > 0.005f)
                {
                    try
                    {
                        var bedReader = OpenReader(seg.AmbientBedPath, out var bedStream);
                        disposables.Add(bedStream);
                        ISampleProvider bedProvider = MatchFormat(bedReader, segProvider.WaveFormat);
                        var bedVol = new VolumeSampleProvider(bedProvider) { Volume = Math.Clamp(seg.AmbientBedVolume01, 0f, 0.5f) };
                        segProvider = new PrimaryBoundedMixSampleProvider(segProvider, bedVol);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Could not mix ambient bed {Path}", seg.AmbientBedPath);
                    }
                }

                if (seg.PreSilenceMs > 0)
                {
                    segProvider = new LeadingSilenceSampleProvider(segProvider, TimeSpan.FromMilliseconds(seg.PreSilenceMs));
                }

                segmentEntries.Add((segProvider, waveStream, reportProgress ? seg.Progress : null));
            }

            bool startsWithSeparateJingle = segments.Count > 1 &&
                segments[0].Effects is not { Type: not AudioEffectType.None } &&
                !segments[0].VoiceClarity &&
                string.IsNullOrWhiteSpace(segments[0].AmbientBedPath);
            int warmupMs = startsWithSeparateJingle ? 450 : 750;

            var sequential = new SequentialSampleProvider(segmentEntries.Select(e => e.Provider).ToList());
            ISampleProvider finalProvider = new SoftClipGuardSampleProvider(sequential);
            finalProvider = new EndpointWakeupSampleProvider(finalProvider, TimeSpan.FromMilliseconds(warmupMs));
            finalProvider = new TrailingSilenceSampleProvider(finalProvider, TimeSpan.FromMilliseconds(250));
            IWaveProvider safeWaveProvider = new SafeSampleToWaveProvider(finalProvider);

            // Use polling mode (useEventSync: false) so Windows audio drivers never drop initial/final buffers.
            using var output = new WasapiOut(device, AudioClientShareMode.Shared, false, 100);
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            output.PlaybackStopped += (_, args) =>
            {
                if (args.Exception != null)
                    tcs.TrySetException(args.Exception);
                else
                    tcs.TrySetResult();
            };

            output.Init(safeWaveProvider);
            output.Play();

            using var reg = cancellationToken.Register(() =>
            {
                try { output.Stop(); } catch { /* ignore */ }
                tcs.TrySetCanceled(cancellationToken);
            });

            int lastCompletedIndex = -1;
            while (!tcs.Task.IsCompleted)
            {
                int idx = sequential.CurrentIndex;
                if (idx > lastCompletedIndex)
                {
                    for (int k = Math.Max(0, lastCompletedIndex); k < idx && k < segmentEntries.Count; k++)
                        segmentEntries[k].Progress?.Report(1.0);
                    lastCompletedIndex = idx - 1;
                }

                if (idx >= 0 && idx < segmentEntries.Count)
                {
                    var entry = segmentEntries[idx];
                    if (entry.Progress != null)
                    {
                        var totalSec = Math.Max(0.01, entry.Stream.TotalTime.TotalSeconds);
                        entry.Progress.Report(Math.Clamp(entry.Stream.CurrentTime.TotalSeconds / totalSec, 0.0, 1.0));
                    }
                }

                await Task.WhenAny(tcs.Task, Task.Delay(100, CancellationToken.None));
            }

            await tcs.Task;
            foreach (var entry in segmentEntries)
                entry.Progress?.Report(1.0);
        }
        finally
        {
            foreach (var d in disposables)
            {
                try { d.Dispose(); } catch { /* ignore */ }
            }
        }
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

        if (string.Equals(ext, ".mp3", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var mfr = new MediaFoundationReader(filePath);
                waveStream = mfr;
                return mfr.ToSampleProvider();
            }
            catch
            {
                // Fall back to AudioFileReader if MediaFoundation cannot open the file
            }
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
            double sumSquares = 0;
            long sampleCount = 0;
            long totalFrames = 0;
            long firstSoundFrame = -1;
            long lastSoundFrame = -1;
            const float silenceThreshold = 0.0012f;

            int read;
            while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                int framesInChunk = read / channels;
                for (int f = 0; f < framesInChunk; f++)
                {
                    float frameMax = 0f;
                    for (int c = 0; c < channels; c++)
                    {
                        var sample = buffer[f * channels + c];
                        sumSquares += sample * (double)sample;
                        sampleCount++;
                        var abs = Math.Abs(sample);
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
            if (normalize && maxPeak >= 0.01f && sampleCount > 0)
            {
                var rms = (float)Math.Sqrt(sumSquares / sampleCount);
                // Target ~-16 LUFS equivalent RMS (~0.16), capped so peaks stay <= 0.92
                var rmsGain = rms > 0.002f ? 0.16f / rms : 1.0f;
                var peakLimit = 0.92f / maxPeak;
                gain = Math.Clamp(Math.Min(rmsGain, peakLimit), 0.4f, 3.0f);
            }

            TimeSpan? trimStart = null;
            TimeSpan? trimLength = null;
            if (autoTrim && firstSoundFrame >= 0 && lastSoundFrame > firstSoundFrame)
            {
                long padBefore = (long)(sampleRate * 0.140);
                long padAfter = (long)(sampleRate * 0.240);
                long paddedStart = Math.Max(0, firstSoundFrame - padBefore);
                long paddedEnd = Math.Min(totalFrames, lastSoundFrame + padAfter);
                trimStart = TimeSpan.FromSeconds((double)paddedStart / sampleRate);
                trimLength = TimeSpan.FromSeconds((double)(paddedEnd - paddedStart) / sampleRate);
            }

            return (gain, trimStart, trimLength);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Audio analysis failed for {Path}", filePath);
            return (1.0f, null, null);
        }
    }

    private static ISampleProvider MatchFormat(ISampleProvider source, WaveFormat targetFormat)
    {
        if (source.WaveFormat.SampleRate != targetFormat.SampleRate && targetFormat.SampleRate >= 8000)
            source = new WdlResamplingSampleProvider(source, targetFormat.SampleRate);

        if (source.WaveFormat.Channels != targetFormat.Channels &&
            source.WaveFormat.Channels is 1 or 2 &&
            targetFormat.Channels is 1 or 2)
        {
            source = targetFormat.Channels == 2
                ? new MonoToStereoSampleProvider(source)
                : new StereoToMonoSampleProvider(source);
        }

        return source;
    }

    private static void ClearFloats(float[] buffer, int offset, int count)
    {
        for (int i = 0; i < count; i++)
        {
            buffer[offset + i] = 0f;
        }
    }

    /// <summary>
    /// Converts ISampleProvider to 32-bit IEEE float IWaveProvider using a genuine float[] intermediate buffer
    /// instead of NAudio's WaveBuffer union (which aliases byte[] as float[] and breaks Array.Clear / Span semantics).
    /// </summary>
    private sealed class SafeSampleToWaveProvider : IWaveProvider
    {
        private readonly ISampleProvider _source;
        private readonly int _channels;
        private float[] _sampleBuffer = Array.Empty<float>();

        public WaveFormat WaveFormat => _source.WaveFormat;

        public SafeSampleToWaveProvider(ISampleProvider source)
        {
            if (source.WaveFormat.Encoding != WaveFormatEncoding.IeeeFloat)
                throw new ArgumentException("Source must be IEEE float.", nameof(source));
            _source = source;
            _channels = Math.Max(1, source.WaveFormat.Channels);
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            int framesRequired = count / (sizeof(float) * _channels);
            int samplesRequired = framesRequired * _channels;
            if (samplesRequired <= 0)
                return 0;

            if (_sampleBuffer.Length < samplesRequired)
                _sampleBuffer = new float[samplesRequired];
            else
                Array.Clear(_sampleBuffer, 0, samplesRequired);

            int samplesRead = _source.Read(_sampleBuffer, 0, samplesRequired);
            if (samplesRead <= 0)
                return 0;

            int bytesWritten = samplesRead * sizeof(float);
            Buffer.BlockCopy(_sampleBuffer, 0, buffer, offset, bytesWritten);
            return bytesWritten;
        }
    }

    /// <summary>
    /// Prepends an inaudible (-62 dBFS, 42 Hz Hann-windowed pilot + tiny TPDF dither) hardware wake-up pre-roll
    /// followed by a brief quiet settle gap before actual announcement samples begin.
    /// Unlike exact digital zeros (0.0f), which HDMI/DisplayPort monitors, GPU HD Audio drivers, Bluetooth A2DP sinks,
    /// and PA noise gates suppress as an idle stream, this sub-audible AC signal (~26 LSBs in 16-bit PCM) forces the
    /// DAC/amplifier to unmute before the first syllable of TTS speech arrives.
    /// </summary>
    private sealed class EndpointWakeupSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private readonly int _channels;
        private readonly int _sampleRate;
        private readonly int _totalWakeupFrames;
        private readonly int _activePilotFrames;
        private int _frameCursor;
        private uint _rngState = 0x9E3779B9u;

        public WaveFormat WaveFormat => _source.WaveFormat;

        public EndpointWakeupSampleProvider(ISampleProvider source, TimeSpan duration)
        {
            _source = source;
            _channels = Math.Max(1, source.WaveFormat.Channels);
            _sampleRate = Math.Max(8000, source.WaveFormat.SampleRate);
            _totalWakeupFrames = Math.Max(0, (int)(_sampleRate * duration.TotalSeconds));
            _activePilotFrames = (int)(_totalWakeupFrames * 0.85);
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int samplesWritten = 0;
            int remainingWakeupFrames = _totalWakeupFrames - _frameCursor;
            if (remainingWakeupFrames > 0)
            {
                int maxFramesToWrite = Math.Min(count / _channels, remainingWakeupFrames);
                if (maxFramesToWrite > 0)
                {
                    const float pilotFreqHz = 42f;
                    const float pilotPeak = 0.0008f;
                    const float ditherAmp = 0.00006f;
                    float phaseInc = 2f * MathF.PI * pilotFreqHz / _sampleRate;

                    for (int f = 0; f < maxFramesToWrite; f++)
                    {
                        int frameIdx = _frameCursor + f;
                        float sample = 0f;
                        if (frameIdx < _activePilotFrames && _activePilotFrames > 1)
                        {
                            float progress = (float)frameIdx / _activePilotFrames;
                            float hann = 0.5f * (1f - MathF.Cos(2f * MathF.PI * progress));
                            float dither = (NextUniform01() - NextUniform01()) * ditherAmp;
                            sample = (MathF.Sin(frameIdx * phaseInc) * pilotPeak + dither) * hann;
                        }

                        int baseIdx = offset + f * _channels;
                        for (int c = 0; c < _channels; c++)
                        {
                            buffer[baseIdx + c] = sample;
                        }
                    }

                    _frameCursor += maxFramesToWrite;
                    samplesWritten = maxFramesToWrite * _channels;
                    if (samplesWritten >= count || _frameCursor < _totalWakeupFrames)
                        return samplesWritten;
                }
            }

            int sourceRead = _source.Read(buffer, offset + samplesWritten, count - samplesWritten);
            return samplesWritten + sourceRead;
        }

        private float NextUniform01()
        {
            uint x = _rngState;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _rngState = x;
            return (x & 0x00FFFFFFu) / 16777216f;
        }
    }

    private sealed class SequentialSampleProvider : ISampleProvider
    {
        private readonly IReadOnlyList<ISampleProvider> _providers;
        public int CurrentIndex { get; private set; }
        public WaveFormat WaveFormat => _providers[0].WaveFormat;

        public SequentialSampleProvider(IReadOnlyList<ISampleProvider> providers)
        {
            _providers = providers;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int totalRead = 0;
            while (CurrentIndex < _providers.Count && totalRead < count)
            {
                int read = _providers[CurrentIndex].Read(buffer, offset + totalRead, count - totalRead);
                if (read == 0)
                {
                    CurrentIndex++;
                    continue;
                }
                totalRead += read;
            }
            return totalRead;
        }
    }

    private sealed class TrailingSilenceSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private int _remainingSilenceSamples;
        private bool _sourceEnded;

        public WaveFormat WaveFormat => _source.WaveFormat;

        public TrailingSilenceSampleProvider(ISampleProvider source, TimeSpan duration)
        {
            _source = source;
            int frames = Math.Max(0, (int)(source.WaveFormat.SampleRate * duration.TotalSeconds));
            _remainingSilenceSamples = frames * Math.Max(1, source.WaveFormat.Channels);
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int read = 0;
            if (!_sourceEnded)
            {
                while (read < count)
                {
                    int r = _source.Read(buffer, offset + read, count - read);
                    if (r == 0)
                    {
                        _sourceEnded = true;
                        break;
                    }
                    read += r;
                }
            }

            if (_sourceEnded && _remainingSilenceSamples > 0 && read < count)
            {
                int silence = Math.Min(count - read, _remainingSilenceSamples);
                ClearFloats(buffer, offset + read, silence);
                _remainingSilenceSamples -= silence;
                read += silence;
            }

            return read;
        }
    }

    private sealed class LeadingSilenceSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private int _remainingSilenceSamples;

        public WaveFormat WaveFormat => _source.WaveFormat;

        public LeadingSilenceSampleProvider(ISampleProvider source, TimeSpan duration)
        {
            _source = source;
            int frames = Math.Max(0, (int)(source.WaveFormat.SampleRate * duration.TotalSeconds));
            _remainingSilenceSamples = frames * Math.Max(1, source.WaveFormat.Channels);
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int silenceWritten = 0;
            if (_remainingSilenceSamples > 0)
            {
                silenceWritten = Math.Min(count, _remainingSilenceSamples);
                ClearFloats(buffer, offset, silenceWritten);
                _remainingSilenceSamples -= silenceWritten;
                if (silenceWritten == count)
                    return silenceWritten;
            }

            int sourceRead = _source.Read(buffer, offset + silenceWritten, count - silenceWritten);
            return silenceWritten + sourceRead;
        }
    }

    private sealed class SoftClipGuardSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        public WaveFormat WaveFormat => _source.WaveFormat;

        public SoftClipGuardSampleProvider(ISampleProvider source) => _source = source;

        public int Read(float[] buffer, int offset, int count)
        {
            const float threshold = 0.85f;
            const float ceiling = 0.98f;
            const float headroom = ceiling - threshold;

            int read = _source.Read(buffer, offset, count);
            for (int i = 0; i < read; i++)
            {
                float s = buffer[offset + i];
                if (float.IsNaN(s) || float.IsInfinity(s))
                    s = 0f;
                else if (s > threshold)
                    s = threshold + headroom * MathF.Tanh((s - threshold) / headroom);
                else if (s < -threshold)
                    s = -threshold - headroom * MathF.Tanh((-s - threshold) / headroom);
                buffer[offset + i] = s;
            }
            return read;
        }
    }
}
