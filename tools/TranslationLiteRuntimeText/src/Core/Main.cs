namespace TranslationLiteRuntimeText.Core;

public sealed class Main
{
    public static Main? Instance { get; private set; }

    public RuntimeTextMatcher? Matcher { get; private set; }

    private static Action<string>? _logInfo;
    private static Action<string>? _logWarn;
    private DateTime _lastDevWriteUtc = DateTime.MinValue;
    private bool _embeddedLoadAttempted;
    private long _nextRetryTickMs;

    public static void Initialize(Action<string>? logInfo = null, Action<string>? logWarn = null)
    {
        if (Instance is not null)
            return;

        _logInfo = logInfo;
        _logWarn = logWarn;
        Instance = new Main();
        Instance.Start();
    }

    public static void LogInfo(string message) => _logInfo?.Invoke(message);
    public static void LogWarn(string message) => _logWarn?.Invoke(message);

    private void Start()
    {
        // Try PC dev override immediately if present.
        if (AssetLoader.TryLoadFromDevFile(out var devJson, out var devWriteUtc))
        {
            _lastDevWriteUtc = devWriteUtc;
            ApplyJson(devJson!, $"dev file ({ModInfo.DevFileName})");
        }

        TextHooks.Install();
        LogInfo($"{ModInfo.ModName} v{ModInfo.Version} initialized.");
    }

    /// <summary>
    /// Lazily loads the embedded TextAsset from data.unity3d on the first UI text call,
    /// once Unity's Resources system is guaranteed to be ready.
    /// </summary>
    public RuntimeTextMatcher? EnsureMatcherLoaded()
    {
        if (Matcher is not null)
            return Matcher;

        if (_embeddedLoadAttempted && Environment.TickCount64 < _nextRetryTickMs)
            return null;

        _embeddedLoadAttempted = true;
        _nextRetryTickMs = Environment.TickCount64 + 5000L;

        if (AssetLoader.TryLoadFromEmbeddedAsset(out var embeddedJson))
        {
            ApplyJson(embeddedJson!, $"embedded TextAsset '{ModInfo.AssetName}'");
        }

        return Matcher;
    }

    /// <summary>
    /// Optional hot-reload check when a loose dev TranslationLiteRuntimeText.json exists on PC.
    /// </summary>
    public void OnUpdate()
    {
        if (_lastDevWriteUtc == DateTime.MinValue)
            return;

        if (AssetLoader.TryLoadIfDevFileChanged(_lastDevWriteUtc, out var updatedJson, out var newWriteUtc))
        {
            _lastDevWriteUtc = newWriteUtc;
            ApplyJson(updatedJson!, $"reloaded dev file ({ModInfo.DevFileName})");
        }
    }

    private void ApplyJson(string json, string source)
    {
        var matcher = RuntimeTextMatcher.FromJson(json, LogWarn);
        if (matcher is null)
            return;

        Matcher = matcher;
        LogInfo($"Loaded {matcher.RuleCount} runtime text rule(s) for locale '{matcher.Locale}' from {source}.");
    }
}
