namespace PvzFusionLocalizer.Models;

public sealed class GlobalSearchResult
{
    public required TableDescriptor Table { get; init; }
    public required string Key { get; init; }
    public required string SourceSnippet { get; init; }
    public required string TargetSnippet { get; init; }
    public required string EnglishSnippet { get; init; }
    public string TableName => Table.ShortName;
    public string Category => Table.Category;
}
