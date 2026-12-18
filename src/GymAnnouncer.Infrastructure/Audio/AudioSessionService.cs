using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace GymAnnouncer.Infrastructure.Audio;

public sealed class AudioSessionService : IAudioSessionService, IMMNotificationClient, IDisposable
{
    private readonly ILogger<AudioSessionService> _logger;
    private readonly int _currentProcessId = Environment.ProcessId;
    private readonly MMDeviceEnumerator _enumerator;
    private readonly object _deviceLock = new();
    private MMDevice? _defaultDevice;
    private AudioSessionManager? _sessionManager;
    private readonly ConcurrentDictionary<string, string> _processNameCache = new();
    private bool _disposed;

    public event EventHandler<AudioSessionInfo>? NewSessionDetected;
    public event EventHandler? DefaultDeviceChanged;

    public AudioSessionService(ILogger<AudioSessionService> logger)
    {
        _logger = logger;
        _enumerator = new MMDeviceEnumerator();
        try
        {
            _enumerator.RegisterEndpointNotificationCallback(this);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to register MMDevice notification callback.");
        }

        RefreshDefaultDevice();
    }

    private void RefreshDefaultDevice()
    {
        lock (_deviceLock)
        {
            try
            {
                if (_sessionManager != null)
                {
                    _sessionManager.OnSessionCreated -= OnSessionCreated;
                    _sessionManager.Dispose();
                    _sessionManager = null;
                }

                _defaultDevice?.Dispose();
                _defaultDevice = null;

                if (_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                {
                    _defaultDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    _sessionManager = _defaultDevice.AudioSessionManager;
                    _sessionManager.OnSessionCreated += OnSessionCreated;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to refresh default audio endpoint.");
            }
        }
    }

    private void OnSessionCreated(object sender, IAudioSessionControl newSession)
    {
        try
        {
            using var control = new AudioSessionControl(newSession);
            var info = MapSession(control);
            if (info != null)
            {
                NewSessionDetected?.Invoke(this, info);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error handling OnSessionCreated.");
        }
    }

    public IReadOnlyList<AudioSessionInfo> GetSessions()
    {
        var result = new List<AudioSessionInfo>();
        lock (_deviceLock)
        {
            if (_sessionManager == null)
            {
                RefreshDefaultDevice();
                if (_sessionManager == null) return result;
            }

            try
            {
                _sessionManager.RefreshSessions();
                var sessions = _sessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    try
                    {
                        var session = sessions[i];
                        var mapped = MapSession(session);
                        if (mapped != null)
                            result.Add(mapped);
                    }
                    catch (COMException)
                    {
                        // Session may have terminated mid-enumeration
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error enumerating audio sessions; refreshing device.");
                RefreshDefaultDevice();
            }
        }
        return result;
    }

    public IReadOnlyList<AudioDeviceInfo> GetOutputDevices()
    {
        var list = new List<AudioDeviceInfo>();
        try
        {
            string? defaultId = null;
            try
            {
                if (_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                {
                    using var def = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    defaultId = def.ID;
                }
            }
            catch { /* ignore */ }

            var devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            foreach (var dev in devices)
            {
                using (dev)
                {
                    list.Add(new AudioDeviceInfo
                    {
                        Id = dev.ID,
                        Name = dev.FriendlyName,
                        IsDefault = string.Equals(dev.ID, defaultId, StringComparison.OrdinalIgnoreCase)
                    });
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to enumerate output devices.");
        }
        return list;
    }

    public float GetMasterVolume()
    {
        lock (_deviceLock)
        {
            try
            {
                return _defaultDevice?.AudioEndpointVolume.MasterVolumeLevelScalar ?? 1.0f;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "GetMasterVolume failed.");
                return 1.0f;
            }
        }
    }

    public bool GetMasterMute()
    {
        lock (_deviceLock)
        {
            try
            {
                return _defaultDevice?.AudioEndpointVolume.Mute ?? false;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "GetMasterMute failed.");
                return false;
            }
        }
    }

    public void SetMasterVolume(float volume01)
    {
        lock (_deviceLock)
        {
            try
            {
                if (_defaultDevice != null)
                    _defaultDevice.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(volume01, 0f, 1f);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "SetMasterVolume failed.");
            }
        }
    }

    public void SetMasterMute(bool mute)
    {
        lock (_deviceLock)
        {
            try
            {
                if (_defaultDevice != null)
                    _defaultDevice.AudioEndpointVolume.Mute = mute;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "SetMasterMute failed.");
            }
        }
    }

    public float? GetSessionVolume(string sessionId)
    {
        lock (_deviceLock)
        {
            var session = FindSessionLocked(sessionId);
            if (session == null) return null;
            try
            {
                return session.SimpleAudioVolume.Volume;
            }
            catch (COMException)
            {
                return null;
            }
        }
    }

    public void SetSessionVolume(string sessionId, float volume01)
    {
        lock (_deviceLock)
        {
            var session = FindSessionLocked(sessionId);
            if (session == null) return;
            try
            {
                session.SimpleAudioVolume.Volume = Math.Clamp(volume01, 0f, 1f);
            }
            catch (COMException)
            {
                // Process exited
            }
        }
    }

    public void SetSessionMute(string sessionId, bool mute)
    {
        lock (_deviceLock)
        {
            var session = FindSessionLocked(sessionId);
            if (session == null) return;
            try
            {
                session.SimpleAudioVolume.Mute = mute;
            }
            catch (COMException)
            {
                // Process exited
            }
        }
    }

    public float GetMasterPeakLevel()
    {
        lock (_deviceLock)
        {
            try
            {
                return _defaultDevice?.AudioMeterInformation.MasterPeakValue ?? 0f;
            }
            catch
            {
                return 0f;
            }
        }
    }

    public float GetCurrentProcessPeakLevel()
    {
        lock (_deviceLock)
        {
            if (_sessionManager == null) return 0f;
            try
            {
                float maxPeak = 0f;
                var sessions = _sessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    try
                    {
                        var s = sessions[i];
                        if ((int)s.GetProcessID == _currentProcessId)
                        {
                            var peak = s.AudioMeterInformation.MasterPeakValue;
                            if (peak > maxPeak) maxPeak = peak;
                        }
                    }
                    catch { /* ignore */ }
                }
                return maxPeak;
            }
            catch
            {
                return 0f;
            }
        }
    }

    private AudioSessionControl? FindSessionLocked(string sessionId)
    {
        if (_sessionManager == null) return null;
        try
        {
            var sessions = _sessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                try
                {
                    var s = sessions[i];
                    if (string.Equals(s.GetSessionInstanceIdentifier, sessionId, StringComparison.OrdinalIgnoreCase))
                        return s;
                }
                catch { /* ignore */ }
            }
        }
        catch { /* ignore */ }
        return null;
    }

    private AudioSessionInfo? MapSession(AudioSessionControl session)
    {
        try
        {
            var instanceId = session.GetSessionInstanceIdentifier;
            if (string.IsNullOrEmpty(instanceId))
                instanceId = session.GetSessionIdentifier;

            int pid = (int)session.GetProcessID;
            string procName = ResolveProcessName(pid);
            string displayName = string.IsNullOrWhiteSpace(session.DisplayName) ? procName : session.DisplayName;
            float vol = session.SimpleAudioVolume.Volume;
            bool muted = session.SimpleAudioVolume.Mute;
            float peak = 0f;
            try { peak = session.AudioMeterInformation.MasterPeakValue; } catch { /* ignore */ }

            return new AudioSessionInfo
            {
                SessionId = instanceId ?? Guid.NewGuid().ToString(),
                ProcessId = pid,
                ProcessName = procName,
                DisplayName = displayName,
                Volume = vol,
                IsMuted = muted,
                PeakLevel = peak,
                IsActiveAudio = session.State == AudioSessionState.AudioSessionStateActive,
                IsCurrentProcess = pid == _currentProcessId
            };
        }
        catch
        {
            return null;
        }
    }

    private string ResolveProcessName(int pid)
    {
        if (pid == 0) return "System";
        var key = pid.ToString();
        if (_processNameCache.TryGetValue(key, out var cached))
            return cached;

        try
        {
            using var proc = Process.GetProcessById(pid);
            var name = proc.ProcessName;
            _processNameCache[key] = name;
            return name;
        }
        catch
        {
            return $"PID:{pid}";
        }
    }

    public void OnDeviceStateChanged(string deviceId, DeviceState newState)
        => RefreshDefaultDevice();

    public void OnDeviceAdded(string pwstrDeviceId) { }
    public void OnDeviceRemoved(string deviceId) => RefreshDefaultDevice();

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia)
        {
            _logger.LogInformation("Default audio render device changed to {DeviceId}", defaultDeviceId);
            RefreshDefaultDevice();
            DefaultDeviceChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _enumerator.UnregisterEndpointNotificationCallback(this);
        }
        catch { /* ignore */ }

        lock (_deviceLock)
        {
            if (_sessionManager != null)
            {
                _sessionManager.OnSessionCreated -= OnSessionCreated;
                _sessionManager.Dispose();
            }
            _defaultDevice?.Dispose();
        }
        _enumerator.Dispose();
    }
}
