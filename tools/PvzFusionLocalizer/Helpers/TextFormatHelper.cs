namespace PvzFusionLocalizer.Helpers;

public static class TextFormatHelper
{
    public static string Plural(int count, string singular, string? plural = null)
    {
        var noun = count == 1 ? singular : (plural ?? $"{singular}s");
        return $"{count:N0} {noun}";
    }
}
