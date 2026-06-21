using HarmonyLib;

namespace VegvisirRunestones;

[HarmonyPatch(typeof(Vegvisir), nameof(Vegvisir.Interact))]
internal static class VegvisirInteractGlobalEffectsPatch
{
    private static void Postfix(Vegvisir __instance, Humanoid character, bool hold, bool __result)
    {
        VegvisirRunestonesRuntime.TryApplyVegvisirGlobalEffects(__instance, character, hold, __result);
    }
}
