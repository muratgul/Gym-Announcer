using NAudio.Dsp;
using NAudio.Wave;

namespace GymAnnouncer.Infrastructure.Audio;

/// <summary>
/// Applies gentle speech-clarity EQ (high-pass + presence boost) and soft-knee dynamic compression
/// so announcements cut through background music clearly.
/// </summary>
public sealed class VoiceClaritySampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _channels;
    private readonly BiQuadFilter[][] _filters;
    private readonly float _attackCoeff;
    private readonly float _releaseCoeff;
    private float _envelope;

    public WaveFormat WaveFormat => _source.WaveFormat;

    public VoiceClaritySampleProvider(ISampleProvider source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _channels = Math.Max(1, source.WaveFormat.Channels);
        int sampleRate = Math.Max(8000, source.WaveFormat.SampleRate);

        _filters = new BiQuadFilter[_channels][];
        for (int c = 0; c < _channels; c++)
        {
            _filters[c] =
            [
                BiQuadFilter.HighPassFilter(sampleRate, 85f, 0.7f),
                BiQuadFilter.PeakingEQ(sampleRate, 2600f, 1.1f, 3.0f)
            ];
        }

        _attackCoeff = MathF.Exp(-1f / (0.005f * sampleRate));
        _releaseCoeff = MathF.Exp(-1f / (0.090f * sampleRate));
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int read = _source.Read(buffer, offset, count);
        if (read <= 0) return read;

        const float threshold = 0.25f;
        const float ratio = 3.2f;
        const float makeupGain = 1.25f;

        int frames = read / _channels;
        for (int f = 0; f < frames; f++)
        {
            int frameBase = offset + f * _channels;
            float peak = 0f;
            for (int c = 0; c < _channels; c++)
            {
                float s = buffer[frameBase + c];
                var flt = _filters[c];
                s = flt[0].Transform(s);
                s = flt[1].Transform(s);
                buffer[frameBase + c] = s;
                float abs = Math.Abs(s);
                if (abs > peak) peak = abs;
            }

            float coeff = peak > _envelope ? _attackCoeff : _releaseCoeff;
            _envelope = coeff * _envelope + (1f - coeff) * peak;

            float gain = 1f;
            if (_envelope > threshold)
            {
                float over = _envelope / threshold;
                float compressed = MathF.Pow(over, (1f / ratio) - 1f);
                gain = compressed;
            }

            float totalGain = gain * makeupGain;
            for (int c = 0; c < _channels; c++)
            {
                float outSample = buffer[frameBase + c] * totalGain;
                if (float.IsNaN(outSample) || float.IsInfinity(outSample))
                    outSample = 0f;
                buffer[frameBase + c] = Math.Clamp(outSample, -0.98f, 0.98f);
            }
        }

        return read;
    }
}
