using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using Microsoft.Extensions.Logging;

namespace GymAnnouncer.Infrastructure.Storage;

public sealed class JsonSettingsStore : ISettingsStore
{
    private readonly ILogger<JsonSettingsStore> _logger;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public JsonSettingsStore(ILogger<JsonSettingsStore> logger)
    {
        _logger = logger;
    }

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _ioLock.WaitAsync(cancellationToken);
        try
        {
            var path = AppPaths.SettingsFile;
            if (!File.Exists(path))
            {
                var fresh = CreateDefaultSettings();
                await SaveInternalAsync(fresh, cancellationToken);
                return fresh;
            }

            var json = await File.ReadAllTextAsync(path, cancellationToken);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (settings == null)
            {
                settings = CreateDefaultSettings();
            }
            settings.GetActiveProfile();
            return settings;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load settings.json; using defaults.");
            return CreateDefaultSettings();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        await _ioLock.WaitAsync(cancellationToken);
        try
        {
            await SaveInternalAsync(settings, cancellationToken);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private static async Task SaveInternalAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        var path = AppPaths.SettingsFile;
        var tmp = path + ".tmp";
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        await File.WriteAllTextAsync(tmp, json, cancellationToken);
        File.Move(tmp, path, overwrite: true);
    }

    public async Task ExportBackupAsync(string destinationZipPath, AppSettings settings, bool includeAudioFiles, CancellationToken cancellationToken = default)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "GymAnnouncerExport_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var clonedJson = JsonSerializer.Serialize(settings, JsonOptions);
            var exportSettings = JsonSerializer.Deserialize<AppSettings>(clonedJson, JsonOptions)!;

            if (includeAudioFiles)
            {
                var audioDir = Path.Combine(tempDir, "audio");
                Directory.CreateDirectory(audioDir);

                void CopyAndRemap(List<string> paths)
                {
                    for (int i = 0; i < paths.Count; i++)
                    {
                        var src = paths[i];
                        if (File.Exists(src))
                        {
                            var fileName = Path.GetFileName(src);
                            var dest = Path.Combine(audioDir, fileName);
                            if (!File.Exists(dest))
                                File.Copy(src, dest, true);
                            paths[i] = Path.Combine("audio", fileName);
                        }
                    }
                }

                foreach (var profile in exportSettings.Profiles)
                {
                    foreach (var rule in profile.Rules)
                    {
                        if (rule.SourceType != AudioSourceType.Folder)
                            CopyAndRemap(rule.AudioPaths);
                    }
                }
            }

            await File.WriteAllTextAsync(Path.Combine(tempDir, "settings.json"),
                JsonSerializer.Serialize(exportSettings, JsonOptions), cancellationToken);

            if (File.Exists(destinationZipPath))
                File.Delete(destinationZipPath);

            ZipFile.CreateFromDirectory(tempDir, destinationZipPath);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    public async Task<AppSettings> ImportBackupAsync(string sourceZipPath, string audioDestinationFolder, CancellationToken cancellationToken = default)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "GymAnnouncerImport_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            ZipFile.ExtractToDirectory(sourceZipPath, tempDir, overwriteFiles: true);
            var settingsPath = Path.Combine(tempDir, "settings.json");
            if (!File.Exists(settingsPath))
                throw new InvalidDataException("Backup archive does not contain settings.json");

            var json = await File.ReadAllTextAsync(settingsPath, cancellationToken);
            var imported = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions)
                ?? throw new InvalidDataException("Invalid settings.json in backup");

            var extractedAudioDir = Path.Combine(tempDir, "audio");
            if (Directory.Exists(extractedAudioDir))
            {
                Directory.CreateDirectory(audioDestinationFolder);
                foreach (var file in Directory.EnumerateFiles(extractedAudioDir))
                {
                    var dest = Path.Combine(audioDestinationFolder, Path.GetFileName(file));
                    File.Copy(file, dest, overwrite: true);
                }

                foreach (var profile in imported.Profiles)
                {
                    foreach (var rule in profile.Rules)
                    {
                        for (int i = 0; i < rule.AudioPaths.Count; i++)
                        {
                            var p = rule.AudioPaths[i];
                            if (p.StartsWith("audio" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                                p.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
                            {
                                rule.AudioPaths[i] = Path.Combine(audioDestinationFolder, Path.GetFileName(p));
                            }
                        }
                    }
                }
            }

            imported.GetActiveProfile();
            await SaveAsync(imported, cancellationToken);
            return imported;
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    private static AppSettings CreateDefaultSettings()
    {
        var defaultProfile = new ProfileConfig
        {
            Name = "Varsayılan"
        };
        return new AppSettings
        {
            SchemaVersion = 1,
            ActiveProfileId = defaultProfile.Id,
            Profiles = new List<ProfileConfig> { defaultProfile },
            TtsTemplates = new List<TtsTemplateItem>
            {
                new() { Title = "Havlu Kullanımı", Text = "Sayın üyelerimiz, hijyen kuralları gereği ekipmanları kullanırken lütfen havlu seriniz." },
                new() { Title = "Ağırlıkları Yerine Koy", Text = "Sayın üyelerimiz, kullandığınız ağırlık ve dambılları işiniz bittikten sonra lütfen yerine bırakınız." },
                new() { Title = "Kapanış Hatırlatma", Text = "Sayın üyelerimiz, salonumuz kısa süre içinde kapanacaktır. Lütfen eşyalarınızı toparlayınız." }
            }
        };
    }
}
