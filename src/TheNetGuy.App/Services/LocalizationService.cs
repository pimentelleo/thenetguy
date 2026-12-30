using System.ComponentModel;
using TheNetGuy.Core.Services;

namespace TheNetGuy.App.Services;

public sealed class LocalizationService : INotifyPropertyChanged
{
    public static LocalizationService Instance { get; } = new();

    private string _language = LocalizationCatalog.DetectSystemLanguage();

    public IReadOnlyList<LanguageOption> SupportedLanguages => LocalizationCatalog.SupportedLanguages;

    public string Language
    {
        get => _language;
        set
        {
            var norm = LocalizationCatalog.NormalizeLanguage(value);
            if (string.Equals(_language, norm, StringComparison.Ordinal)) return;
            _language = norm;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedLanguageOption)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LanguageToggleLabel)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        }
    }

    public LanguageOption SelectedLanguageOption
    {
        get => LocalizationCatalog.GetOption(_language);
        set
        {
            if (value is not null)
                Language = value.Code;
        }
    }

    public string LanguageToggleLabel => SelectedLanguageOption.ShortCode;

    public string this[string key] => Get(key);

    public string Get(string key) => LocalizationCatalog.GetString(_language, key);

    public string Format(string key, params object[] args) => LocalizationCatalog.Format(_language, key, args);

    public void ToggleLanguage()
    {
        var list = SupportedLanguages;
        int idx = 0;
        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Code, _language, StringComparison.OrdinalIgnoreCase))
            {
                idx = i;
                break;
            }
        }
        Language = list[(idx + 1) % list.Count].Code;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
