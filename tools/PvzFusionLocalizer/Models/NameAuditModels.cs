using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace PvzFusionLocalizer.Models;

// =========================================================================
// Frozen JSON Report DTOs (docs/name_audit_report.md, schema_version "1.0")
// =========================================================================

public sealed class NameAuditReport
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; set; } = string.Empty;

    [JsonPropertyName("tool_version")]
    public string ToolVersion { get; set; } = string.Empty;

    [JsonPropertyName("generated_at")]
    public string GeneratedAt { get; set; } = string.Empty;

    [JsonPropertyName("locale")]
    public string Locale { get; set; } = string.Empty;

    [JsonPropertyName("compare_to")]
    public string? CompareTo { get; set; }

    [JsonPropertyName("almanac_ids_stable")]
    public bool AlmanacIdsStable { get; set; } = true;

    [JsonPropertyName("entities")]
    public List<NameAuditEntity> Entities { get; set; } = new();

    [JsonPropertyName("findings")]
    public List<NameAuditFinding> Findings { get; set; } = new();

    [JsonPropertyName("string_terms")]
    public List<NameAuditStringTerm> StringTerms { get; set; } = new();

    [JsonPropertyName("summary")]
    public NameAuditSummary? Summary { get; set; }
}

public sealed class NameAuditEntity
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("zh")]
    public string Zh { get; set; } = string.Empty;

    [JsonPropertyName("zh_aliases")]
    public List<string> ZhAliases { get; set; } = new();

    [JsonPropertyName("canonical")]
    public string Canonical { get; set; } = string.Empty;

    [JsonPropertyName("allowed_variants")]
    public List<string> AllowedVariants { get; set; } = new();

    [JsonPropertyName("aliases")]
    public List<string> Aliases { get; set; } = new();

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("ignored")]
    public bool Ignored { get; set; }

    [JsonPropertyName("ignore_reason")]
    public string? IgnoreReason { get; set; }
}

public sealed class NameAuditSpan
{
    [JsonPropertyName("start")]
    public int Start { get; set; }

    [JsonPropertyName("end")]
    public int End { get; set; }
}

public sealed class NameAuditFinding
{
    [JsonPropertyName("file")]
    public string File { get; set; } = string.Empty;

    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("entity_id")]
    public string EntityId { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("confidence")]
    public string Confidence { get; set; } = string.Empty;

    [JsonPropertyName("found_text")]
    public string FoundText { get; set; } = string.Empty;

    [JsonPropertyName("expected")]
    public string Expected { get; set; } = string.Empty;

    [JsonPropertyName("span")]
    public NameAuditSpan Span { get; set; } = new();

    [JsonPropertyName("original_value")]
    public string OriginalValue { get; set; } = string.Empty;

    [JsonPropertyName("suggested_value")]
    public string? SuggestedValue { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;

    [JsonPropertyName("in_baseline")]
    public bool InBaseline { get; set; }
}

public sealed class NameAuditStringTerm
{
    [JsonPropertyName("file")]
    public string File { get; set; } = string.Empty;

    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("entity_ids")]
    public List<string> EntityIds { get; set; } = new();
}

public sealed class NameAuditSummary
{
    [JsonPropertyName("total_strings_scanned")]
    public int TotalStringsScanned { get; set; }

    [JsonPropertyName("total_findings")]
    public int TotalFindings { get; set; }

    [JsonPropertyName("total_non_baseline_findings")]
    public int TotalNonBaselineFindings { get; set; }

    [JsonPropertyName("by_confidence")]
    public Dictionary<string, int> ByConfidence { get; set; } = new();

    [JsonPropertyName("by_confidence_non_baseline")]
    public Dictionary<string, int> ByConfidenceNonBaseline { get; set; } = new();

    [JsonPropertyName("by_kind")]
    public Dictionary<string, int> ByKind { get; set; } = new();

    [JsonPropertyName("by_file")]
    public Dictionary<string, int> ByFile { get; set; } = new();

    [JsonPropertyName("entities_count")]
    public int EntitiesCount { get; set; }

    [JsonPropertyName("ignored_entities_count")]
    public int IgnoredEntitiesCount { get; set; }

