using System.IO;
using System.Net.WebSockets;
using System.Security;
using System.Text;
using GymAnnouncer.Core.Interfaces;
using Microsoft.Extensions.Logging;
using WinRtSynth = Windows.Media.SpeechSynthesis.SpeechSynthesizer;

namespace GymAnnouncer.Infrastructure.Audio;

public sealed class TtsService : ITtsService
{
    private const string EdgeWssUrl =
        "wss://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1?TrustedClientToken=6A5AA1D4EAFF4E9FB37E23D68491D6F4";

    private readonly ILogger<TtsService> _logger;

    public TtsService(ILogger<TtsService> logger)
    {
        _logger = logger;
    }

    public IReadOnlyList<string> GetInstalledVoices()
    {
        var voices = new List<string> { "tr-TR-EmelNeural (Doğal)", "tr-TR-AhmetNeural (Doğal)" };
        try
        {
            foreach (var v in WinRtSynth.AllVoices)
                voices.Add($"{v.DisplayName} ({v.Language})");
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "WinRT voice enumeration failed.");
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

        // 1. Try Edge Neural Turkish TTS (natural studio quality) when online
        try
        {
            var mp3Path = Path.ChangeExtension(outputPath, ".mp3");
            var edgeVoice = string.IsNullOrWhiteSpace(voiceName) || !voiceName.Contains("Neural", StringComparison.OrdinalIgnoreCase)
                ? "tr-TR-EmelNeural"
                : voiceName.Split(' ')[0];

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));

            if (await TrySynthesizeEdgeNeuralAsync(text, mp3Path, edgeVoice, rate, timeoutCts.Token))
                return mp3Path;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Edge Neural TTS unavailable; falling back to offline Windows Turkish TTS.");
        }

        // 2. Fallback to offline Windows WinRT OneCore Turkish voice (e.g., Microsoft Tolga)
        try
        {
            var wavPath = Path.ChangeExtension(outputPath, ".wav");
            if (await TrySynthesizeWinRtAsync(text, wavPath, rate))
                return wavPath;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "WinRT TTS failed; falling back to SAPI5.");
        }

        // 3. Final fallback to SAPI5
        return await Task.Run(() => SynthesizeSapi(text, outputPath, rate), cancellationToken);
    }

    private static async Task<bool> TrySynthesizeEdgeNeuralAsync(
        string text,
        string mp3Path,
        string voice,
        int rate,
        CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold");
        ws.Options.SetRequestHeader("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");

        await ws.ConnectAsync(new Uri(EdgeWssUrl), ct);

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

    private static async Task<bool> TrySynthesizeWinRtAsync(string text, string wavPath, int rate)
    {
        using var synth = new WinRtSynth();
        var trVoice = WinRtSynth.AllVoices
            .FirstOrDefault(v => v.Language.StartsWith("tr", StringComparison.OrdinalIgnoreCase));
        if (trVoice != null)
            synth.Voice = trVoice;

        synth.Options.SpeakingRate = Math.Clamp(1.0 + rate * 0.1, 0.5, 2.0);
        using var stream = await synth.SynthesizeTextToStreamAsync(text);
        using var input = stream.AsStreamForRead();
        await using var file = new FileStream(wavPath, FileMode.Create, FileAccess.Write);
        await input.CopyToAsync(file);
        return true;
    }

    private static string SynthesizeSapi(string text, string outputPath, int rate)
    {
        var wavPath = Path.ChangeExtension(outputPath, ".wav");
        using var synth = new System.Speech.Synthesis.SpeechSynthesizer();
        var trVoice = synth.GetInstalledVoices()
            .FirstOrDefault(v => v.Enabled && v.VoiceInfo.Culture.TwoLetterISOLanguageName.Equals("tr", StringComparison.OrdinalIgnoreCase));
        if (trVoice != null)
            synth.SelectVoice(trVoice.VoiceInfo.Name);

        synth.Rate = Math.Clamp(rate, -5, 5);
        synth.SetOutputToWaveFile(wavPath);
        synth.Speak(text);
        return wavPath;
    }
}
