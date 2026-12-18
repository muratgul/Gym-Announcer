using System.ComponentModel;
using System.Globalization;
using System.Resources;

namespace GymAnnouncer.App.Services;

public sealed class LocalizationService : INotifyPropertyChanged
{
    public static LocalizationService Instance { get; } = new();

    private readonly ResourceManager _resourceManager =
        new("GymAnnouncer.App.Resources.Strings", typeof(LocalizationService).Assembly);

    private CultureInfo _currentCulture = new("tr");

    public event PropertyChangedEventHandler? PropertyChanged;

    public string CurrentLanguage => _currentCulture.TwoLetterISOLanguageName;

    public string this[string key]
        => _resourceManager.GetString(key, _currentCulture) ?? key;

    public void SetLanguage(string languageCode)
    {
        var code = string.Equals(languageCode, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "tr";
        _currentCulture = new CultureInfo(code);
        CultureInfo.CurrentUICulture = _currentCulture;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
    }
}
