using GymAnnouncer.Core.Models;

namespace GymAnnouncer.Core.Interfaces;

public interface IAudioSessionService
{
    event EventHandler<AudioSessionInfo>? NewSessionDetected;
    event EventHandler? DefaultDeviceChanged;

    IReadOnlyList<AudioSessionInfo> GetSessions();
    IReadOnlyList<AudioDeviceInfo> GetOutputDevices();

    float GetMasterVolume();
    bool GetMasterMute();
    void SetMasterVolume(float volume01);
    void SetMasterMute(bool mute);

    float? GetSessionVolume(string sessionId);
    void SetSessionVolume(string sessionId, float volume01);
    void SetSessionMute(string sessionId, bool mute);

    float GetMasterPeakLevel();
    float GetCurrentProcessPeakLevel();
}
