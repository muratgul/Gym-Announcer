using GymAnnouncer.Core.Models;
using NAudio.Dsp;
using NAudio.Wave;

namespace GymAnnouncer.Infrastructure.Audio;

/// <summary>
/// Real-time NAudio ISampleProvider applying announcement audio effects (Echo, Reverb, Megaphone, Radio).
/// </summary>
public sealed class AudioEffectSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly AudioEffectType _effectType;
    private readonly float _mix;
    private readonly int _channels;
    private readonly int _sampleRate;

    // Tail handling for time-based effects
    private readonly int _tailFrames;
    private int _tailFramesRemaining;
    private bool _sourceEnded;

    // Echo state
    private readonly float[][]? _echoBuffers;
    private readonly float[]? _echoLpState;
    private readonly float _echoDampCoeff;
    private readonly int _echoDelaySamples;
    private readonly float _echoFeedback;
    private int _echoPos;

    // Reverb state (4 damped comb filters + 2 all-pass filters per channel)
    private readonly CombFilter[][]? _reverbCombs;
    private readonly AllPassFilter[][]? _reverbAllPass;

    // Filter state (Megaphone / Radio)
    private readonly BiQuadFilter[][]? _filters;

    public WaveFormat WaveFormat => _source.WaveFormat;

    public AudioEffectSampleProvider(ISampleProvider source, AudioEffectSettings? settings)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _channels = Math.Max(1, source.WaveFormat.Channels);
        _sampleRate = Math.Max(8000, source.WaveFormat.SampleRate);

        _effectType = settings?.Type ?? AudioEffectType.None;
        _mix = Math.Clamp((settings?.MixPercent ?? 35) / 100f, 0f, 1f);

        if (_effectType == AudioEffectType.None || _mix <= 0.001f)
        {
            _effectType = AudioEffectType.None;
            return;
        }

        // Gentle ~4.2 kHz high-frequency damping in echo feedback path so repeated TTS sibilants decay naturally
        _echoDampCoeff = MathF.Exp(-2f * MathF.PI * 4200f / _sampleRate);

        switch (_effectType)
        {
            case AudioEffectType.Echo:
            {
                int delayMs = Math.Clamp(settings?.EchoDelayMs ?? 280, 50, 1500);
                _echoDelaySamples = Math.Max(1, (int)(_sampleRate * (delayMs / 1000.0)));
                _echoFeedback = Math.Clamp((settings?.EchoFeedbackPercent ?? 35) / 100f, 0.05f, 0.80f);
                _echoBuffers = CreateChannelBuffers(_channels, _echoDelaySamples);
                _echoLpState = new float[_channels];
                int decayRepeats = Math.Max(3, (int)Math.Ceiling(Math.Log(0.008, _echoFeedback)));
                _tailFrames = Math.Clamp(_echoDelaySamples * decayRepeats, (int)(_sampleRate * 0.45), _sampleRate * 4);
                _tailFramesRemaining = _tailFrames;
                break;
            }
            case AudioEffectType.Reverb:
            {
                // Schroeder comb + all-pass lengths (ms), slightly offset per channel for stereo width
                double[] combMs = [29.7, 37.1, 41.1, 43.7];
                double[] allPassMs = [5.0, 1.7];
                float feedback = 0.65f + 0.12f * _mix;

                _reverbCombs = new CombFilter[_channels][];
                _reverbAllPass = new AllPassFilter[_channels][];
                for (int c = 0; c < _channels; c++)
                {
                    int stereoOffset = c * 23;
                    _reverbCombs[c] = combMs
                        .Select(ms => new CombFilter(Math.Max(16, (int)(_sampleRate * ms / 1000.0) + stereoOffset), feedback, 0.35f))
                        .ToArray();
                    _reverbAllPass[c] = allPassMs
                        .Select(ms => new AllPassFilter(Math.Max(8, (int)(_sampleRate * ms / 1000.0) + stereoOffset / 2), 0.5f))
                        .ToArray();
                }

                _tailFrames = (int)(_sampleRate * 1.2);
                _tailFramesRemaining = _tailFrames;
                break;
            }
            case AudioEffectType.Megaphone:
            {
                _filters = new BiQuadFilter[_channels][];
                for (int c = 0; c < _channels; c++)
                {
                    _filters[c] =
                    [
                        BiQuadFilter.HighPassFilter(_sampleRate, 420f, 0.8f),
                        BiQuadFilter.LowPassFilter(_sampleRate, 3200f, 0.8f),
                        BiQuadFilter.PeakingEQ(_sampleRate, 1400f, 1.2f, 4.5f)
                    ];
                }

                // Subtle 65ms PA slapback
                _echoDelaySamples = Math.Max(1, (int)(_sampleRate * 0.065));
                _echoFeedback = 0.18f;
                _echoBuffers = CreateChannelBuffers(_channels, _echoDelaySamples);
                _echoLpState = new float[_channels];
                _tailFrames = (int)(_sampleRate * 0.25);
                _tailFramesRemaining = _tailFrames;
                break;
            }
            case AudioEffectType.Radio:
            {
                _filters = new BiQuadFilter[_channels][];
                for (int c = 0; c < _channels; c++)
                {
                    _filters[c] =
                    [
                        BiQuadFilter.HighPassFilter(_sampleRate, 95f, 0.7f),
                        BiQuadFilter.PeakingEQ(_sampleRate, 2800f, 1.0f, 4.0f),
                        BiQuadFilter.LowPassFilter(_sampleRate, 7500f, 0.7f)
                    ];
                }
                _tailFrames = (int)(_sampleRate * 0.15);
                _tailFramesRemaining = _tailFrames;
                break;
            }
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (_effectType == AudioEffectType.None)
            return _source.Read(buffer, offset, count);

        int samplesRead = 0;
        while (!_sourceEnded && samplesRead < count)
        {
            int read = _source.Read(buffer, offset + samplesRead, count - samplesRead);
            if (read == 0)
            {
                _sourceEnded = true;
                break;
            }
            samplesRead += read;
        }

        int alignedSamples = (samplesRead / _channels) * _channels;
        if (alignedSamples > 0)
        {
            ProcessFrames(buffer, offset, alignedSamples / _channels, applyTailFade: false);
        }

        int tailSamples = 0;
        if (_sourceEnded && _tailFramesRemaining > 0 && alignedSamples < count)
        {
            int maxTailFrames = Math.Min((count - alignedSamples) / _channels, _tailFramesRemaining);
            if (maxTailFrames > 0)
            {
                tailSamples = maxTailFrames * _channels;
                // IMPORTANT: Never use Array.Clear(Array, ...) on ISampleProvider buffers because NAudio's WaveBuffer
                // union-casts byte[] to float[], causing Array.Clear to clear only 1/4 of the float elements!
                int tailOffset = offset + alignedSamples;
                for (int i = 0; i < tailSamples; i++)
                {
                    buffer[tailOffset + i] = 0f;
                }
                ProcessFrames(buffer, tailOffset, maxTailFrames, applyTailFade: true);
            }
        }

        return alignedSamples + tailSamples;
    }

    private void ProcessFrames(float[] buffer, int offset, int frames, bool applyTailFade)
    {
        int fadeFrames = Math.Max(1, Math.Min(_tailFrames / 2, (int)(_sampleRate * 0.30)));
        int silentPadFrames = (int)(_sampleRate * 0.06);
        for (int f = 0; f < frames; f++)
        {
            float tailGain = 1.0f;
            if (applyTailFade)
            {
                if (_tailFramesRemaining <= silentPadFrames)
                {
                    tailGain = 0f;
                }
                else if (_tailFramesRemaining <= silentPadFrames + fadeFrames)
                {
                    float linear = Math.Clamp((float)(_tailFramesRemaining - silentPadFrames) / fadeFrames, 0f, 1f);
                    tailGain = 0.5f * (1f - MathF.Cos(MathF.PI * linear));
                }
                _tailFramesRemaining--;
            }

            int frameBase = offset + f * _channels;
            for (int c = 0; c < _channels; c++)
            {
                float dry = applyTailFade ? 0f : SanitizeInput(buffer[frameBase + c]);
                float processed = ProcessSample(dry, c) * tailGain;
                buffer[frameBase + c] = SoftLimit(processed);
            }

            if (_echoBuffers != null)
            {
                _echoPos++;
                if (_echoPos >= _echoDelaySamples)
                    _echoPos = 0;
            }
        }
    }

    private static float SanitizeInput(float x)
    {
        if (float.IsNaN(x) || float.IsInfinity(x) || MathF.Abs(x) < 1e-20f)
            return 0f;
        return x;
    }

    /// <summary>
    /// C1-continuous, strictly monotonic soft-knee limiter (value and slope match 1.0 at threshold, asymptotic to +-ceiling).
    /// Prevents foldback discontinuities when speech + effect peaks exceed the linear threshold.
    /// </summary>
    private static float SoftLimit(float x)
    {
        if (float.IsNaN(x) || float.IsInfinity(x))
            return 0f;

        const float threshold = 0.80f;
        const float ceiling = 0.96f;
        const float headroom = ceiling - threshold; // 0.16f

        if (x > threshold)
            return threshold + headroom * MathF.Tanh((x - threshold) / headroom);
        if (x < -threshold)
            return -threshold - headroom * MathF.Tanh((-x - threshold) / headroom);
        return x;
    }

    private float ProcessSample(float dry, int channel)
    {
        switch (_effectType)
        {
            case AudioEffectType.Echo:
            {
                var buf = _echoBuffers![channel];
                float rawDelayed = buf[_echoPos];
                float damped = rawDelayed * (1f - _echoDampCoeff) + _echoLpState![channel] * _echoDampCoeff;
                if (MathF.Abs(damped) < 1e-15f) damped = 0f;
                _echoLpState[channel] = damped;

                float nextFeedback = SoftLimit(dry * 0.68f + damped * _echoFeedback);
                if (MathF.Abs(nextFeedback) < 1e-15f) nextFeedback = 0f;
                buf[_echoPos] = nextFeedback;
                return dry * (1f - _mix * 0.25f) + damped * _mix;
            }
            case AudioEffectType.Reverb:
            {
                float combInput = dry * 0.35f;
                float combSum = 0f;
                var combs = _reverbCombs![channel];
                for (int i = 0; i < combs.Length; i++)
                    combSum += combs[i].Process(combInput);

                float wet = combSum / combs.Length;
                var allPasses = _reverbAllPass![channel];
                for (int i = 0; i < allPasses.Length; i++)
                    wet = allPasses[i].Process(wet);

                return dry * (1f - _mix * 0.30f) + wet * _mix;
            }
            case AudioEffectType.Megaphone:
            {
                float s = dry;
                var filters = _filters![channel];
                for (int i = 0; i < filters.Length; i++)
                    s = filters[i].Transform(s);
                if (float.IsNaN(s) || float.IsInfinity(s))
                    s = 0f;

                // Soft-clipping for classic PA/megaphone grit
                s = MathF.Tanh(s * 2.2f) * 0.72f;

                var buf = _echoBuffers![channel];
                float slap = buf[_echoPos];
                float nextSlap = SoftLimit(s + slap * _echoFeedback);
                if (MathF.Abs(nextSlap) < 1e-15f) nextSlap = 0f;
                buf[_echoPos] = nextSlap;
                float wet = s + slap * 0.35f;

                return dry * (1f - _mix) + wet * _mix;
            }
            case AudioEffectType.Radio:
            {
                float s = dry;
                var filters = _filters![channel];
                for (int i = 0; i < filters.Length; i++)
                    s = filters[i].Transform(s);
                if (float.IsNaN(s) || float.IsInfinity(s))
                    s = 0f;

                // Warm broadcast saturation
                s = MathF.Tanh(s * 1.65f) * 0.78f;
                return dry * (1f - _mix) + s * _mix;
            }
            default:
                return dry;
        }
    }

    private static float[][] CreateChannelBuffers(int channels, int length)
    {
        var buffers = new float[channels][];
        for (int c = 0; c < channels; c++)
            buffers[c] = new float[length];
        return buffers;
    }

    private sealed class CombFilter
    {
        private readonly float[] _buffer;
        private readonly float _feedback;
        private readonly float _damp1;
        private readonly float _damp2;
        private float _filterStore;
        private int _pos;

        public CombFilter(int size, float feedback, float damping)
        {
            _buffer = new float[size];
            _feedback = feedback;
            _damp1 = damping;
            _damp2 = 1f - damping;
        }

        public float Process(float input)
        {
            float output = _buffer[_pos];
            _filterStore = output * _damp2 + _filterStore * _damp1;
            if (Math.Abs(_filterStore) < 1e-15f) _filterStore = 0f;
            float next = input + _filterStore * _feedback;
            if (Math.Abs(next) < 1e-15f) next = 0f;
            _buffer[_pos] = next;
            _pos++;
            if (_pos >= _buffer.Length) _pos = 0;
            return output;
        }
    }

    private sealed class AllPassFilter
    {
        private readonly float[] _buffer;
        private readonly float _feedback;
        private int _pos;

        public AllPassFilter(int size, float feedback)
        {
            _buffer = new float[size];
            _feedback = feedback;
        }

        public float Process(float input)
        {
            float bufOut = _buffer[_pos];
            float newVal = input + bufOut * _feedback;
            if (Math.Abs(newVal) < 1e-15f) newVal = 0f;
            _buffer[_pos] = newVal;
            _pos++;
            if (_pos >= _buffer.Length) _pos = 0;
            return bufOut - newVal * _feedback;
        }
    }
}
