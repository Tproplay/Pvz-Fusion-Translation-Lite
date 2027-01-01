using System.Text.Json.Serialization;

namespace TranslationLiteRuntimeText.Core;

public sealed class RuntimeTextConfig
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; } = 1;

    [JsonPropertyName("locale")]
    public string Locale { get; set; } = "en";

    [JsonPropertyName("exact")]
    public Dictionary<string, string> Exact { get; set; } = new();

    [JsonPropertyName("replace")]
    public Dictionary<string, string> Replace { get; set; } = new();

    [JsonPropertyName("regex")]
    public List<RegexRuleEntry> Regex { get; set; } = new();

    [JsonPropertyName("exclude_objects")]
    public List<string> ExcludeObjects { get; set; } = new();
}

public sealed class RegexRuleEntry
{
    [JsonPropertyName("pattern")]
    public string Pattern { get; set; } = string.Empty;

    [JsonPropertyName("replacement")]
    public string Replacement { get; set; } = string.Empty;
}
