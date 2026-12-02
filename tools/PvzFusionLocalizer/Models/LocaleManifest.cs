using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace PvzFusionLocalizer.Models;

public sealed class LocaleManifest : INotifyPropertyChanged
{
    private string _code = "en";
    private string _name = "English";
    private string _nativeName = "English";
    private string _font = "Fonts/English.ttf";
    private string _gameVersion = "4.2";

    [JsonPropertyName("code")]
    public string Code
    {
        get => _code;
        set
        {
            if (_code == value) return;
            _code = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayLabel));
        }
    }

    [JsonPropertyName("name")]
    public string Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            _name = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayLabel));
        }
    }

    [JsonPropertyName("native_name")]
    public string NativeName
    {
        get => _nativeName;
        set
        {
            if (_nativeName == value) return;
            _nativeName = value;
            OnPropertyChanged();
        }
    }

    [JsonPropertyName("font")]
    public string Font
    {
        get => _font;
        set
        {
            if (_font == value) return;
            _font = value;
            OnPropertyChanged();
        }
    }

    [JsonPropertyName("game_version")]
    public string GameVersion
    {
        get => _gameVersion;
        set
        {
            if (_gameVersion == value) return;
            _gameVersion = value;
            OnPropertyChanged();
        }
    }

    [JsonIgnore]
    public string DisplayLabel => string.IsNullOrWhiteSpace(Name) ? Code : $"{Code} — {Name}";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
