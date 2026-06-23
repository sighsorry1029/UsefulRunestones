using HarmonyLib;

namespace UsefulRunestones;

[HarmonyPatch(typeof(Vegvisir), nameof(Vegvisir.Interact))]
internal static class VegvisirInteractGlobalEffectsPatch
{
    private static void Postfix(Vegvisir __instance, Humanoid character, bool hold, bool __result)
    {
        UsefulRunestonesRuntime.TryApplyVegvisirGlobalEffects(__instance, character, hold, __result);
    }
}
