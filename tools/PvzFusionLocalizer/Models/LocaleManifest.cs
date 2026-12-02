using System.Text.Json.Serialization;

namespace PvzFusionLocalizer.Models;

public sealed class LocaleManifest
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = "en";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "English";

    [JsonPropertyName("native_name")]
    public string NativeName { get; set; } = "English";

    [JsonPropertyName("font")]
    public string Font { get; set; } = "Fonts/English.ttf";

    [JsonPropertyName("game_version")]
    public string GameVersion { get; set; } = "4.2";

    [JsonIgnore]
    public string DisplayLabel => string.IsNullOrWhiteSpace(Name) ? Code : $"{Code} — {Name}";
}
