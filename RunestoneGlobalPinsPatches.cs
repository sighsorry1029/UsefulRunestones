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
        // Vanilla RuneStone.Interact returns false even after a normal interaction; do not gate on __result.
        UsefulRunestonesRuntime.TryApplyRunestoneGlobalPins(__instance, hold, __state);
    }
}

[HarmonyPatch(typeof(ZRoutedRpc), "RPC_RoutedRPC", typeof(ZRpc), typeof(ZPackage))]
internal static class RunestoneGlobalPinRoutedRpcPatch
{
    private static bool Prefix(ZRoutedRpc __instance, ZRpc rpc, ZPackage pkg)
    {
        return UsefulRunestonesRuntime.ShouldProcessRunestoneGlobalPinRoutedRpc(__instance, rpc, pkg);
    }
}
