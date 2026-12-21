using NAudio.Wave;

namespace GymAnnouncer.Infrastructure.Audio;

/// <summary>
/// Mixes a primary announcement sample provider with a background bed provider,
/// ending playback as soon as the primary provider finishes.
/// </summary>
public sealed class PrimaryBoundedMixSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _primary;
    private readonly ISampleProvider _bed;
    private float[] _bedBuffer = Array.Empty<float>();
    private bool _bedEnded;

    public WaveFormat WaveFormat => _primary.WaveFormat;

    public PrimaryBoundedMixSampleProvider(ISampleProvider primary, ISampleProvider bed)
    {
        _primary = primary ?? throw new ArgumentNullException(nameof(primary));
        _bed = bed ?? throw new ArgumentNullException(nameof(bed));

        if (!primary.WaveFormat.Equals(bed.WaveFormat))
            throw new ArgumentException("Primary and bed WaveFormats must match.", nameof(bed));
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int primaryRead = _primary.Read(buffer, offset, count);
        if (primaryRead <= 0)
            return 0;

        if (_bedEnded)
            return primaryRead;

        if (_bedBuffer.Length < primaryRead)
            _bedBuffer = new float[primaryRead];

        int totalBedRead = 0;
        while (totalBedRead < primaryRead)
        {
            int read = _bed.Read(_bedBuffer, totalBedRead, primaryRead - totalBedRead);
            if (read <= 0)
            {
                _bedEnded = true;
                break;
            }
            totalBedRead += read;
        }

        for (int i = 0; i < totalBedRead; i++)
        {
            buffer[offset + i] += _bedBuffer[i];
        }

        return primaryRead;
    }
}
