#if BEPINEX
using BepInEx;
using BepInEx.Unity.IL2CPP;
using TranslationLiteRuntimeText.Core;

namespace TranslationLiteRuntimeText.Core;

[BepInPlugin(ModInfo.HarmonyId, ModInfo.ModName, ModInfo.Version)]
public class BepInExEntry : BasePlugin
{
    public override void Load()
    {
        Main.Initialize(
            msg => Log.LogInfo(msg),
            msg => Log.LogWarning(msg));
    }
}
#endif
