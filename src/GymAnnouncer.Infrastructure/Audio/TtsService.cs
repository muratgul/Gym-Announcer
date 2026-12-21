using System.IO;
using System.Net.WebSockets;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Infrastructure.Storage;
using Microsoft.Extensions.Logging;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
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
            var wavOutPath = Path.ChangeExtension(outputPath, ".wav");
            var mp3TempPath = Path.ChangeExtension(outputPath, ".raw.mp3");
            var edgeVoice = string.IsNullOrWhiteSpace(voiceName)
                ? "tr-TR-EmelNeural"
                : voiceName.Split(' ')[0];
            var cacheFile = GetCacheFilePath(text, edgeVoice, rate);

            if (File.Exists(cacheFile) && new FileInfo(cacheFile).Length > 0)
            {
                File.Copy(cacheFile, wavOutPath, overwrite: true);
                _logger.LogInformation("TTS served from offline cache: {Voice}", edgeVoice);
                return wavOutPath;
            }

            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));

                if (await TrySynthesizeEdgeNeuralAsync(text, mp3TempPath, edgeVoice, rate, timeoutCts.Token))
                {
                    var finalized = FinalizeTtsAudioToWav(mp3TempPath, wavOutPath);
                    if (!string.Equals(finalized, mp3TempPath, StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(mp3TempPath); } catch { /* ignore */ }
                    }
                    try { File.Copy(finalized, cacheFile, overwrite: true); } catch { /* ignore cache write */ }
                    _logger.LogInformation("TTS synthesized with Edge Neural voice: {Voice}", edgeVoice);
                    return finalized;
                }
            }
            catch (Exception ex)
            {
                try { File.Delete(mp3TempPath); } catch { /* ignore */ }
                _logger.LogWarning(ex, "Edge Neural TTS unavailable; falling back to offline Windows TTS.");
            }
        }

        // 2. Offline Windows WinRT OneCore voice
        try
        {
            var rawWavPath = Path.ChangeExtension(outputPath, ".raw.wav");
            var wavPath = Path.ChangeExtension(outputPath, ".wav");
            if (await TrySynthesizeWinRtAsync(text, rawWavPath, voiceName, rate))
            {
                var finalized = FinalizeTtsAudioToWav(rawWavPath, wavPath);
                if (!string.Equals(finalized, rawWavPath, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(rawWavPath); } catch { /* ignore */ }
                }
                _logger.LogInformation("TTS synthesized with WinRT voice (requested: {Voice})", voiceName ?? "default");
                return finalized;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WinRT TTS failed; falling back to SAPI5.");
        }

        // 3. Final fallback to SAPI5
        _logger.LogInformation("TTS synthesizing with SAPI5 fallback (requested: {Voice})", voiceName ?? "default");
        return await Task.Run(() =>
        {
            var rawSapiPath = Path.ChangeExtension(outputPath, ".raw.wav");
            var wavPath = Path.ChangeExtension(outputPath, ".wav");
            var actual = SynthesizeSapi(text, rawSapiPath, voiceName, rate);
            var finalized = FinalizeTtsAudioToWav(actual, wavPath);
            if (!string.Equals(finalized, actual, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(actual); } catch { /* ignore */ }
            }
            return finalized;
        }, cancellationToken);
    }

    private static string GetCacheFilePath(string text, string voice, int rate)
    {
        var key = $"v3|{voice}|{rate}|{text.Trim()}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(AppPaths.TtsCacheDirectory, $"{hash}.wav");
    }

    /// <summary>
    /// Converts raw TTS output (24kHz mono MP3 or WinRT/SAPI5 WAV) into a clean 48kHz stereo 16-bit PCM WAV
    /// with resampler tail flush, 220ms leading silence, micro click-guard ramps, and 250ms trailing silence
    /// so playback never clips initial consonants or feeds truncated/corrupted frames into audio effects.
    /// </summary>
    private string FinalizeTtsAudioToWav(string sourcePath, string targetWavPath)
    {
        const int targetRate = 48000;
        const int targetChannels = 2;

        try
        {
            WaveStream? waveStream = null;
            ISampleProvider sampleProvider;
            if (string.Equals(Path.GetExtension(sourcePath), ".mp3", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var mfr = new MediaFoundationReader(sourcePath);
                    waveStream = mfr;
                    sampleProvider = mfr.ToSampleProvider();
                }
                catch
                {
                    var afr = new AudioFileReader(sourcePath);
                    waveStream = afr;
                    sampleProvider = afr;
                }
            }
            else
            {
                var afr = new AudioFileReader(sourcePath);
                waveStream = afr;
                sampleProvider = afr;
            }

            using (waveStream)
            {
                // Pad 50ms of zeros BEFORE WdlResamplingSampleProvider so the sinc filter flushes 100% of final speech frames
                sampleProvider = new ResamplerFlushPadSampleProvider(sampleProvider, TimeSpan.FromMilliseconds(50));

                if (sampleProvider.WaveFormat.SampleRate != targetRate)
                    sampleProvider = new WdlResamplingSampleProvider(sampleProvider, targetRate);

                if (sampleProvider.WaveFormat.Channels == 1)
                    sampleProvider = new MonoToStereoSampleProvider(sampleProvider);
                else if (sampleProvider.WaveFormat.Channels > 2)
                    sampleProvider = new StereoToMonoSampleProvider(sampleProvider);

                var samples = new List<float>(targetRate * targetChannels * 4);
                var buf = new float[targetRate * targetChannels];
                int read;
                while ((read = sampleProvider.Read(buf, 0, buf.Length)) > 0)
                {
                    for (int i = 0; i < read; i++)
                        samples.Add(buf[i]);
                }

                if (samples.Count == 0)
                    return sourcePath;

                // Ultra-short 2.5ms DC click-guard ramp ONLY if first frame starts non-zero, preserving 100% of initial consonants
                if (Math.Abs(samples[0]) > 0.0005f || (samples.Count > 1 && Math.Abs(samples[1]) > 0.0005f))
                {
                    int fadeInFrames = Math.Min(samples.Count / targetChannels, (int)(targetRate * 0.0025));
                    for (int f = 0; f < fadeInFrames; f++)
                    {
                        float g = (float)f / fadeInFrames;
                        for (int c = 0; c < targetChannels; c++)
                            samples[f * targetChannels + c] *= g;
                    }
                }

                // Gentle 10ms fade-out on the flushed tail end to guarantee zero DC offset into trailing silence
                int totalFrames = samples.Count / targetChannels;
                int fadeOutFrames = Math.Min(totalFrames, (int)(targetRate * 0.010));
                int fadeOutStartFrame = totalFrames - fadeOutFrames;
                for (int f = 0; f < fadeOutFrames; f++)
                {
                    float g = 1f - (float)f / fadeOutFrames;
                    int baseIdx = (fadeOutStartFrame + f) * targetChannels;
                    for (int c = 0; c < targetChannels; c++)
                        samples[baseIdx + c] *= g;
                }

                int leadSilenceSamples = (int)(targetRate * 0.220) * targetChannels;
                int trailSilenceSamples = (int)(targetRate * 0.250) * targetChannels;

                var outFormat = new WaveFormat(targetRate, 16, targetChannels);
                using var writer = new WaveFileWriter(targetWavPath, outFormat);

                var silenceBuf = new float[Math.Max(leadSilenceSamples, trailSilenceSamples)];
                writer.WriteSamples(silenceBuf, 0, leadSilenceSamples);

                var arr = samples.ToArray();
                for (int i = 0; i < arr.Length; i++)
                {
                    if (float.IsNaN(arr[i]) || float.IsInfinity(arr[i]))
                        arr[i] = 0f;
                    else
                        arr[i] = Math.Clamp(arr[i], -0.97f, 0.97f);
                }
                writer.WriteSamples(arr, 0, arr.Length);
                writer.WriteSamples(silenceBuf, 0, trailSilenceSamples);
            }

            return targetWavPath;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "TTS WAV finalization failed; using raw synthesized file.");
            return sourcePath;
        }
    }

    private sealed class ResamplerFlushPadSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private int _padSamplesRemaining;
        private bool _sourceEnded;

        public WaveFormat WaveFormat => _source.WaveFormat;

        public ResamplerFlushPadSampleProvider(ISampleProvider source, TimeSpan padDuration)
        {
            _source = source;
            int frames = Math.Max(0, (int)(source.WaveFormat.SampleRate * padDuration.TotalSeconds));
            _padSamplesRemaining = frames * Math.Max(1, source.WaveFormat.Channels);
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int read = 0;
            if (!_sourceEnded)
            {
                read = _source.Read(buffer, offset, count);
                if (read == 0)
                    _sourceEnded = true;
            }

            if (_sourceEnded && _padSamplesRemaining > 0 && read < count)
            {
                int pad = Math.Min(count - read, _padSamplesRemaining);
                for (int i = 0; i < pad; i++)
                    buffer[offset + read + i] = 0f;
                _padSamplesRemaining -= pad;
                read += pad;
            }

            return read;
        }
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
