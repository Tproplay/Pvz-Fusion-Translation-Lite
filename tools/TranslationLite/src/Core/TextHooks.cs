using System.Reflection;
using HarmonyLib;

namespace TranslationLite.Core;

/// <summary>
/// Version-independent Harmony hooks on stable Unity/TextMeshPro rendering setters.
/// Never references game-specific classes so one compiled DLL works across game updates.
/// </summary>
public static class TextHooks
{
    [ThreadStatic]
    private static bool _isApplying;

    private static PropertyInfo? _gameObjectProp;
    private static PropertyInfo? _objectNameProp;
    private static bool _nameReflectionInit;

    public static void Install()
    {
        var harmony = new HarmonyLib.Harmony(ModInfo.HarmonyId);
        int patchedCount = 0;

        var prefix = new HarmonyMethod(typeof(TextHooks), nameof(StringArg0Prefix));

        // 1. TMPro.TMP_Text (covers both TextMeshProUGUI and TextMeshPro 3D)
        var tmpTextType = AccessTools.TypeByName("TMPro.TMP_Text");
        if (tmpTextType is not null)
        {
            patchedCount += TryPatch(harmony, tmpTextType.GetMethod("set_text", new[] { typeof(string) }), prefix);
            patchedCount += TryPatch(harmony, tmpTextType.GetMethod("SetText", new[] { typeof(string) }), prefix);
            patchedCount += TryPatch(harmony, tmpTextType.GetMethod("SetText", new[] { typeof(string), typeof(bool) }), prefix);
        }
        else
        {
            Main.LogWarn("TMPro.TMP_Text not found; TMP hooks skipped.");
        }

        // 2. UnityEngine.UI.Text (legacy uGUI text)
        var uiTextType = AccessTools.TypeByName("UnityEngine.UI.Text");
        if (uiTextType is not null)
        {
            patchedCount += TryPatch(harmony, uiTextType.GetMethod("set_text", new[] { typeof(string) }), prefix);
        }
        else
        {
            Main.LogWarn("UnityEngine.UI.Text not found; legacy UI.Text hook skipped.");
        }

        Main.LogInfo($"Installed {patchedCount} runtime text hook(s).");
    }

    private static int TryPatch(HarmonyLib.Harmony harmony, MethodBase? target, HarmonyMethod prefix)
    {
        if (target is null)
            return 0;

        try
        {
            harmony.Patch(target, prefix: prefix);
            return 1;
        }
        catch (Exception ex)
        {
            Main.LogWarn($"Failed to patch {target.DeclaringType?.FullName}.{target.Name}: {ex.Message}");
            return 0;
        }
    }

    private static void StringArg0Prefix(object? __instance, ref string? __0)
    {
        if (_isApplying || string.IsNullOrEmpty(__0))
            return;

        Main.Instance?.OnUpdate();
        var matcher = Main.Instance?.EnsureMatcherLoaded();
        if (matcher is null)
            return;

        _isApplying = true;
        try
        {
            var translated = matcher.TryTranslate(__0);
            if (translated is null)
                return;

            // Only inspect GameObject name when a rule actually matched (keeps non-matches blazing fast).
            var objName = TryGetGameObjectName(__instance);
            if (matcher.IsExcludedObjectName(objName))
                return;

            __0 = translated;
        }
        catch
        {
            // Never break UI rendering if a hook encounters an unexpected object.
        }
        finally
        {
            _isApplying = false;
        }
    }

    private static string? TryGetGameObjectName(object? component)
    {
        if (component is null)
            return null;

        try
        {
            if (!_nameReflectionInit)
            {
                _nameReflectionInit = true;
                var compType = AccessTools.TypeByName("UnityEngine.Component");
                var objType = AccessTools.TypeByName("UnityEngine.Object");
                _gameObjectProp = compType is not null ? AccessTools.Property(compType, "gameObject") : null;
                _objectNameProp = objType is not null ? AccessTools.Property(objType, "name") : null;
            }

            if (_gameObjectProp is null || _objectNameProp is null)
                return null;

            var go = _gameObjectProp.GetValue(component);
            return go is not null ? _objectNameProp.GetValue(go) as string : null;
        }
        catch
        {
            return null;
        }
    }
}
