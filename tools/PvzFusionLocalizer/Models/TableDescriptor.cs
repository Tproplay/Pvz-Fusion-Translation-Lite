namespace PvzFusionLocalizer.Models;

public enum TableKind
{
    FlatDict,
    RegexDict,
    AlmanacPlants,
    AlmanacZombies,
    TravelBuffs,
    PlainText
}

public sealed class TableDescriptor
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public required string Category { get; init; }
    public required string RelativePath { get; init; }
    public required TableKind Kind { get; init; }
    public string? DumpRelativePath { get; init; }
}
