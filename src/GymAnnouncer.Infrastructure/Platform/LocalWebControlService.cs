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

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private AppSettings _settings = new();

    public bool IsListening { get; private set; }
    public string ActiveUrl { get; private set; } = string.Empty;

    public LocalWebControlService(
        AnnouncementSchedulerService scheduler,
        DuckingEngine duckingEngine,
        ITtsService ttsService,
        ILogger<LocalWebControlService> logger)
    {
        _scheduler = scheduler;
        _duckingEngine = duckingEngine;
        _ttsService = ttsService;
        _logger = logger;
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

            var (method, path, body) = await ReadHttpRequestAsync(stream, ct);
            if (string.IsNullOrEmpty(method))
                return;

            if (method == "GET" && path == "/")
            {
                await WriteResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", BuildMobileHtml(), ct);
                return;
            }

            if (method == "GET" && path == "/api/status")
            {
                var (nextRule, nextTime) = _scheduler.GetNextScheduled();
                var json = JsonSerializer.Serialize(new
                {
                    running = _scheduler.IsRunning,
                    paused = _scheduler.IsPaused,
                    nextRule = nextRule?.Name ?? "-",
                    nextTime = nextTime?.ToString("HH:mm") ?? "--:--"
                });
                await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", json, ct);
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

            if (method == "POST" && path == "/api/tts")
            {
                if (!string.IsNullOrWhiteSpace(body))
                {
                    var doc = JsonDocument.Parse(body);
                    var text = doc.RootElement.GetProperty("text").GetString() ?? "";
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        var wav = Path.Combine(AppPaths.AudioLibraryDirectory, $"remote_tts_{DateTime.Now:yyyyMMdd_HHmmss}.wav");
                        var actualPath = await _ttsService.SynthesizeToWavAsync(text, wav);
                        await _duckingEngine.EnqueueAsync(new AnnouncementRequest
                        {
                            RuleName = "Mobil TTS Anons",
                            FilePath = actualPath,
                            IsManual = true
                        }, _settings.GetActiveProfile().AudioSettings);
                    }
                }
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

    private static async Task<(string Method, string Path, string Body)> ReadHttpRequestAsync(NetworkStream stream, CancellationToken ct)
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
            return (string.Empty, string.Empty, string.Empty);

        var raw = ms.GetBuffer();
        var totalLen = (int)ms.Length;
        var headerText = Encoding.ASCII.GetString(raw, 0, headerEnd);
        var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
            return (string.Empty, string.Empty, string.Empty);

        var requestParts = lines[0].Split(' ');
        if (requestParts.Length < 2)
            return (string.Empty, string.Empty, string.Empty);

        var method = requestParts[0].ToUpperInvariant();
        var rawTarget = requestParts[1];
        var queryIdx = rawTarget.IndexOf('?');
        var path = queryIdx >= 0 ? rawTarget[..queryIdx] : rawTarget;

        int contentLength = 0;
        for (int i = 1; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(lines[i]["Content-Length:".Length..].Trim(), out var len) && len > 0)
            {
                contentLength = Math.Min(len, 1024 * 1024);
                break;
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

        return (method, path, body);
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
<meta name="viewport" content="width=device-width,initial-scale=1" />
<title>GymAnnouncer Uzaktan Kontrol</title>
<style>
  body { font-family: -apple-system, Segoe UI, sans-serif; background:#F2F2F7; margin:0; padding:20px; color:#1C1C1E; }
  .card { background:#fff; border-radius:16px; padding:18px; margin-bottom:14px; box-shadow:0 2px 8px rgba(0,0,0,.05); }
  h1 { font-size:24px; margin:0 0 14px; }
  button { width:100%; padding:14px; border:0; border-radius:12px; font-size:16px; font-weight:600; cursor:pointer; margin-top:8px; }
  .blue { background:#007AFF; color:#fff; }
  .tint { background:#E5F1FF; color:#007AFF; }
  .green { background:#34C759; color:#fff; }
  textarea { width:100%; box-sizing:border-box; border:1px solid #D1D1D6; border-radius:10px; padding:10px; font-size:15px; min-height:70px; }
</style>
</head>
<body>
  <h1>🔊 GymAnnouncer</h1>
  <div class="card">
    <div id="status">Durum yükleniyor...</div>
    <button class="blue" onclick="post('/api/play-next')">▶ Sonraki Anonsu Şimdi Çal</button>
    <button class="tint" onclick="post('/api/pause')">⏸ 15 dk Duraklat</button>
    <button class="green" onclick="post('/api/resume')">▶ Devam Et</button>
  </div>
  <div class="card">
    <strong>Canlı Metin Anonsu (TTS)</strong>
    <textarea id="ttsText" placeholder="Örn: 34 ABC 123 plakalı aracın sürücüsü resepsiyona bekleniyor..."></textarea>
    <button class="blue" onclick="sendTts()">📢 Anonsu Oku</button>
  </div>
<script>
async function refresh(){
  const r = await fetch('/api/status'); const d = await r.json();
  document.getElementById('status').innerHTML =
    '<b>Durum:</b> ' + (d.paused ? 'Duraklatıldı' : (d.running ? 'Çalışıyor' : 'Durduruldu')) +
    '<br><b>Sonraki:</b> ' + d.nextRule + ' (' + d.nextTime + ')';
}
async function post(url){ await fetch(url,{method:'POST'}); refresh(); }
async function sendTts(){
  const t = document.getElementById('ttsText').value.trim();
  if(!t) return;
  await fetch('/api/tts',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({text:t})});
  document.getElementById('ttsText').value='';
}
refresh(); setInterval(refresh, 3000);
</script>
</body>
</html>
""";

    public void Dispose() => Stop();
}
