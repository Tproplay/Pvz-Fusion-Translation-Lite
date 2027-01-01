#if MELONLOADER
using MelonLoader;
using TranslationLite;
using TranslationLite.Core;

[assembly: MelonInfo(typeof(MelonLoaderEntry), ModInfo.ModName, ModInfo.Version, ModInfo.Developer)]
[assembly: MelonGame("LanPiaoPiao", "PlantsVsZombiesRH")]
[assembly: HarmonyDontPatchAll]

namespace TranslationLite.Core;

public class MelonLoaderEntry : MelonMod
{
    public override void OnInitializeMelon()
    {
        Main.Initialize(
            msg => LoggerInstance.Msg(msg),
            msg => LoggerInstance.Warning(msg));
    }

    public override void OnUpdate() => Main.Instance?.OnUpdate();
}
#endif
