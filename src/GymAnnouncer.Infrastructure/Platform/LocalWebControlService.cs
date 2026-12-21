using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using GymAnnouncer.Core.Services;
using GymAnnouncer.Infrastructure.Storage;
using Microsoft.Extensions.Logging;

namespace GymAnnouncer.Infrastructure.Platform;

public sealed class LocalWebControlService : IDisposable
{
    private readonly AnnouncementSchedulerService _scheduler;
    private readonly DuckingEngine _duckingEngine;
    private readonly ITtsService _ttsService;
    private readonly ILogger<LocalWebControlService> _logger;
    private readonly IMediaTransportService? _mediaTransport;
    private readonly WorkoutTimerService? _workoutTimer;

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private AppSettings _settings = new();

    public bool IsListening { get; private set; }
    public string ActiveUrl { get; private set; } = string.Empty;

    public LocalWebControlService(
        AnnouncementSchedulerService scheduler,
        DuckingEngine duckingEngine,
        ITtsService ttsService,
        ILogger<LocalWebControlService> logger,
        IMediaTransportService? mediaTransport = null,
        WorkoutTimerService? workoutTimer = null)
    {
        _scheduler = scheduler;
        _duckingEngine = duckingEngine;
        _ttsService = ttsService;
        _logger = logger;
        _mediaTransport = mediaTransport;
        _workoutTimer = workoutTimer;
    }

    public void Configure(AppSettings settings)
    {
        _settings = settings;
        if (settings.WebControlEnabled)
            Start(settings.WebControlPort);
        else
            Stop();
    }

