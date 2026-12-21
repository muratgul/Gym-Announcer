using NAudio.Wave;

namespace GymAnnouncer.Infrastructure.Audio;

/// <summary>
/// Mixes a primary announcement sample provider with a background bed provider,
/// applying smooth bed fade-in/fade-out and ending playback at the exact sample the primary provider finishes.
/// </summary>
public sealed class PrimaryBoundedMixSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _primary;
    private readonly ISampleProvider _bed;
    private readonly int _channels;
    private readonly int _fadeInFrames;
    private readonly int _fadeOutFrames;
    private readonly int _fadeOutSamples;

    private float[] _primaryQueue;
    private int _queueOffset;
    private int _queueCount;
    private bool _primaryEnded;

    private float[] _bedBuffer = Array.Empty<float>();
    private bool _bedEnded;
    private long _emittedFrames;

    public WaveFormat WaveFormat => _primary.WaveFormat;

    public PrimaryBoundedMixSampleProvider(ISampleProvider primary, ISampleProvider bed)
    {
        _primary = primary ?? throw new ArgumentNullException(nameof(primary));
        _bed = bed ?? throw new ArgumentNullException(nameof(bed));

        if (!primary.WaveFormat.Equals(bed.WaveFormat))
            throw new ArgumentException("Primary and bed WaveFormats must match.", nameof(bed));

        _channels = Math.Max(1, primary.WaveFormat.Channels);
        int sampleRate = Math.Max(8000, primary.WaveFormat.SampleRate);
        _fadeInFrames = Math.Max(1, (int)(sampleRate * 0.040));
        _fadeOutFrames = Math.Max(1, (int)(sampleRate * 0.120));
        _fadeOutSamples = _fadeOutFrames * _channels;
        _primaryQueue = new float[Math.Max(_fadeOutSamples * 2, sampleRate * _channels)];
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (count <= 0)
            return 0;

        int neededInQueue = count + _fadeOutSamples;
        if (!_primaryEnded && _queueCount < neededInQueue)
        {
            if (_queueOffset > 0)
            {
                if (_queueCount > 0)
                    Array.Copy(_primaryQueue, _queueOffset, _primaryQueue, 0, _queueCount);
                _queueOffset = 0;
            }

            if (_primaryQueue.Length < neededInQueue)
                Array.Resize(ref _primaryQueue, Math.Max(neededInQueue, _primaryQueue.Length * 2));

            while (!_primaryEnded && _queueCount < neededInQueue)
            {
                int r = _primary.Read(_primaryQueue, _queueOffset + _queueCount, neededInQueue - _queueCount);
                if (r <= 0)
                {
                    _primaryEnded = true;
                    break;
                }
                _queueCount += r;
            }
        }

        if (_queueCount <= 0)
            return 0;

        int emitSamples = Math.Min(count, _queueCount);
        for (int i = 0; i < emitSamples; i++)
        {
            buffer[offset + i] = _primaryQueue[_queueOffset + i];
        }

        int remainingAfterStart = _queueCount;
        _queueOffset += emitSamples;
        _queueCount -= emitSamples;
        if (_queueCount == 0)
            _queueOffset = 0;

        if (_bedEnded)
        {
            _emittedFrames += emitSamples / _channels;
            return emitSamples;
        }

        if (_bedBuffer.Length < emitSamples)
            _bedBuffer = new float[emitSamples];

        int totalBedRead = 0;
        while (totalBedRead < emitSamples)
        {
            int read = _bed.Read(_bedBuffer, totalBedRead, emitSamples - totalBedRead);
            if (read <= 0)
            {
                _bedEnded = true;
                break;
            }
            totalBedRead += read;
        }

        int bedFrames = totalBedRead / _channels;
        for (int f = 0; f < bedFrames; f++)
        {
            float fadeIn = _emittedFrames < _fadeInFrames
                ? (float)_emittedFrames / _fadeInFrames
                : 1f;

            float fadeOut = 1f;
            if (_primaryEnded)
            {
                int remSamplesFromFrame = remainingAfterStart - f * _channels;
                int remFrames = Math.Max(0, (remSamplesFromFrame - 1) / _channels);
                if (remFrames < _fadeOutFrames)
                    fadeOut = (float)remFrames / _fadeOutFrames;
            }

            float linearGain = Math.Min(fadeIn, fadeOut);
            float smoothGain = linearGain >= 1f
                ? 1f
                : (linearGain <= 0f ? 0f : 0.5f * (1f - MathF.Cos(MathF.PI * linearGain)));

            int frameOffset = f * _channels;
            for (int c = 0; c < _channels; c++)
            {
                buffer[offset + frameOffset + c] += _bedBuffer[frameOffset + c] * smoothGain;
            }

            _emittedFrames++;
        }

        for (int i = bedFrames * _channels; i < totalBedRead; i++)
        {
            buffer[offset + i] += _bedBuffer[i] * (_primaryEnded ? 0f : 1f);
        }

        return emitSamples;
    }
}