    [JsonPropertyName("fixable_count")]
    public int FixableCount { get; set; }

    [JsonPropertyName("tag_split_skipped_count")]
    public int TagSplitSkippedCount { get; set; }
}

// =========================================================================
// Workbench UI View-Model Items
// =========================================================================

public sealed class NameAuditFindingItem : INotifyPropertyChanged
{
    private bool _inBaseline;
    private bool _isApplied;
    private bool _isFirstInEntityGroup;
    private bool _isFirstInFileGroup;

    public required NameAuditFinding Finding { get; init; }
    public required string NormalizedFile { get; init; }
    public required string EntityZh { get; init; }
    public required string EntityCanonical { get; init; }
    public string EntityHeaderLabel =>
        string.IsNullOrEmpty(EntityZh) ? Finding.EntityId : $"{EntityZh} → {EntityCanonical}";

    public string File => Finding.File;
    public string Key => Finding.Key;
    public string EntityId => Finding.EntityId;
    public string Kind => Finding.Kind;
    public string Confidence => Finding.Confidence;
    public string FoundText => Finding.FoundText;
    public string Expected => Finding.Expected;
    public string Reason => Finding.Reason;
    public string? SuggestedValue => Finding.SuggestedValue;

    public bool IsHigh => string.Equals(Finding.Confidence, "high", StringComparison.OrdinalIgnoreCase);
    public bool IsLow => string.Equals(Finding.Confidence, "low", StringComparison.OrdinalIgnoreCase);
    public bool IsInfo => string.Equals(Finding.Confidence, "info", StringComparison.OrdinalIgnoreCase);

    public string KeyPreview
    {
        get
        {
            if (string.IsNullOrEmpty(Finding.Key)) return string.Empty;
            var single = Finding.Key.Replace("\r\n", " ").Replace("\n", " ");
            return single.Length > 120 ? single[..120] + "…" : single;
        }
    }

    public string ReplacementSummary =>
        !string.IsNullOrEmpty(Finding.FoundText)
            ? $"\"{Finding.FoundText}\" → \"{Finding.Expected}\""
            : $"Missing \"{Finding.Expected}\"";

    public bool InBaseline
    {
        get => _inBaseline;
        set
        {
            if (_inBaseline == value) return;
            _inBaseline = value;
            Finding.InBaseline = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanApplyFix));
            OnPropertyChanged(nameof(CanIgnore));
        }
    }

    public bool IsApplied
    {
        get => _isApplied;
        set
        {
            if (_isApplied == value) return;
            _isApplied = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanApplyFix));
        }
    }

    public bool IsFirstInEntityGroup
    {
        get => _isFirstInEntityGroup;
        set
        {
            if (_isFirstInEntityGroup == value) return;
            _isFirstInEntityGroup = value;
            OnPropertyChanged();
        }
    }

    public bool IsFirstInFileGroup
    {
        get => _isFirstInFileGroup;
        set
        {
            if (_isFirstInFileGroup == value) return;
            _isFirstInFileGroup = value;
            OnPropertyChanged();
        }
    }

    public bool CanApplyFix => Finding.SuggestedValue != null && !_inBaseline && !_isApplied;
    public bool CanIgnore => !_inBaseline;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class TermHintChip : INotifyPropertyChanged
{
    private bool _isMissing;

    public required string EntityId { get; init; }
    public required string Zh { get; init; }
    public required string Canonical { get; init; }
    public required IReadOnlyList<string> AllowedVariants { get; init; }
    public string DisplayLabel => $"{Zh} → {Canonical}";

    public string TooltipText
    {
        get
        {
            var baseTip = $"Click to insert \"{Canonical}\" ({EntityId})";
            if (AllowedVariants.Count > 0)
            {
                baseTip += $"\nAllowed variants: {string.Join(", ", AllowedVariants)}";
            }
            if (_isMissing)
            {
                baseTip += "\nNot yet found in target text.";
            }
            return baseTip;
        }
    }

    public bool IsMissing
    {
        get => _isMissing;
        set
        {
            if (_isMissing == value) return;
            _isMissing = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TooltipText));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
