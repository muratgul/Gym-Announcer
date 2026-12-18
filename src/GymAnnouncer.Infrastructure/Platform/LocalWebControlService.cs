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

    private HttpListener? _listener;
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
            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://+:{port}/");
            _listener.Start();
            ActiveUrl = $"http://{localIp}:{port}/";
        }
        catch
        {
            try
            {
                _listener?.Close();
                _listener = new HttpListener();
                _listener.Prefixes.Add($"http://localhost:{port}/");
                _listener.Start();
                ActiveUrl = $"http://localhost:{port}/";
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not start local web control server on port {Port}.", port);
                IsListening = false;
                ActiveUrl = string.Empty;
                return;
            }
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
        try { _listener?.Stop(); _listener?.Close(); } catch { /* ignore */ }
        _listener = null;
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener != null && _listener.IsListening)
        {
            try
            {
                var ctx = await _listener.GetContextAsync();
                _ = Task.Run(() => HandleRequestAsync(ctx), ct);
            }
            catch (HttpListenerException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex) { _logger.LogDebug(ex, "Web listener error."); }
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx)
    {
        try
        {
            var path = ctx.Request.Url?.AbsolutePath ?? "/";
            var method = ctx.Request.HttpMethod;

            if (method == "GET" && path == "/")
            {
                await WriteResponseAsync(ctx, 200, "text/html; charset=utf-8", BuildMobileHtml());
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
                await WriteResponseAsync(ctx, 200, "application/json", json);
                return;
            }

            if (method == "POST" && path == "/api/pause")
            {
                _scheduler.PauseFor(TimeSpan.FromMinutes(15));
                await WriteResponseAsync(ctx, 200, "application/json", "{\"ok\":true}");
                return;
            }

            if (method == "POST" && path == "/api/resume")
            {
                _scheduler.Resume();
                await WriteResponseAsync(ctx, 200, "application/json", "{\"ok\":true}");
                return;
            }

            if (method == "POST" && path == "/api/play-next")
            {
                var (nextRule, _) = _scheduler.GetNextScheduled();
                var rule = nextRule ?? _settings.GetActiveProfile().Rules.FirstOrDefault(r => r.IsEnabled);
                if (rule != null) _ = _scheduler.PlayRuleNowAsync(rule);
                await WriteResponseAsync(ctx, 200, "application/json", "{\"ok\":true}");
                return;
            }

            if (method == "POST" && path == "/api/tts")
            {
                using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                var body = await reader.ReadToEndAsync();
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
                await WriteResponseAsync(ctx, 200, "application/json", "{\"ok\":true}");
                return;
            }

            await WriteResponseAsync(ctx, 404, "text/plain", "Not Found");
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error handling web request.");
        }
    }

    private static async Task WriteResponseAsync(HttpListenerContext ctx, int status, string contentType, string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = contentType;
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes);
        ctx.Response.Close();
    }

    private static string GetLocalIpAddress()
    {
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
