namespace PvzFusionLocalizer.Models;

public sealed class AppSettings
{
    public string LastRepoRoot { get; set; } = string.Empty;
    public string LastLocaleCode { get; set; } = string.Empty;
    public string SelectedPlatform { get; set; } = "PC";
    public string SelectedVariant { get; set; } = "lite";
    public bool BuildStrings { get; set; } = true;
    public bool BuildTextures { get; set; } = true;
    public bool BuildEnhancedTextures { get; set; } = false;
    public bool BuildAudios { get; set; } = false;
    public string PcDir { get; set; } = @"build\PC_PVZ-Fusion-4.2";
    public string BaseApk { get; set; } = @"build\pvzrh4.2.apk";
    public bool IsLightTheme { get; set; } = false;
    public bool IsSidebarCollapsed { get; set; } = false;
    public bool AutoScrollLog { get; set; } = true;
    public bool IsGlossaryOpen { get; set; } = true;
    public int PageSize { get; set; } = 100;
    public bool ShowKeyColumn { get; set; } = true;
    public bool ShowChineseColumn { get; set; } = true;
    public bool ShowEnglishColumn { get; set; } = true;
    public bool ShowTargetColumn { get; set; } = true;
    public bool ShowWarningColumn { get; set; } = true;
    public bool ShowRichTextInGrid { get; set; } = false;
    public bool WrapGridText { get; set; } = true;
    public bool ColorTagRegexPatterns { get; set; } = true;
    public bool EnableTagAutocomplete { get; set; } = true;
    public bool ShowEntryInspector { get; set; } = true;
    public bool ShowInspectorReference { get; set; } = true;
    public bool ShowInspectorPreview { get; set; } = true;
    public bool SyncZenScroll { get; set; } = false;
    public bool AutoCheckTranslationUpdates { get; set; } = true;
    public bool AutoCheckAppUpdates { get; set; } = true;
    public bool SkipRepoSetupPrompt { get; set; } = false;
    public bool IsDebugMode { get; set; } = false;
    public double KeyColumnWidth { get; set; } = 80;
    public double ChineseColumnWidth { get; set; } = 260;
    public double EnglishColumnWidth { get; set; } = 260;
    public double TargetColumnWidth { get; set; } = 360;
    public double WarningColumnWidth { get; set; } = 36;
    public double InspectorRowHeight { get; set; } = 240;
    public double ZenLeftColumnRatio { get; set; } = 0.33;
    public double ZenEditorRowRatio { get; set; } = 0.60;
    public double ZenSourceRowRatio { get; set; } = 0.42;
}
