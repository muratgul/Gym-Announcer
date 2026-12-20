using System.IO;
using System.Net.WebSockets;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Infrastructure.Storage;
using Microsoft.Extensions.Logging;
using WinRtSynth = Windows.Media.SpeechSynthesis.SpeechSynthesizer;

namespace GymAnnouncer.Infrastructure.Audio;

public sealed class TtsService : ITtsService
{
    private const string TrustedClientToken = "6A5AA1D4EAFF4E9FB37E23D68491D6F4";
    private const string EdgeWssBaseUrl =
        "wss://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1?TrustedClientToken=" + TrustedClientToken;

    private readonly ILogger<TtsService> _logger;

    public TtsService(ILogger<TtsService> logger)
    {
        _logger = logger;
    }

    public IReadOnlyList<string> GetInstalledVoices()
    {
        var voices = new List<string> { "tr-TR-EmelNeural (Doğal)", "tr-TR-AhmetNeural (Doğal)" };
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (var v in WinRtSynth.AllVoices)
            {
                if (seenNames.Add(v.DisplayName))
                    voices.Add($"{v.DisplayName} ({v.Language})");
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "WinRT voice enumeration failed.");
        }

        try
        {
            using var sapi = new System.Speech.Synthesis.SpeechSynthesizer();
            foreach (var v in sapi.GetInstalledVoices().Where(v => v.Enabled))
            {
                if (seenNames.Add(v.VoiceInfo.Name))
                    voices.Add($"{v.VoiceInfo.Name} ({v.VoiceInfo.Culture.Name})");
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "SAPI5 voice enumeration failed.");
        }

