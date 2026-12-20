using System.IO;

namespace GymAnnouncer.Infrastructure.Storage;

public static class AppPaths
{
    public static string BaseDirectory
    {
        get
        {
            var customDir = Environment.GetEnvironmentVariable("GYMANNOUNCER_DATA_DIR");
            var dir = !string.IsNullOrWhiteSpace(customDir)
                ? customDir
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GymAnnouncer");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsFile => Path.Combine(BaseDirectory, "settings.json");
    public static string RecoveryFile => Path.Combine(BaseDirectory, "ducking-recovery.json");
    public static string HistoryFile => Path.Combine(BaseDirectory, "history.json");

    public static string LogsDirectory
    {
        get
        {
            var dir = Path.Combine(BaseDirectory, "logs");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string AudioLibraryDirectory
    {
        get
        {
            var dir = Path.Combine(BaseDirectory, "library");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string TtsCacheDirectory
    {
        get
        {
            var dir = Path.Combine(BaseDirectory, "tts-cache");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string RecordingsDirectory
    {
        get
        {
            var dir = Path.Combine(BaseDirectory, "recordings");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
