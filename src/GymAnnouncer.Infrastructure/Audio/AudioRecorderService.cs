using System.IO;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using Microsoft.Extensions.Logging;
using NAudio.Wave;

namespace GymAnnouncer.Infrastructure.Audio;

public sealed class AudioRecorderService : IAudioRecorderService, IDisposable
{
    private readonly ILogger<AudioRecorderService> _logger;
    private WaveInEvent? _waveIn;
    private WaveFileWriter? _writer;
    private string? _currentPath;
    private TaskCompletionSource<string>? _stoppedTcs;

    public bool IsRecording { get; private set; }

    public AudioRecorderService(ILogger<AudioRecorderService> logger)
    {
        _logger = logger;
    }

    public IReadOnlyList<AudioDeviceInfo> GetInputDevices()
    {
        var list = new List<AudioDeviceInfo>();
        try
        {
            for (int i = 0; i < WaveInEvent.DeviceCount; i++)
            {
                var caps = WaveInEvent.GetCapabilities(i);
                list.Add(new AudioDeviceInfo
                {
                    Id = i.ToString(),
                    Name = caps.ProductName,
                    IsDefault = i == 0
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not enumerate input devices.");
        }
        return list;
    }

    public void StartRecording(string outputWavPath, int deviceIndex = 0)
    {
        if (IsRecording) return;

        var dir = Path.GetDirectoryName(outputWavPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        _currentPath = outputWavPath;
        _stoppedTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        _waveIn = new WaveInEvent
        {
            DeviceNumber = Math.Clamp(deviceIndex, 0, Math.Max(0, WaveInEvent.DeviceCount - 1)),
            WaveFormat = new WaveFormat(44100, 16, 1)
        };
        _writer = new WaveFileWriter(outputWavPath, _waveIn.WaveFormat);

        _waveIn.DataAvailable += (_, e) =>
        {
            _writer?.Write(e.Buffer, 0, e.BytesRecorded);
        };
        _waveIn.RecordingStopped += (_, _) =>
        {
            var path = _currentPath ?? string.Empty;
            CleanupWaveIn();
            IsRecording = false;
            _stoppedTcs?.TrySetResult(path);
        };

        IsRecording = true;
        _waveIn.StartRecording();
    }

    public async Task<string> StopRecordingAsync()
    {
        if (!IsRecording || _waveIn == null)
            return _currentPath ?? string.Empty;

        _waveIn.StopRecording();
        if (_stoppedTcs != null)
            return await _stoppedTcs.Task;

        return _currentPath ?? string.Empty;
    }

    private void CleanupWaveIn()
    {
        try { _writer?.Dispose(); } catch { /* ignore */ }
        _writer = null;
        try { _waveIn?.Dispose(); } catch { /* ignore */ }
        _waveIn = null;
    }

    public void Dispose()
    {
        if (IsRecording)
        {
            try { _waveIn?.StopRecording(); } catch { /* ignore */ }
        }
        CleanupWaveIn();
    }
}
