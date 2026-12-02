namespace PvzFusionLocalizer.Models;

public sealed class AppSettings
{
    public string LastRepoRoot { get; set; } = string.Empty;
    public string LastLocaleCode { get; set; } = string.Empty;
    public string SelectedPlatform { get; set; } = "PC";
    public string SelectedVariant { get; set; } = "lite";
    public string PcDir { get; set; } = @"build\PC_PVZ-Fusion-4.2";
    public string BaseApk { get; set; } = @"build\pvzrh4.2.apk";
    public bool IsLightTheme { get; set; } = false;
    public bool AutoScrollLog { get; set; } = true;
    public bool IsGlossaryOpen { get; set; } = true;
    public int PageSize { get; set; } = 100;
    public bool ShowKeyColumn { get; set; } = true;
    public bool ShowChineseColumn { get; set; } = true;
    public bool ShowEnglishColumn { get; set; } = true;
    public bool ShowTargetColumn { get; set; } = true;
    public bool ShowWarningColumn { get; set; } = true;
}
