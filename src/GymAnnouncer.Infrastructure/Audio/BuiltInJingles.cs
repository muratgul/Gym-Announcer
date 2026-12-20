using System.IO;
using GymAnnouncer.Infrastructure.Storage;

namespace GymAnnouncer.Infrastructure.Audio;

public sealed record BuiltInJinglePreset(string Id, string DisplayName, string FileName);

/// <summary>
/// Generates and caches clean, royalty-free built-in chime/gong WAV jingles on demand.
/// </summary>
public static class BuiltInJingles
{
    public static IReadOnlyList<BuiltInJinglePreset> Presets { get; } =
    [
        new("airport_chime", "🔔 Havalimanı / AVM Chime", "jingle_airport_chime.wav"),
        new("gym_gong", "🎵 Spor Salonu Gong", "jingle_gym_gong.wav"),
        new("soft_ping", "✨ Yumuşak Bildirim", "jingle_soft_ping.wav"),
        new("alert_beep", "⚡ Dikkat Çift Bip", "jingle_alert_beep.wav")
    ];

    public static string EnsureJingleFile(string presetId)
    {
        var preset = Presets.FirstOrDefault(p => p.Id == presetId) ?? Presets[0];
        var dir = Path.Combine(AppPaths.AudioLibraryDirectory, "BuiltInJingles");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, preset.FileName);
        if (File.Exists(path))
            return path;

        switch (preset.Id)
        {
            case "airport_chime":
                WriteToneSequence(path, [(659.25, 0.0, 0.45, 0.40), (523.25, 0.32, 0.75, 0.38)], 1.25);
                break;
            case "gym_gong":
                WriteToneSequence(path, [(523.25, 0.0, 0.55, 0.35), (659.25, 0.22, 0.60, 0.35), (783.99, 0.44, 0.90, 0.38)], 1.45);
                break;
            case "soft_ping":
                WriteToneSequence(path, [(880.0, 0.0, 0.65, 0.35)], 0.75);
                break;
            case "alert_beep":
                WriteToneSequence(path, [(783.99, 0.0, 0.16, 0.38), (783.99, 0.22, 0.22, 0.40)], 0.55);
                break;
        }

        return path;
    }

    private static void WriteToneSequence(
        string path,
        (double Freq, double StartSec, double DecaySec, double Amp)[] notes,
        double totalSeconds)
    {
        const int sampleRate = 44100;
        int totalSamples = (int)(sampleRate * totalSeconds);

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var bw = new BinaryWriter(fs);

        bw.Write("RIFF"u8.ToArray());
        bw.Write(36 + totalSamples * 2);
        bw.Write("WAVE"u8.ToArray());
        bw.Write("fmt "u8.ToArray());
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)1);
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8.ToArray());
        bw.Write(totalSamples * 2);

        for (int i = 0; i < totalSamples; i++)
        {
            double t = (double)i / sampleRate;
            double sum = 0.0;
            foreach (var (freq, startSec, decaySec, amp) in notes)
            {
                if (t < startSec) continue;
                double dt = t - startSec;
                double attack = Math.Min(1.0, dt / 0.012);
                double env = attack * Math.Exp(-dt * (3.8 / Math.Max(0.1, decaySec)));
                // Fundamental + gentle 2nd harmonic for bell warmth
                double wave = Math.Sin(2.0 * Math.PI * freq * dt) * 0.85
                            + Math.Sin(2.0 * Math.PI * (freq * 2.0) * dt) * 0.15;
                sum += wave * env * amp;
            }

            short pcm = (short)(Math.Clamp(sum, -0.95, 0.95) * short.MaxValue);
            bw.Write(pcm);
        }
    }
}
