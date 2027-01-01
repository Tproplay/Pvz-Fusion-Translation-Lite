using System.Reflection;
using HarmonyLib;

namespace TranslationLite.Core;

/// <summary>
/// Loads TranslationLiteRuntimeText from an optional loose PC dev file first,
/// otherwise from the embedded Unity TextAsset inside data.unity3d (works on PC and Android).
/// Uses reflection so the mod compiles with zero game-specific Unity interop DLL references.
/// </summary>
public static class AssetLoader
{
    private static bool _reflectionInitialized;
    private static MethodInfo? _resourcesLoadMethod;
    private static PropertyInfo? _textAssetTextProp;
    private static PropertyInfo? _il2CppPointerProp;
    private static ConstructorInfo? _textAssetPtrCtor;
    private static object? _textAssetIl2CppType;
    private static bool _missingAssetWarned;
    private static long _lastDevCheckTickMs;

    private static string? GetDevFilePath()
    {
        try
        {
            var baseDir = AppContext.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDir))
            {
                var candidate = Path.Combine(baseDir, ModInfo.DevFileName);
                if (File.Exists(candidate))
                    return candidate;
            }

            var cwdCandidate = Path.Combine(Directory.GetCurrentDirectory(), ModInfo.DevFileName);
            if (File.Exists(cwdCandidate))
                return cwdCandidate;
        }
        catch
        {
            // Ignore IO/path issues on restricted environments.
        }
        return null;
    }

    public static bool TryLoadFromDevFile(out string? json, out DateTime lastWriteUtc)
    {
        json = null;
        lastWriteUtc = DateTime.MinValue;

        var path = GetDevFilePath();
        if (path is null)
            return false;

        try
        {
            json = File.ReadAllText(path);
            lastWriteUtc = File.GetLastWriteTimeUtc(path);
            return !string.IsNullOrWhiteSpace(json);
        }
        catch (Exception ex)
        {
            Main.LogWarn($"Failed to read dev file '{path}': {ex.Message}");
            return false;
        }
    }

    public static bool TryLoadIfDevFileChanged(DateTime previousWriteUtc, out string? json, out DateTime newWriteUtc)
    {
        json = null;
        newWriteUtc = previousWriteUtc;

        var now = Environment.TickCount64;
        if (now - _lastDevCheckTickMs < 1000L)
            return false;
        _lastDevCheckTickMs = now;

        var path = GetDevFilePath();
        if (path is null)
            return false;

        try
        {
            var currentWrite = File.GetLastWriteTimeUtc(path);
            if (currentWrite <= previousWriteUtc)
                return false;

            json = File.ReadAllText(path);
            newWriteUtc = currentWrite;
            return !string.IsNullOrWhiteSpace(json);
        }
        catch
        {
            return false;
        }
    }

    public static bool TryLoadFromEmbeddedAsset(out string? json)
    {
        json = null;
        EnsureReflection();

        if (_resourcesLoadMethod is null || _textAssetIl2CppType is null || _textAssetTextProp is null)
            return false;

        try
        {
            var asset = _resourcesLoadMethod.Invoke(null, new[] { ModInfo.AssetName, _textAssetIl2CppType });
            if (asset is null)
            {
                if (!_missingAssetWarned)
                {
                    _missingAssetWarned = true;
                    Main.LogWarn($"Embedded TextAsset '{ModInfo.AssetName}' not found in data.unity3d (will retry silently).");
                }
                return false;
            }

            var typedAsset = asset;
            if (_textAssetPtrCtor is not null && _il2CppPointerProp is not null && !asset.GetType().IsAssignableTo(_textAssetTextProp.DeclaringType))
            {
                var ptr = _il2CppPointerProp.GetValue(asset);
                if (ptr is not IntPtr nativePtr || nativePtr == IntPtr.Zero)
                    return false;
                typedAsset = _textAssetPtrCtor.Invoke(new object[] { nativePtr });
            }

            json = _textAssetTextProp.GetValue(typedAsset) as string;
            return !string.IsNullOrWhiteSpace(json);
        }
        catch (Exception ex)
        {
            if (!_missingAssetWarned)
            {
                _missingAssetWarned = true;
                Main.LogWarn($"Failed loading embedded TextAsset '{ModInfo.AssetName}': {ex.Message}");
            }
            return false;
        }
    }

    private static void EnsureReflection()
    {
        if (_reflectionInitialized)
            return;
        _reflectionInitialized = true;

        try
        {
            var resourcesType = AccessTools.TypeByName("UnityEngine.Resources");
            var textAssetType = AccessTools.TypeByName("UnityEngine.TextAsset");
            var il2CppTypeClass = AccessTools.TypeByName("Il2CppSystem.Type");

            if (resourcesType is null || textAssetType is null || il2CppTypeClass is null)
                return;

            var il2CppTypeHelper = AccessTools.TypeByName("Il2CppInterop.Runtime.Il2CppType");
            var fromMethod = il2CppTypeHelper?.GetMethod("From", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Type) }, null);
            _textAssetIl2CppType = fromMethod?.Invoke(null, new object[] { textAssetType });
            _textAssetTextProp = AccessTools.Property(textAssetType, "text");
            _textAssetPtrCtor = textAssetType.GetConstructor(new[] { typeof(IntPtr) });
            var il2CppObjBaseType = AccessTools.TypeByName("Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase");
            _il2CppPointerProp = il2CppObjBaseType is not null ? AccessTools.Property(il2CppObjBaseType, "Pointer") : null;
            _resourcesLoadMethod = resourcesType.GetMethod(
                "Load",
                BindingFlags.Public | BindingFlags.Static,
                null,
                new[] { typeof(string), il2CppTypeClass },
                null);
        }
        catch (Exception ex)
        {
            Main.LogWarn($"AssetLoader reflection init failed: {ex.Message}");
        }
    }
}
