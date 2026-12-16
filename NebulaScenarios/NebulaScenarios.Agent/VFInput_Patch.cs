#region

using HarmonyLib;

#endregion

namespace NebulaScenarios.Agent;

[HarmonyPatch(typeof(VFInput))]
public static class VFInput_Patch
{
    [HarmonyPostfix]
    [HarmonyPatch(nameof(VFInput._buildConfirm), MethodType.Getter)]
    public static void _buildConfirm_Postfix(ref VFInput.InputValue __result)
    {
        Pointer.OverrideButton(ref __result);
    }

    // The blueprint paste tool reads the left button here instead.
    [HarmonyPostfix]
    [HarmonyPatch(nameof(VFInput.blueprintPasteOperate0), MethodType.Getter)]
    public static void blueprintPasteOperate0_Postfix(ref VFInput.InputValue __result)
    {
        Pointer.OverrideButton(ref __result);
    }
}
