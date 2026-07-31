using HarmonyLib;

namespace UsefulRunestones;

[HarmonyPatch(typeof(RuneStone), nameof(RuneStone.Interact))]
internal static class RuneStoneInteractGlobalPinsPatch
{
    private static void Prefix(RuneStone __instance, ref string? __state)
    {
        __state = __instance.m_locationName;
    }

    private static void Postfix(RuneStone __instance, bool hold, string? __state)
    {
        UsefulRunestonesRuntime.TryApplyRunestoneGlobalPins(__instance, hold, __state);
    }
}
