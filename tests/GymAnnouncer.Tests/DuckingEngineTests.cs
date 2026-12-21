using Xunit;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using GymAnnouncer.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace GymAnnouncer.Tests;

public class DuckingEngineTests
{
    private sealed class FakeClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 5, 10, 10, 0, 0, TimeSpan.Zero);
        public DateTimeOffset LocalNow => UtcNow.ToLocalTime();
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeAudioSessionService : IAudioSessionService
    {
        public event EventHandler<AudioSessionInfo>? NewSessionDetected;
        public event EventHandler? DefaultDeviceChanged { add { } remove { } }

        public Dictionary<string, (string Proc, float Vol, bool Mute, bool Active)> Sessions { get; } = new();
        public float MasterVol { get; set; } = 0.8f;
        public bool MasterMute { get; set; }

        public IReadOnlyList<AudioSessionInfo> GetSessions()
            => Sessions.Select(kv => new AudioSessionInfo
            {
                SessionId = kv.Key,
                ProcessId = 100,
                ProcessName = kv.Value.Proc,
                DisplayName = kv.Value.Proc,
                Volume = kv.Value.Vol,
                IsMuted = kv.Value.Mute,
                PeakLevel = kv.Value.Active ? 0.5f : 0f,
                IsActiveAudio = kv.Value.Active,
                IsCurrentProcess = false
            }).ToList();

        public IReadOnlyList<AudioDeviceInfo> GetOutputDevices() => Array.Empty<AudioDeviceInfo>();
        public float GetMasterVolume() => MasterVol;
        public bool GetMasterMute() => MasterMute;
        public void SetMasterVolume(float volume01) => MasterVol = volume01;
        public void SetMasterMute(bool mute) => MasterMute = mute;

        public float? GetSessionVolume(string sessionId)
            => Sessions.TryGetValue(sessionId, out var s) ? s.Vol : null;

        public void SetSessionVolume(string sessionId, float volume01)
        {
            if (Sessions.TryGetValue(sessionId, out var s))
                Sessions[sessionId] = (s.Proc, volume01, s.Mute, s.Active);
        }

        public void SetSessionMute(string sessionId, bool mute)
        {
            if (Sessions.TryGetValue(sessionId, out var s))
                Sessions[sessionId] = (s.Proc, s.Vol, mute, s.Active);
        }

        public float GetMasterPeakLevel() => 0.5f;
        public float GetCurrentProcessPeakLevel() => 0f;

        public void SimulateNewSession(string id, string proc, float vol)
        {
            Sessions[id] = (proc, vol, false, true);
            NewSessionDetected?.Invoke(this, new AudioSessionInfo
            {
                SessionId = id,
                ProcessId = 200,
                ProcessName = proc,
                DisplayName = proc,
                Volume = vol,
                IsActiveAudio = true
            });
        }
    }

    private sealed class FakeAudioPlayerService : IAudioPlayerService
    {
        public HashSet<string> ExistingFiles { get; } = new();
        public List<string> PlayedFiles { get; } = new();
        public AudioEffectSettings? LastEffects { get; private set; }
        public bool LastVoiceClarity { get; private set; }
        public bool LastAutoTrimSilence { get; private set; }
        public bool ThrowOnPlay { get; set; }
        public Action? OnDuringPlay { get; set; }

        public bool FileExists(string filePath) => ExistingFiles.Contains(filePath);
        public Task<double> GetDurationSecondsAsync(string filePath, CancellationToken cancellationToken = default) => Task.FromResult(2.0);

        public Task PlayAsync(string filePath, float volume01, string? outputDeviceId, bool normalize, IProgress<double>? progress, CancellationToken cancellationToken, bool autoTrimSilence = false, AudioEffectSettings? effects = null, bool voiceClarity = false, IReadOnlyList<string>? secondaryOutputDeviceIds = null, string? ambientBedPath = null, float ambientBedVolume01 = 0.15f)
        {
            if (ThrowOnPlay) throw new InvalidOperationException("Playback error");
            PlayedFiles.Add(filePath);
            LastEffects = effects;
            LastVoiceClarity = voiceClarity;
            LastAutoTrimSilence = autoTrimSilence;
            OnDuringPlay?.Invoke();
            progress?.Report(1.0);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryRecoveryStore : IDuckingRecoveryStore
    {
        public DuckingRecoveryState? State { get; private set; }
        public Task SaveAsync(DuckingRecoveryState state, CancellationToken cancellationToken = default) { State = state; return Task.CompletedTask; }
        public void SaveSync(DuckingRecoveryState state) => State = state;
        public Task<DuckingRecoveryState?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(State);
        public Task ClearAsync(CancellationToken cancellationToken = default) { State = null; return Task.CompletedTask; }
        public void ClearSync() => State = null;
    }

    private sealed class InMemoryHistoryStore : IHistoryStore
    {
        public List<AnnouncementHistoryEntry> Entries { get; } = new();
        public Task AddAsync(AnnouncementHistoryEntry entry, CancellationToken cancellationToken = default) { Entries.Add(entry); return Task.CompletedTask; }
        public Task<IReadOnlyList<AnnouncementHistoryEntry>> QueryAsync(DateTimeOffset? fromUtc = null, DateTimeOffset? toUtc = null, AnnouncementHistoryStatus? status = null, string? search = null, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AnnouncementHistoryEntry>>(Entries);
        public Task ExportCsvAsync(string filePath, IEnumerable<AnnouncementHistoryEntry> entries, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default) { Entries.RemoveAll(e => e.Id == id); return Task.CompletedTask; }
        public Task ClearAsync(CancellationToken cancellationToken = default) { Entries.Clear(); return Task.CompletedTask; }
    }

    private sealed class NullNotificationService : INotificationService
    {
        public List<string> Errors { get; } = new();
        public void ShowInfo(string title, string message) { }
        public void ShowWarning(string title, string message) { }
        public void ShowError(string title, string message) => Errors.Add(message);
    }

    [Fact]
    public async Task DuckingEngine_Ducks_Plays_And_Restores_ExactOriginalVolume()
    {
        var sessions = new FakeAudioSessionService();
        sessions.Sessions["spotify"] = ("Spotify", 0.75f, false, true);
        sessions.Sessions["chrome"] = ("chrome", 0.50f, false, true);

        var player = new FakeAudioPlayerService();
        player.ExistingFiles.Add("water.mp3");

        float? spotifyVolDuringPlay = null;
        player.OnDuringPlay = () => spotifyVolDuringPlay = sessions.Sessions["spotify"].Vol;

        var recovery = new InMemoryRecoveryStore();
        var history = new InMemoryHistoryStore();
        var notif = new NullNotificationService();
        var engine = new DuckingEngine(sessions, player, recovery, history, notif, new FakeClock(), NullLogger<DuckingEngine>.Instance);

        var settings = new AudioSettings
        {
            DuckingMode = DuckingMode.PerApplication,
            DuckLevelMode = DuckLevelMode.AbsolutePercentage,
            DuckLevelPercent = 20,
            FadeOutMs = 40,
            FadeInMs = 40,
            ExcludedProcesses = new List<string> { "chrome" }
        };

        await engine.EnqueueAsync(new AnnouncementRequest { RuleName = "Water", FilePath = "water.mp3" }, settings);

        Assert.NotNull(spotifyVolDuringPlay);
        Assert.Equal(0.20f, spotifyVolDuringPlay.Value, 2);
        Assert.Equal(0.75f, sessions.Sessions["spotify"].Vol, 2); // Restored!
        Assert.Equal(0.50f, sessions.Sessions["chrome"].Vol, 2);  // Excluded!
        Assert.Null(recovery.State); // Cleared after restore
        Assert.Single(history.Entries);
        Assert.Equal(AnnouncementHistoryStatus.Played, history.Entries[0].Status);
    }

    [Fact]
    public async Task DuckingEngine_MissingFile_DoesNotDuck_And_LogsError()
    {
        var sessions = new FakeAudioSessionService();
        sessions.Sessions["spotify"] = ("Spotify", 0.80f, false, true);
        var player = new FakeAudioPlayerService();
        var recovery = new InMemoryRecoveryStore();
        var history = new InMemoryHistoryStore();
        var notif = new NullNotificationService();
        var engine = new DuckingEngine(sessions, player, recovery, history, notif, new FakeClock(), NullLogger<DuckingEngine>.Instance);

        await engine.EnqueueAsync(new AnnouncementRequest { RuleName = "Missing", FilePath = "missing.mp3" }, new AudioSettings());

        Assert.Equal(0.80f, sessions.Sessions["spotify"].Vol, 2);
        Assert.Single(notif.Errors);
        Assert.Single(history.Entries);
        Assert.Equal(AnnouncementHistoryStatus.Error, history.Entries[0].Status);
    }

    [Fact]
    public async Task DuckingEngine_RecoverOnStartup_RestoresCrashState()
    {
        var sessions = new FakeAudioSessionService();
        sessions.Sessions["spotify"] = ("Spotify", 0.15f, false, true);
        var recovery = new InMemoryRecoveryStore();
        await recovery.SaveAsync(new DuckingRecoveryState
        {
            Mode = DuckingMode.PerApplication,
            Sessions = new List<SessionRecoveryEntry>
            {
                new() { SessionId = "spotify", ProcessName = "Spotify", OriginalVolume = 0.85f, OriginalMuted = false }
            }
        });

        var engine = new DuckingEngine(sessions, new FakeAudioPlayerService(), recovery, new InMemoryHistoryStore(), new NullNotificationService(), new FakeClock(), NullLogger<DuckingEngine>.Instance);
        await engine.RecoverOnStartupAsync();

        Assert.Equal(0.85f, sessions.Sessions["spotify"].Vol, 2);
        Assert.Null(recovery.State);
    }

    [Fact]
    public async Task DuckingEngine_NewSessionDuringPlayback_IsDuckedAndRestored()
    {
        var sessions = new FakeAudioSessionService();
        sessions.Sessions["spotify"] = ("Spotify", 0.80f, false, true);

        var player = new FakeAudioPlayerService();
        player.ExistingFiles.Add("a.mp3");
        player.OnDuringPlay = () => sessions.SimulateNewSession("vlc", "vlc", 0.90f);

        var engine = new DuckingEngine(sessions, player, new InMemoryRecoveryStore(), new InMemoryHistoryStore(), new NullNotificationService(), new FakeClock(), NullLogger<DuckingEngine>.Instance);

        await engine.EnqueueAsync(new AnnouncementRequest { RuleName = "Test", FilePath = "a.mp3" }, new AudioSettings
        {
            DuckLevelPercent = 20,
            FadeOutMs = 20,
            FadeInMs = 20
        });

        Assert.Equal(0.80f, sessions.Sessions["spotify"].Vol, 2);
        Assert.Equal(0.90f, sessions.Sessions["vlc"].Vol, 2);
    }

    [Fact]
    public async Task DuckingEngine_ManualDuck_ForPushToTalk_DucksAndRestores()
    {
        var sessions = new FakeAudioSessionService();
        sessions.Sessions["spotify"] = ("Spotify", 0.70f, false, true);

        var engine = new DuckingEngine(sessions, new FakeAudioPlayerService(), new InMemoryRecoveryStore(), new InMemoryHistoryStore(), new NullNotificationService(), new FakeClock(), NullLogger<DuckingEngine>.Instance);
        var settings = new AudioSettings { DuckLevelPercent = 15, FadeOutMs = 20, FadeInMs = 20 };

        await engine.BeginManualDuckAsync(settings);
        Assert.Equal(0.15f, sessions.Sessions["spotify"].Vol, 2);

        await engine.EndManualDuckAsync();
        Assert.Equal(0.70f, sessions.Sessions["spotify"].Vol, 2);
    }

    [Fact]
    public async Task DuckingEngine_ForwardsAudioEffectSettings_ToPlayer()
    {
        var sessions = new FakeAudioSessionService();
        var player = new FakeAudioPlayerService();
        player.ExistingFiles.Add("a.mp3");

        var engine = new DuckingEngine(sessions, player, new InMemoryRecoveryStore(), new InMemoryHistoryStore(), new NullNotificationService(), new FakeClock(), NullLogger<DuckingEngine>.Instance);
        var settings = new AudioSettings
        {
            SkipDuckingIfNoAudioPlaying = true,
            Effects = new AudioEffectSettings
            {
                Type = AudioEffectType.Echo,
                MixPercent = 45,
                EchoDelayMs = 320,
                EchoFeedbackPercent = 40
            }
        };

        await engine.EnqueueAsync(new AnnouncementRequest { RuleName = "EchoTest", FilePath = "a.mp3" }, settings);

        Assert.NotNull(player.LastEffects);
        Assert.Equal(AudioEffectType.Echo, player.LastEffects!.Type);
        Assert.Equal(45, player.LastEffects.MixPercent);
        Assert.Equal(320, player.LastEffects.EchoDelayMs);
        Assert.Equal(40, player.LastEffects.EchoFeedbackPercent);
    }

    [Fact]
    public async Task DuckingEngine_RuleEffectOverride_OverridesGlobalEffect()
    {
        var sessions = new FakeAudioSessionService();
        var player = new FakeAudioPlayerService();
        player.ExistingFiles.Add("a.mp3");

        var engine = new DuckingEngine(sessions, player, new InMemoryRecoveryStore(), new InMemoryHistoryStore(), new NullNotificationService(), new FakeClock(), NullLogger<DuckingEngine>.Instance);
        var settings = new AudioSettings
        {
            SkipDuckingIfNoAudioPlaying = true,
            VoiceClarityEnabled = true,
            Effects = new AudioEffectSettings { Type = AudioEffectType.None, MixPercent = 55 }
        };

        await engine.EnqueueAsync(new AnnouncementRequest
        {
            RuleName = "OverrideTest",
            FilePath = "a.mp3",
            EffectOverride = AudioEffectType.Megaphone
        }, settings);

        Assert.NotNull(player.LastEffects);
        Assert.Equal(AudioEffectType.Megaphone, player.LastEffects!.Type);
        Assert.Equal(55, player.LastEffects.MixPercent);
        Assert.True(player.LastVoiceClarity);
    }

    [Fact]
    public async Task DuckingEngine_BilingualSecondaryFile_PlaysAfterPrimary()
    {
        var sessions = new FakeAudioSessionService();
        var player = new FakeAudioPlayerService();
        player.ExistingFiles.Add("tr.mp3");
        player.ExistingFiles.Add("en.mp3");

        var engine = new DuckingEngine(sessions, player, new InMemoryRecoveryStore(), new InMemoryHistoryStore(), new NullNotificationService(), new FakeClock(), NullLogger<DuckingEngine>.Instance);
        var settings = new AudioSettings { SkipDuckingIfNoAudioPlaying = true };

        await engine.EnqueueAsync(new AnnouncementRequest
        {
            RuleName = "BilingualTest",
            FilePath = "tr.mp3",
            SecondaryFilePath = "en.mp3"
        }, settings);

        Assert.Equal(new[] { "tr.mp3", "en.mp3" }, player.PlayedFiles);
    }

    [Fact]
    public async Task DuckingEngine_DisablesAutoTrimSilence_ForTtsRequestsAndSynthesizedTtsFiles()
    {
        var sessions = new FakeAudioSessionService();
        var player = new FakeAudioPlayerService();
        player.ExistingFiles.Add("custom_recording.mp3");
        player.ExistingFiles.Add(@"C:\lib\quick_tts_20261221_120000_ab12cd.wav");
        player.ExistingFiles.Add("manual_voice.wav");

        var engine = new DuckingEngine(sessions, player, new InMemoryRecoveryStore(), new InMemoryHistoryStore(), new NullNotificationService(), new FakeClock(), NullLogger<DuckingEngine>.Instance);
        var settings = new AudioSettings
        {
            SkipDuckingIfNoAudioPlaying = true,
            AutoTrimSilence = true
        };

        await engine.EnqueueAsync(new AnnouncementRequest
        {
            RuleName = "Normal",
            FilePath = "custom_recording.mp3"
        }, settings);
        Assert.True(player.LastAutoTrimSilence);

        await engine.EnqueueAsync(new AnnouncementRequest
        {
            RuleName = "QuickTtsByPath",
            FilePath = @"C:\lib\quick_tts_20261221_120000_ab12cd.wav"
        }, settings);
        Assert.False(player.LastAutoTrimSilence);

        await engine.EnqueueAsync(new AnnouncementRequest
        {
            RuleName = "ExplicitTtsFlag",
            FilePath = "manual_voice.wav",
            IsTts = true
        }, settings);
        Assert.False(player.LastAutoTrimSilence);
    }
}
