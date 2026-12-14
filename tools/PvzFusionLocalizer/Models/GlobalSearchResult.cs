using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PvzFusionLocalizer.Models;

public enum SearchScopeField
{
    All,
    Target,
    Source,
    English
}

public sealed class GlobalSearchResult : INotifyPropertyChanged
{
    private bool _isIncluded = true;

    public required TableDescriptor Table { get; init; }
    public TranslationEntry? Entry { get; init; }
    public required string Key { get; init; }
    public required string SourceText { get; init; }
    public required string EnglishText { get; init; }
    public required string TargetText { get; init; }
    public required string SourceSnippet { get; init; }
    public required string TargetSnippet { get; init; }
    public required string EnglishSnippet { get; init; }

    public string TableName => Table.ShortName;
    public string Category => Table.Category;
    public bool IsProtected => Entry?.IsProtected ?? false;
    public bool HasTargetMatch { get; init; }

    public bool ShowEnglishLine =>
        !string.IsNullOrEmpty(EnglishText) &&
        !string.Equals(EnglishText, TargetText, StringComparison.Ordinal);

    public bool ShowKeyLine =>
        !string.Equals(Key, SourceText, StringComparison.Ordinal);

    public bool IsIncluded
    {
        get => _isIncluded;
        set
        {
            if (_isIncluded == value) return;
            _isIncluded = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
