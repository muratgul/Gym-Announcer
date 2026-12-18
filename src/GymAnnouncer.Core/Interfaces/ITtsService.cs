namespace GymAnnouncer.Core.Interfaces;

public interface ITtsService
{
    IReadOnlyList<string> GetInstalledVoices();
    Task<string> SynthesizeToWavAsync(string text, string outputPath, string? voiceName = null, int rate = 0, CancellationToken cancellationToken = default);
}
