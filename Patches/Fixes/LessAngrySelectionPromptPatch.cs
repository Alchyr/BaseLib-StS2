using BaseLib.Abstracts;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;

namespace BaseLib.Patches.Fixes;

[HarmonyPatch(typeof(CardModel), nameof(CardModel.SelectionScreenPrompt), MethodType.Getter)]
class LessAngrySelectionPromptPatch
{
    [HarmonyPrefix]
    static bool AllowMissingLocForCustomCardModels(ref LocString __result, CardModel __instance)
    {
        if (__instance is CustomCardModel)
        {
            __result = new LocString("cards", __instance.Id.Entry + ".selectionScreenPrompt");
            if (!__result.Exists()) return false;
        }

        return true;
    }
}