        return voices;
    }

    public async Task<string> SynthesizeToWavAsync(
        string text,
        string outputPath,
        string? voiceName = null,
        int rate = 0,
        CancellationToken cancellationToken = default)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        bool wantsNeural = string.IsNullOrWhiteSpace(voiceName) ||
                           voiceName.Contains("Neural", StringComparison.OrdinalIgnoreCase);

        // 1. Try Edge Neural Turkish TTS (with offline disk cache) when no specific local Windows voice is selected
        if (wantsNeural)
        {
            var mp3Path = Path.ChangeExtension(outputPath, ".mp3");
            var edgeVoice = string.IsNullOrWhiteSpace(voiceName)
                ? "tr-TR-EmelNeural"
                : voiceName.Split(' ')[0];
            var cacheFile = GetCacheFilePath(text, edgeVoice, rate);

            if (File.Exists(cacheFile) && new FileInfo(cacheFile).Length > 0)
            {
                File.Copy(cacheFile, mp3Path, overwrite: true);
                _logger.LogInformation("TTS served from offline cache: {Voice}", edgeVoice);
                return mp3Path;
            }

            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));

                if (await TrySynthesizeEdgeNeuralAsync(text, mp3Path, edgeVoice, rate, timeoutCts.Token))
                {
                    try { File.Copy(mp3Path, cacheFile, overwrite: true); } catch { /* ignore cache write */ }
                    _logger.LogInformation("TTS synthesized with Edge Neural voice: {Voice}", edgeVoice);
                    return mp3Path;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Edge Neural TTS unavailable; falling back to offline Windows TTS.");
            }
        }

        // 2. Offline Windows WinRT OneCore voice
        try
        {
            var wavPath = Path.ChangeExtension(outputPath, ".wav");
            if (await TrySynthesizeWinRtAsync(text, wavPath, voiceName, rate))
            {
                _logger.LogInformation("TTS synthesized with WinRT voice (requested: {Voice})", voiceName ?? "default");
                return wavPath;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WinRT TTS failed; falling back to SAPI5.");
        }

        // 3. Final fallback to SAPI5
        _logger.LogInformation("TTS synthesizing with SAPI5 fallback (requested: {Voice})", voiceName ?? "default");
        return await Task.Run(() => SynthesizeSapi(text, outputPath, voiceName, rate), cancellationToken);
    }

    private static string GetCacheFilePath(string text, string voice, int rate)
    {
        var key = $"{voice}|{rate}|{text.Trim()}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(AppPaths.TtsCacheDirectory, $"{hash}.mp3");
    }

    private static async Task<bool> TrySynthesizeEdgeNeuralAsync(
        string text,
        string mp3Path,
        string voice,
        int rate,
        CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Pragma", "no-cache");
        ws.Options.SetRequestHeader("Cache-Control", "no-cache");
        ws.Options.SetRequestHeader("Origin", "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold");
        ws.Options.SetRequestHeader("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0");
        ws.Options.SetRequestHeader("Cookie", $"muid={EdgeTtsDrm.GenerateMuid()};");

        var url = $"{EdgeWssBaseUrl}&Sec-MS-GEC={EdgeTtsDrm.GenerateSecMsGecV2()}&Sec-MS-GEC-Version={EdgeTtsDrm.SecMsGecVersion}";
        await ws.ConnectAsync(new Uri(url), ct);

        var timestamp = DateTime.UtcNow.ToString("R");
        var configMsg =
            $"X-Timestamp:{timestamp}\r\n" +
            "Content-Type:application/json; charset=utf-8\r\n" +
            "Path:speech.config\r\n\r\n" +
            "{\"context\":{\"synthesis\":{\"audio\":{\"metadataoptions\":{\"sentenceBoundaryEnabled\":\"false\",\"wordBoundaryEnabled\":\"false\"},\"outputFormat\":\"audio-24khz-48kbitrate-mono-mp3\"}}}}";

        await ws.SendAsync(Encoding.UTF8.GetBytes(configMsg), WebSocketMessageType.Text, true, ct);

        var reqId = Guid.NewGuid().ToString("N");
        var ratePercent = Math.Clamp(rate * 10, -50, 50);
        var rateStr = ratePercent >= 0 ? $"+{ratePercent}%" : $"{ratePercent}%";
        var escapedText = SecurityElement.Escape(text) ?? text;

        var ssml =
            $"<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='tr-TR'>" +
            $"<voice name='{voice}'><prosody rate='{rateStr}'>{escapedText}</prosody></voice></speak>";

        var ssmlMsg =
            $"X-RequestId:{reqId}\r\n" +
            "Content-Type:application/ssml+xml\r\n" +
            $"X-Timestamp:{timestamp}Z\r\n" +
            "Path:ssml\r\n\r\n" +
            ssml;

        await ws.SendAsync(Encoding.UTF8.GetBytes(ssmlMsg), WebSocketMessageType.Text, true, ct);

        await using var audioMs = new MemoryStream();
        var buffer = new byte[16384];

        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            using var msgStream = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close)
                    break;
                msgStream.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);

            if (result.MessageType == WebSocketMessageType.Close)
                break;

            var payload = msgStream.ToArray();
            if (result.MessageType == WebSocketMessageType.Text)
            {
                var txt = Encoding.UTF8.GetString(payload);
                if (txt.Contains("Path:turn.end", StringComparison.Ordinal))
                    break;
            }
            else if (result.MessageType == WebSocketMessageType.Binary && payload.Length > 2)
            {
                int headerLen = (payload[0] << 8) | payload[1];
                int dataStart = 2 + headerLen;
                if (dataStart < payload.Length)
                {
                    var header = Encoding.ASCII.GetString(payload, 2, headerLen);
                    if (header.Contains("Path:audio", StringComparison.Ordinal))
                    {
                        audioMs.Write(payload, dataStart, payload.Length - dataStart);
                    }
                }
            }
        }

        if (audioMs.Length < 128)
            return false;

        await File.WriteAllBytesAsync(mp3Path, audioMs.ToArray(), ct);
        return true;
    }

    private static async Task<bool> TrySynthesizeWinRtAsync(string text, string wavPath, string? voiceName, int rate)
    {
        using var synth = new WinRtSynth();

        Windows.Media.SpeechSynthesis.VoiceInformation? matched = null;
        if (!string.IsNullOrWhiteSpace(voiceName) && !voiceName.Contains("Neural", StringComparison.OrdinalIgnoreCase))
        {
            matched = WinRtSynth.AllVoices.FirstOrDefault(v =>
                voiceName.StartsWith(v.DisplayName, StringComparison.OrdinalIgnoreCase));
            if (matched == null)
                return false; // Selected voice is likely SAPI5-only; let SAPI5 handle it
        }

        matched ??= WinRtSynth.AllVoices
            .FirstOrDefault(v => v.Language.StartsWith("tr", StringComparison.OrdinalIgnoreCase));
        if (matched != null)
            synth.Voice = matched;

        synth.Options.SpeakingRate = Math.Clamp(1.0 + rate * 0.1, 0.5, 2.0);
        using var stream = await synth.SynthesizeTextToStreamAsync(text);
        using var input = stream.AsStreamForRead();
        await using var file = new FileStream(wavPath, FileMode.Create, FileAccess.Write);
        await input.CopyToAsync(file);
        return true;
    }

    private static string SynthesizeSapi(string text, string outputPath, string? voiceName, int rate)
    {
        var wavPath = Path.ChangeExtension(outputPath, ".wav");
        using var synth = new System.Speech.Synthesis.SpeechSynthesizer();
        var installed = synth.GetInstalledVoices().Where(v => v.Enabled).ToList();

        System.Speech.Synthesis.InstalledVoice? matched = null;
        if (!string.IsNullOrWhiteSpace(voiceName) && !voiceName.Contains("Neural", StringComparison.OrdinalIgnoreCase))
        {
            matched = installed.FirstOrDefault(v =>
                voiceName.StartsWith(v.VoiceInfo.Name, StringComparison.OrdinalIgnoreCase));
        }

        matched ??= installed.FirstOrDefault(v =>
            v.VoiceInfo.Culture.TwoLetterISOLanguageName.Equals("tr", StringComparison.OrdinalIgnoreCase));

        if (matched != null)
            synth.SelectVoice(matched.VoiceInfo.Name);

        synth.Rate = Math.Clamp(rate, -5, 5);
        synth.SetOutputToWaveFile(wavPath);
        synth.Speak(text);
        return wavPath;
    }
}