    public void Start(int port)
    {
        Stop();
        var localIp = GetLocalIpAddress();
        try
        {
            _listener = new TcpListener(IPAddress.Any, port);
            _listener.Start();
            ActiveUrl = $"http://{localIp}:{port}/";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not start local web control server on port {Port}.", port);
            try { _listener?.Stop(); } catch { /* ignore */ }
            _listener = null;
            IsListening = false;
            ActiveUrl = string.Empty;
            return;
        }

        IsListening = true;
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => ListenLoopAsync(_cts.Token));
        _logger.LogInformation("Local web control listening at {Url}", ActiveUrl);
    }

    public void Stop()
    {
        IsListening = false;
        ActiveUrl = string.Empty;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        try { _listener?.Stop(); } catch { /* ignore */ }
        _listener = null;
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener != null)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex) { _logger.LogDebug(ex, "Web listener error."); }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using var clientScope = client;
        try
        {
            client.ReceiveTimeout = 5000;
            client.SendTimeout = 5000;
            await using var stream = client.GetStream();

            var (method, path, body, pinHeader) = await ReadHttpRequestAsync(stream, ct);
            if (string.IsNullOrEmpty(method))
                return;

            if (method == "GET" && path == "/")
            {
                await WriteResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", BuildMobileHtml(), ct);
                return;
            }

            if (method == "POST" && path == "/api/auth")
            {
                var requiredPin = _settings.WebControlPin?.Trim() ?? string.Empty;
                var providedPin = string.Empty;
                if (!string.IsNullOrWhiteSpace(body))
                {
                    var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("pin", out var pinEl))
                        providedPin = pinEl.GetString()?.Trim() ?? string.Empty;
                }
                if (string.IsNullOrEmpty(requiredPin) || string.Equals(requiredPin, providedPin, StringComparison.Ordinal))
                    await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}", ct);
                else
                    await WriteResponseAsync(stream, 401, "Unauthorized", "application/json; charset=utf-8", "{\"ok\":false}", ct);
                return;
            }

            if (!IsAuthorized(pinHeader))
            {
                await WriteResponseAsync(stream, 401, "Unauthorized", "application/json; charset=utf-8", "{\"error\":\"pin_required\"}", ct);
                return;
            }

            if (method == "GET" && path == "/api/status")
            {
                var (nextRule, nextTime) = _scheduler.GetNextScheduled();
                var audio = _settings.GetActiveProfile().AudioSettings;
                var mediaTitle = _mediaTransport != null ? await _mediaTransport.GetCurrentMediaTitleAsync(ct) : null;
                var workout = _workoutTimer?.GetSnapshot();
                var json = JsonSerializer.Serialize(new
                {
                    running = _scheduler.IsRunning,
                    paused = _scheduler.IsPaused,
                    playing = _duckingEngine.State != DuckingState.Idle,
                    emergencyActive = _duckingEngine.IsEmergencyActive,
                    currentRule = _duckingEngine.CurrentRuleName ?? string.Empty,
                    mediaTitle = mediaTitle ?? string.Empty,
                    nextRule = nextRule?.Name ?? "-",
                    nextTime = nextTime?.ToString("HH:mm") ?? "--:--",
                    announcementVolume = audio.AnnouncementVolumePercent,
                    duckLevel = audio.DuckLevelPercent,
                    effectType = (audio.Effects?.Type ?? AudioEffectType.None).ToString(),
                    effectMix = audio.Effects?.MixPercent ?? 35,
                    workout = workout == null ? null : new
                    {
                        running = workout.IsRunning,
                        phase = workout.Phase.ToString(),
                        round = workout.CurrentRound,
                        totalRounds = workout.TotalRounds,
                        remainingSeconds = workout.RemainingSeconds
                    }
                });
                await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", json, ct);
                return;
            }

            if (method == "GET" && path == "/api/rules")
            {
                var rules = _settings.GetActiveProfile().Rules
                    .Where(r => r.IsEnabled)
                    .OrderBy(r => r.SortOrder)
                    .Select(r => new { id = r.Id, name = r.Name })
                    .ToList();
                await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", JsonSerializer.Serialize(rules), ct);
                return;
            }

            if (method == "POST" && path == "/api/play-rule")
            {
                if (!string.IsNullOrWhiteSpace(body))
                {
                    var doc = JsonDocument.Parse(body);
                    var id = doc.RootElement.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                    if (Guid.TryParse(id, out var ruleId))
                    {
                        var rule = _settings.GetActiveProfile().Rules.FirstOrDefault(r => r.Id == ruleId);
                        if (rule != null) _ = _scheduler.PlayRuleNowAsync(rule);
                    }
                }
                await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}", ct);
                return;
            }

            if (method == "POST" && path == "/api/audio")
            {
                if (!string.IsNullOrWhiteSpace(body))
                {
                    var doc = JsonDocument.Parse(body);
                    var audio = _settings.GetActiveProfile().AudioSettings;
                    if (doc.RootElement.TryGetProperty("announcementVolume", out var volEl) && volEl.TryGetInt32(out var vol))
                        audio.AnnouncementVolumePercent = Math.Clamp(vol, 0, 100);
                    if (doc.RootElement.TryGetProperty("duckLevel", out var duckEl) && duckEl.TryGetInt32(out var duck))
                        audio.DuckLevelPercent = Math.Clamp(duck, 0, 100);
                    audio.Effects ??= new AudioEffectSettings();
                    if (doc.RootElement.TryGetProperty("effectType", out var effEl) && Enum.TryParse<AudioEffectType>(effEl.GetString(), true, out var effType))
                        audio.Effects.Type = effType;
                    if (doc.RootElement.TryGetProperty("effectMix", out var mixEl) && mixEl.TryGetInt32(out var mix))
                        audio.Effects.MixPercent = Math.Clamp(mix, 0, 100);
                }
                await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}", ct);
                return;
            }

            if (method == "POST" && path == "/api/stop")
            {
                _duckingEngine.CancelAll();
                await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}", ct);
                return;
            }

            if (method == "POST" && path == "/api/pause")
            {
                _scheduler.PauseFor(TimeSpan.FromMinutes(15));
                await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}", ct);
                return;
            }

            if (method == "POST" && path == "/api/resume")
            {
                _scheduler.Resume();
                await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}", ct);
                return;
            }

            if (method == "POST" && path == "/api/play-next")
            {
                var (nextRule, _) = _scheduler.GetNextScheduled();
                var rule = nextRule ?? _settings.GetActiveProfile().Rules.FirstOrDefault(r => r.IsEnabled);
                if (rule != null) _ = _scheduler.PlayRuleNowAsync(rule);
                await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}", ct);
                return;
            }

            if (method == "POST" && (path == "/api/tts" || path == "/api/webhook/tts"))
            {
                if (!string.IsNullOrWhiteSpace(body))
                {
                    var doc = JsonDocument.Parse(body);
                    var rawText = doc.RootElement.TryGetProperty("text", out var txtEl) ? (txtEl.GetString() ?? "") : "";
                    var text = TtsTemplateResolver.Resolve(rawText, _settings, DateTimeOffset.Now);
                    var voice = doc.RootElement.TryGetProperty("voice", out var vEl) ? vEl.GetString() : _settings.TtsVoiceName;
                    var priority = doc.RootElement.TryGetProperty("priority", out var pEl) && pEl.TryGetInt32(out var p) ? p : 10;

                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        var wav = Path.Combine(AppPaths.AudioLibraryDirectory, $"remote_tts_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}.wav");
                        var actualPath = await _ttsService.SynthesizeToWavAsync(text, wav, voiceName: voice ?? _settings.TtsVoiceName, rate: _settings.TtsRate);
                        await _duckingEngine.EnqueueAsync(new AnnouncementRequest
                        {
                            RuleName = path == "/api/webhook/tts" ? "Webhook TTS" : "Mobil TTS Anons",
                            FilePath = actualPath,
                            Priority = priority,
                            IsManual = true,
                            IsTts = true
                        }, _settings.GetActiveProfile().AudioSettings);
                    }
                }
                await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}", ct);
                return;
            }

            if (method == "POST" && path == "/api/webhook/play")
            {
                bool matched = false;
                if (!string.IsNullOrWhiteSpace(body))
                {
                    var doc = JsonDocument.Parse(body);
                    var rules = _settings.GetActiveProfile().Rules;
                    AnnouncementRule? rule = null;
                    if (doc.RootElement.TryGetProperty("ruleId", out var idEl) && Guid.TryParse(idEl.GetString(), out var rid))
                        rule = rules.FirstOrDefault(r => r.Id == rid);
                    else if (doc.RootElement.TryGetProperty("ruleName", out var nameEl))
                    {
                        var name = nameEl.GetString() ?? "";
                        rule = rules.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
                    }
                    if (rule != null)
                    {
                        matched = true;
                        _ = _scheduler.PlayRuleNowAsync(rule);
                    }
                }
                await WriteResponseAsync(stream, matched ? 200 : 404, matched ? "OK" : "Not Found",
                    "application/json; charset=utf-8", matched ? "{\"ok\":true}" : "{\"ok\":false,\"error\":\"rule_not_found\"}", ct);
                return;
            }

            if (method == "POST" && path == "/api/emergency/start")
            {
                var audioPath = _settings.EmergencyAudioPath;
                if (string.IsNullOrWhiteSpace(audioPath) || !File.Exists(audioPath))
                {
                    var emergencyText = !string.IsNullOrWhiteSpace(_settings.EmergencyTtsText)
                        ? _settings.EmergencyTtsText
                        : "Dikkat! Acil durum anonsu. Lütfen en yakın acil çıkış kapılarını kullanarak salonu sakin bir şekilde terk ediniz.";
                    var wav = Path.Combine(AppPaths.AudioLibraryDirectory, "emergency_tts.wav");
                    audioPath = await _ttsService.SynthesizeToWavAsync(emergencyText, wav, _settings.TtsVoiceName, _settings.TtsRate, ct);
                }
                _ = _duckingEngine.TriggerEmergencyAsync(audioPath, _settings.GetActiveProfile().AudioSettings);
                await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}", ct);
                return;
            }

            if (method == "POST" && path == "/api/emergency/stop")
            {
                _duckingEngine.StopEmergency();
                await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}", ct);
                return;
            }

            if (method == "POST" && path == "/api/workout/start" && _workoutTimer != null)
            {
                _workoutTimer.Start(_settings.WorkoutTimer);
                await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}", ct);
                return;
            }

            if (method == "POST" && path == "/api/workout/stop" && _workoutTimer != null)
            {
                _workoutTimer.Stop();
                await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}", ct);
                return;
            }

            await WriteResponseAsync(stream, 404, "Not Found", "text/plain; charset=utf-8", "Not Found", ct);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error handling web request.");
        }
    }

    private bool IsAuthorized(string pinHeader)
    {
        var requiredPin = _settings.WebControlPin?.Trim();
        var requiredToken = _settings.WebControlApiToken?.Trim();
        if (string.IsNullOrEmpty(requiredPin) && string.IsNullOrEmpty(requiredToken))
            return true;
        if (!string.IsNullOrEmpty(requiredPin) && string.Equals(requiredPin, pinHeader.Trim(), StringComparison.Ordinal))
            return true;
        if (!string.IsNullOrEmpty(requiredToken) && string.Equals(requiredToken, pinHeader.Trim(), StringComparison.Ordinal))
            return true;
        return false;
    }

    private static async Task<(string Method, string Path, string Body, string PinHeader)> ReadHttpRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[8192];
        var ms = new MemoryStream();
        int headerEnd = -1;

        while (headerEnd < 0 && ms.Length < 65536)
        {
            int read = await stream.ReadAsync(buffer, ct);
            if (read <= 0) break;
            ms.Write(buffer, 0, read);
            headerEnd = FindHeaderEnd(ms.GetBuffer(), (int)ms.Length);
        }

        if (headerEnd < 0)
            return (string.Empty, string.Empty, string.Empty, string.Empty);

        var raw = ms.GetBuffer();
        var totalLen = (int)ms.Length;
        var headerText = Encoding.ASCII.GetString(raw, 0, headerEnd);
        var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
            return (string.Empty, string.Empty, string.Empty, string.Empty);

        var requestParts = lines[0].Split(' ');
        if (requestParts.Length < 2)
            return (string.Empty, string.Empty, string.Empty, string.Empty);

        var method = requestParts[0].ToUpperInvariant();
        var rawTarget = requestParts[1];
        var queryIdx = rawTarget.IndexOf('?');
        var path = queryIdx >= 0 ? rawTarget[..queryIdx] : rawTarget;

        int contentLength = 0;
        var pinHeader = string.Empty;
        for (int i = 1; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(lines[i]["Content-Length:".Length..].Trim(), out var len) && len > 0)
            {
                contentLength = Math.Min(len, 1024 * 1024);
            }
            else if (lines[i].StartsWith("X-Pin:", StringComparison.OrdinalIgnoreCase) ||
                     lines[i].StartsWith("X-Api-Token:", StringComparison.OrdinalIgnoreCase))
            {
                var idx = lines[i].IndexOf(':');
                if (idx > 0) pinHeader = lines[i][(idx + 1)..].Trim();
            }
        }

        var body = string.Empty;
        if (contentLength > 0)
        {
            int bodyStart = headerEnd + 4;
            int alreadyRead = Math.Max(0, totalLen - bodyStart);
            var bodyBytes = new byte[contentLength];
            int copied = Math.Min(alreadyRead, contentLength);
            if (copied > 0)
                Buffer.BlockCopy(raw, bodyStart, bodyBytes, 0, copied);

            while (copied < contentLength)
            {
                int read = await stream.ReadAsync(bodyBytes.AsMemory(copied, contentLength - copied), ct);
                if (read <= 0) break;
                copied += read;
            }
            body = Encoding.UTF8.GetString(bodyBytes, 0, copied);
        }

        return (method, path, body, pinHeader);
    }

    private static int FindHeaderEnd(byte[] data, int length)
    {
        for (int i = 0; i <= length - 4; i++)
        {
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                return i;
        }
        return -1;
    }

    private static async Task WriteResponseAsync(
        NetworkStream stream,
        int status,
        string reason,
        string contentType,
        string content,
        CancellationToken ct)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(content);
        var header = $"HTTP/1.1 {status} {reason}\r\n" +
                     $"Content-Type: {contentType}\r\n" +
                     $"Content-Length: {bodyBytes.Length}\r\n" +
                     "Connection: close\r\n\r\n";
        var headerBytes = Encoding.ASCII.GetBytes(header);
        await stream.WriteAsync(headerBytes, ct);
        await stream.WriteAsync(bodyBytes, ct);
        await stream.FlushAsync(ct);
    }

    private static string GetLocalIpAddress()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            socket.Connect("8.8.8.8", 65530);
            if (socket.LocalEndPoint is IPEndPoint endPoint && !IPAddress.IsLoopback(endPoint.Address))
                return endPoint.Address.ToString();
        }
        catch { /* fallback below */ }

        try
        {
            var host = Dns.GetHostEntry(Dns.GetHostName());
            var ip = host.AddressList.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
            return ip?.ToString() ?? "localhost";
        }
        catch { return "localhost"; }
    }

    private static string BuildMobileHtml() => """
<!DOCTYPE html>
<html lang="tr">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover" />
<title>GymAnnouncer Uzaktan Kontrol</title>
<style>
  :root {
    --bg: #F2F2F7;
    --card: #FFFFFF;
    --secondary: #F5F5F8;
    --text: #1C1C1E;
    --muted: #6E6E73;
    --border: rgba(60,60,67,.12);
    --blue: #007AFF;
    --blue-tint: rgba(0,122,255,.12);
    --green: #34C759;
    --green-tint: rgba(52,199,89,.14);
    --orange: #FF9500;
    --orange-tint: rgba(255,149,0,.14);
    --red: #FF3B30;
    --red-tint: rgba(255,59,48,.13);
    --shadow: 0 8px 24px rgba(0,0,0,.06);
  }
  @media (prefers-color-scheme: dark) {
    :root {
      --bg: #0E0E12;
      --card: #1C1C22;
      --secondary: #26262E;
      --text: #F5F5F7;
      --muted: #9A9AA3;
      --border: rgba(255,255,255,.10);
      --blue: #0A84FF;
      --blue-tint: rgba(10,132,255,.18);
      --green: #30D158;
      --green-tint: rgba(48,209,88,.18);
      --orange: #FF9F0A;
      --orange-tint: rgba(255,159,10,.18);
      --red: #FF453A;
      --red-tint: rgba(255,69,58,.18);
      --shadow: 0 10px 28px rgba(0,0,0,.35);
    }
  }
  * { box-sizing: border-box; -webkit-tap-highlight-color: transparent; }
  body {
    font-family: -apple-system, BlinkMacSystemFont, "SF Pro Text", "Segoe UI", Roboto, sans-serif;
    background: var(--bg);
    color: var(--text);
    margin: 0;
    padding: 18px 16px 36px;
  }
  .wrap { max-width: 460px; margin: 0 auto; }
  .header {
    display: flex; align-items: center; justify-content: space-between;
    margin-bottom: 16px; padding: 2px 4px;
  }
  .brand { display: flex; align-items: center; gap: 10px; }
  .logo {
    width: 38px; height: 38px; border-radius: 11px;
    background: linear-gradient(135deg, #007AFF, #5856D6);
    display: grid; place-items: center; font-size: 19px; color: #fff;
    box-shadow: 0 4px 12px rgba(0,122,255,.32);
  }
  .title { font-size: 20px; font-weight: 700; letter-spacing: -.3px; line-height: 1.1; }
  .subtitle { font-size: 12px; color: var(--muted); margin-top: 2px; }
  .pill {
    display: inline-flex; align-items: center; gap: 6px;
    padding: 6px 11px; border-radius: 999px; font-size: 12px; font-weight: 600;
    background: var(--secondary); color: var(--muted);
  }
  .pill.run { background: var(--green-tint); color: var(--green); }
  .pill.pause { background: var(--orange-tint); color: var(--orange); }
  .pill.stop { background: var(--red-tint); color: var(--red); }
  .dot { width: 8px; height: 8px; border-radius: 50%; background: currentColor; }
  .pill.run .dot { animation: pulse 1.6s infinite; }
  @keyframes pulse { 0%,100%{opacity:1;transform:scale(1)} 50%{opacity:.45;transform:scale(.85)} }

  .card {
    background: var(--card); border-radius: 18px; padding: 16px;
    margin-bottom: 14px; box-shadow: var(--shadow); border: 1px solid var(--border);
  }
  .now-playing {
    display: none; border: 1.5px solid var(--blue);
    background: linear-gradient(180deg, var(--blue-tint), var(--card));
  }
  .now-playing.active { display: block; }
  .np-top { display: flex; align-items: center; justify-content: space-between; gap: 10px; }
  .np-label { font-size: 11px; font-weight: 700; text-transform: uppercase; letter-spacing: .6px; color: var(--blue); }
  .np-name { font-size: 17px; font-weight: 700; margin-top: 4px; }

  .section-label {
    font-size: 12px; font-weight: 700; text-transform: uppercase;
    letter-spacing: .5px; color: var(--muted); margin: 0 0 10px;
  }
  .next-box {
    display: flex; align-items: center; justify-content: space-between;
    background: var(--secondary); border-radius: 12px; padding: 12px 14px; margin-bottom: 12px;
  }
  .next-name { font-size: 15px; font-weight: 600; }
  .next-time {
    font-size: 16px; font-weight: 700; color: var(--blue);
    background: var(--blue-tint); padding: 4px 10px; border-radius: 8px;
  }

  button {
    width: 100%; border: 0; border-radius: 13px; padding: 13px 14px;
    font-size: 15px; font-weight: 600; cursor: pointer;
    transition: transform .1s ease, opacity .15s ease;
    display: inline-flex; align-items: center; justify-content: center; gap: 8px;
  }
  button:active { transform: scale(.97); opacity: .9; }
  .btn-primary { background: var(--blue); color: #fff; }
  .btn-tint { background: var(--blue-tint); color: var(--blue); }
  .btn-green { background: var(--green-tint); color: var(--green); }
  .btn-danger { background: var(--red); color: #fff; width: auto; padding: 9px 13px; font-size: 13px; border-radius: 10px; }
  .row-2 { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; margin-top: 8px; }

  textarea {
    width: 100%; border: 1px solid var(--border); background: var(--secondary);
    color: var(--text); border-radius: 12px; padding: 12px;
    font-family: inherit; font-size: 15px; min-height: 84px; resize: vertical;
    outline: none; margin-bottom: 10px;
  }
  textarea:focus { border-color: var(--blue); }
  .chips { display: flex; flex-wrap: wrap; gap: 6px; margin-bottom: 10px; }
  .chip {
    width: auto; background: var(--secondary); color: var(--muted);
    font-size: 12px; font-weight: 600; padding: 6px 10px; border-radius: 999px;
    border: 1px solid var(--border);
  }
  .toast {
    position: fixed; left: 50%; bottom: 20px; transform: translateX(-50%) translateY(20px);
    background: #1C1C1E; color: #fff; padding: 10px 16px; border-radius: 999px;
    font-size: 13px; font-weight: 600; opacity: 0; pointer-events: none;
    transition: opacity .2s ease, transform .2s ease; box-shadow: 0 8px 20px rgba(0,0,0,.25);
  }
  .toast.show { opacity: 1; transform: translateX(-50%) translateY(0); }
  .sb-grid { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; }
  .sb-btn {
    background: var(--secondary); color: var(--text); border: 1px solid var(--border);
    font-size: 13px; padding: 11px 10px; justify-content: flex-start; text-align: left;
  }
  .slider-row { margin-bottom: 12px; }
  .slider-head { display: flex; justify-content: space-between; font-size: 13px; font-weight: 600; margin-bottom: 6px; }
  .slider-val { color: var(--blue); font-weight: 700; }
  input[type=range] { width: 100%; accent-color: var(--blue); }
  input[type=text], input[type=password] {
    width: 100%; border: 1px solid var(--border); background: var(--secondary);
    color: var(--text); border-radius: 10px; padding: 10px 12px; font-size: 14px; outline: none;
  }
  .tpl-row { display: flex; gap: 6px; margin-bottom: 10px; }
  .tpl-row button { width: auto; padding: 9px 11px; font-size: 12px; border-radius: 10px; white-space: nowrap; }
  .pin-modal {
    position: fixed; inset: 0; background: rgba(0,0,0,.55); backdrop-filter: blur(6px);
    display: none; align-items: center; justify-content: center; padding: 20px; z-index: 50;
  }
  .pin-modal.show { display: flex; }
  .pin-box { width: 100%; max-width: 340px; }
</style>
</head>
<body>
  <div class="wrap">
    <div class="header">
      <div class="brand">
        <div class="logo">🔊</div>
        <div>
          <div class="title">GymAnnouncer</div>
          <div class="subtitle">Yerel Ağ Uzaktan Kontrol</div>
        </div>
      </div>
      <div id="statusPill" class="pill"><span class="dot"></span><span id="statusText">Yükleniyor</span></div>
    </div>

    <div id="nowPlayingCard" class="card now-playing">
      <div class="np-top">
        <div>
          <div class="np-label">Şimdi Çalınıyor</div>
          <div id="currentRule" class="np-name">-</div>
        </div>
        <button class="btn-danger" onclick="post('/api/stop','Anons durduruldu')">⏹ Durdur</button>
      </div>
    </div>

    <div class="card">
      <div class="section-label">Zamanlayıcı</div>
      <div class="next-box">
        <div>
          <div style="font-size:12px;color:var(--muted)">Sonraki Anons</div>
          <div id="nextRule" class="next-name">-</div>
        </div>
        <div id="nextTime" class="next-time">--:--</div>
      </div>
      <button class="btn-primary" onclick="post('/api/play-next','Sonraki anons başlatıldı')">▶ Sonraki Anonsu Şimdi Çal</button>
      <div class="row-2">
        <button class="btn-tint" onclick="post('/api/pause','15 dk duraklatıldı')">⏸ 15 dk Duraklat</button>
        <button class="btn-green" onclick="post('/api/resume','Devam edildi')">▶ Devam Et</button>
      </div>
      <div id="mediaInfo" style="margin-top:8px;font-size:12px;color:var(--muted);display:none">🎵 <span id="mediaTitle"></span></div>
    </div>

    <div class="card">
      <div class="section-label">Acil Durum &amp; HIIT Zamanlayıcı</div>
      <div class="row-2" style="margin-top:0">
        <button id="emgBtn" class="btn-danger" style="width:100%" onclick="toggleEmergency()">🚨 Acil Durum</button>
        <button id="hiitBtn" class="btn-tint" onclick="toggleWorkout()">⏱ HIIT Başlat</button>
      </div>
      <div id="hiitStatus" style="margin-top:8px;font-size:13px;font-weight:600;color:var(--blue);display:none"></div>
    </div>

    <div class="card">
      <div class="section-label">Hızlı Anonslar (Soundboard)</div>
      <div id="soundboard" class="sb-grid">
        <div style="font-size:13px;color:var(--muted)">Yükleniyor...</div>
      </div>
    </div>

    <div class="card">
      <div class="section-label">Ses &amp; Müzik Kısma</div>
      <div class="slider-row">
        <div class="slider-head"><span>Anons Sesi</span><span id="volVal" class="slider-val">90%</span></div>
        <input id="volSlider" type="range" min="0" max="100" value="90" oninput="document.getElementById('volVal').textContent=this.value+'%'" onchange="saveAudio()" />
      </div>
      <div class="slider-row">
        <div class="slider-head"><span>Müzik Kısma Seviyesi</span><span id="duckVal" class="slider-val">20%</span></div>
        <input id="duckSlider" type="range" min="0" max="100" value="20" oninput="document.getElementById('duckVal').textContent=this.value+'%'" onchange="saveAudio()" />
      </div>
      <div class="slider-row">
        <div class="slider-head"><span>Anons Ses Efekti</span></div>
        <select id="effectSelect" onchange="saveAudio()" style="width:100%;padding:10px;border-radius:10px;border:1px solid var(--border);background:var(--bg);color:var(--text);font-size:15px">
          <option value="None">Efekt Yok</option>
          <option value="Echo">Yankı (Echo)</option>
          <option value="Reverb">Salon (Reverb)</option>
          <option value="Megaphone">Megafon</option>
          <option value="Radio">Radyo</option>
        </select>
      </div>
      <div class="slider-row" style="margin-bottom:0">
        <div class="slider-head"><span>Efekt Yoğunluğu</span><span id="mixVal" class="slider-val">35%</span></div>
        <input id="mixSlider" type="range" min="5" max="100" value="35" oninput="document.getElementById('mixVal').textContent=this.value+'%'" onchange="saveAudio()" />
      </div>
    </div>

    <div class="card">
      <div class="section-label">Canlı Metin Anonsu (TTS)</div>
      <div class="tpl-row">
        <input id="quickVar" type="text" placeholder="Plaka veya üye adı (örn: 34 ABC 123)" />
        <button class="btn-tint" onclick="speakTemplate('plate')">🚗 Plaka</button>
        <button class="btn-tint" onclick="speakTemplate('member')">👤 İsim</button>
      </div>
      <div class="chips">
        <button class="chip" onclick="fillTts('Sayın üyelerimiz, salonumuz 15 dakika sonra kapanacaktır.')">Kapanış</button>
        <button class="chip" onclick="fillTts('Lütfen kullandığınız ağırlıkları yerine bırakmayı unutmayınız.')">Ekipman</button>
      </div>
      <textarea id="ttsText" placeholder="Okunacak anons metnini yazın..."></textarea>
      <button class="btn-primary" onclick="sendTts()">📢 Anonsu Oku</button>
    </div>
  </div>

  <div id="pinModal" class="pin-modal">
    <div class="card pin-box">
      <div class="section-label">Web Kontrol Kilidi</div>
      <div style="font-size:14px;margin-bottom:10px">Devam etmek için PIN kodunu girin:</div>
      <input id="pinInput" type="password" inputmode="numeric" placeholder="PIN" style="margin-bottom:10px" />
      <button class="btn-primary" onclick="submitPin()">🔓 Kilidi Aç</button>
    </div>
  </div>

  <div id="toast" class="toast"></div>

<script>
let toastTimer;
let pin = localStorage.getItem('gym_pin') || '';
function apiFetch(url, opts={}){
  opts.headers = Object.assign({}, opts.headers || {}, pin ? {'X-Pin': pin} : {});
  return fetch(url, opts);
}
function showToast(msg){
  const el = document.getElementById('toast');
  el.textContent = msg;
  el.classList.add('show');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => el.classList.remove('show'), 2200);
}
function fillTts(txt){
  const el = document.getElementById('ttsText');
  el.value = txt;
  el.focus();
}
async function submitPin(){
  const val = document.getElementById('pinInput').value.trim();
  const r = await fetch('/api/auth', {method:'POST', headers:{'Content-Type':'application/json'}, body:JSON.stringify({pin:val})});
  if (r.ok) {
    pin = val;
    localStorage.setItem('gym_pin', pin);
    document.getElementById('pinModal').classList.remove('show');
    loadRules();
    refresh();
  } else {
    showToast('Hatalı PIN');
  }
}
async function loadRules(){
  try {
    const r = await apiFetch('/api/rules');
    if (r.status === 401) return;
    const list = await r.json();
    const box = document.getElementById('soundboard');
    if (!list.length) { box.innerHTML = '<div style="font-size:13px;color:var(--muted)">Aktif kural yok</div>'; return; }
    box.innerHTML = '';
    list.forEach(item => {
      const b = document.createElement('button');
      b.className = 'sb-btn';
      b.textContent = '▶ ' + item.name;
      b.onclick = () => post('/api/play-rule', item.name + ' başlatıldı', {id: item.id});
      box.appendChild(b);
    });
  } catch {}
}
async function refresh(){
  try {
    const r = await apiFetch('/api/status');
    if (r.status === 401) {
      document.getElementById('pinModal').classList.add('show');
      return;
    }
    const d = await r.json();
    const pill = document.getElementById('statusPill');
    const st = document.getElementById('statusText');
    pill.className = 'pill ' + (d.paused ? 'pause' : (d.running ? 'run' : 'stop'));
    st.textContent = d.paused ? 'Duraklatıldı' : (d.running ? 'Çalışıyor' : 'Durduruldu');
    document.getElementById('nextRule').textContent = d.nextRule || '-';
    document.getElementById('nextTime').textContent = d.nextTime || '--:--';
    if (typeof d.announcementVolume === 'number') {
      document.getElementById('volSlider').value = d.announcementVolume;
      document.getElementById('volVal').textContent = d.announcementVolume + '%';
    }
    if (typeof d.duckLevel === 'number') {
      document.getElementById('duckSlider').value = d.duckLevel;
      document.getElementById('duckVal').textContent = d.duckLevel + '%';
    }
    if (d.effectType) {
      document.getElementById('effectSelect').value = d.effectType;
    }
    if (typeof d.effectMix === 'number') {
      document.getElementById('mixSlider').value = d.effectMix;
      document.getElementById('mixVal').textContent = d.effectMix + '%';
    }
    const np = document.getElementById('nowPlayingCard');
    if (d.playing) {
      np.classList.add('active');
      document.getElementById('currentRule').textContent = d.currentRule || 'Anons';
    } else {
      np.classList.remove('active');
    }
    const mi = document.getElementById('mediaInfo');
    if (d.mediaTitle) {
      mi.style.display = 'block';
      document.getElementById('mediaTitle').textContent = d.mediaTitle;
    } else {
      mi.style.display = 'none';
    }
    window._emgActive = !!d.emergencyActive;
    const emgBtn = document.getElementById('emgBtn');
    emgBtn.textContent = d.emergencyActive ? '🛑 Acil Durumu Durdur' : '🚨 Acil Durum';
    window._hiitRunning = !!(d.workout && d.workout.running);
    const hiitBtn = document.getElementById('hiitBtn');
    const hiitSt = document.getElementById('hiitStatus');
    if (d.workout && d.workout.running) {
      hiitBtn.textContent = '⏹ HIIT Durdur';
      hiitSt.style.display = 'block';
      hiitSt.textContent = d.workout.phase + ' • Tur ' + d.workout.round + '/' + d.workout.totalRounds + ' (' + d.workout.remainingSeconds + 's)';
    } else {
      hiitBtn.textContent = '⏱ HIIT Başlat';
      hiitSt.style.display = 'none';
    }
  } catch {}
}
async function toggleEmergency(){
  if (window._emgActive) await post('/api/emergency/stop','Acil durum durduruldu');
  else await post('/api/emergency/start','ACİL DURUM ANONSU BAŞLATILDI');
}
async function toggleWorkout(){
  if (window._hiitRunning) await post('/api/workout/stop','HIIT zamanlayıcı durduruldu');
  else await post('/api/workout/start','HIIT zamanlayıcı başlatıldı');
}
async function post(url, msg, payload){
  const opts = {method:'POST'};
  if (payload) {
    opts.headers = {'Content-Type':'application/json'};
    opts.body = JSON.stringify(payload);
  }
  const r = await apiFetch(url, opts);
  if (r.status === 401) { document.getElementById('pinModal').classList.add('show'); return; }
  if (msg) showToast(msg);
  refresh();
}
async function saveAudio(){
  const v = parseInt(document.getElementById('volSlider').value, 10);
  const d = parseInt(document.getElementById('duckSlider').value, 10);
  const e = document.getElementById('effectSelect').value;
  const m = parseInt(document.getElementById('mixSlider').value, 10);
  await apiFetch('/api/audio', {
    method:'POST',
    headers:{'Content-Type':'application/json'},
    body: JSON.stringify({announcementVolume: v, duckLevel: d, effectType: e, effectMix: m})
  });
  showToast('Ses ayarları güncellendi');
}
async function speakTemplate(kind){
  const v = document.getElementById('quickVar').value.trim();
  if (!v) { showToast('Önce plaka veya isim girin'); return; }
  const text = kind === 'plate'
    ? v + ' plakalı aracın sürücüsü resepsiyona beklenmektedir.'
    : 'Sayın ' + v + ', lütfen resepsiyona geliniz.';
  await post('/api/tts', 'Anons kuyruğa eklendi', {text});
  document.getElementById('quickVar').value = '';
}
async function sendTts(){
  const el = document.getElementById('ttsText');
  const t = el.value.trim();
  if (!t) { showToast('Lütfen anons metni girin'); return; }
  await post('/api/tts', 'Canlı anons kuyruğa eklendi', {text:t});
  el.value = '';
}
loadRules();
refresh();
setInterval(refresh, 2500);
</script>
</body>
</html>
""";

    public void Dispose() => Stop();
}
