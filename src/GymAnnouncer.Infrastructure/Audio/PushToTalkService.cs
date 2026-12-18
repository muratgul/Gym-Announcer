using GymAnnouncer.Core.Models;
using GymAnnouncer.Core.Services;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace GymAnnouncer.Infrastructure.Audio;

public sealed class PushToTalkService : IDisposable
{
    private readonly DuckingEngine _duckingEngine;
    private readonly ILogger<PushToTalkService> _logger;
    private WaveInEvent? _waveIn;
    private WasapiOut? _waveOut;
    private BufferedWaveProvider? _buffer;
    private bool _isActive;

    public bool IsActive => _isActive;

    public PushToTalkService(DuckingEngine duckingEngine, ILogger<PushToTalkService> logger)
    {
        _duckingEngine = duckingEngine;
        _logger = logger;
    }

    public async Task StartAsync(AudioSettings settings)
    {
        if (_isActive) return;
        _isActive = true;

        await _duckingEngine.BeginManualDuckAsync(settings, "Canlı Mikrofon");

        try
        {
            if (WaveInEvent.DeviceCount > 0)
            {
                var waveFormat = new WaveFormat(44100, 16, 1);
                _buffer = new BufferedWaveProvider(waveFormat)
                {
                    DiscardOnBufferOverflow = true,
                    BufferDuration = TimeSpan.FromMilliseconds(300)
                };

                _waveIn = new WaveInEvent
                {
                    WaveFormat = waveFormat,
                    BufferMilliseconds = 30
                };
                _waveIn.DataAvailable += (_, e) => _buffer?.AddSamples(e.Buffer, 0, e.BytesRecorded);

                using var enumerator = new MMDeviceEnumerator();
                using var device = string.IsNullOrWhiteSpace(settings.OutputDeviceId)
                    ? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
                    : enumerator.GetDevice(settings.OutputDeviceId);

                _waveOut = new WasapiOut(device, AudioClientShareMode.Shared, true, 40);
                _waveOut.Init(_buffer);
                _waveOut.Play();
                _waveIn.StartRecording();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Live microphone passthrough could not be started; music ducking remains active.");
        }
    }

    public async Task StopAsync()
    {
        if (!_isActive) return;
        _isActive = false;

        try
        {
            _waveIn?.StopRecording();
            _waveIn?.Dispose();
            _waveIn = null;

            _waveOut?.Stop();
            _waveOut?.Dispose();
            _waveOut = null;
            _buffer = null;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error stopping microphone passthrough.");
        }

        await _duckingEngine.EndManualDuckAsync();
    }

    public void Dispose()
    {
        if (_isActive)
        {
            _waveIn?.Dispose();
            _waveOut?.Dispose();
            _isActive = false;
        }
    }
}
