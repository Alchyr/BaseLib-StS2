using System.Reflection.Emit;
using BaseLib.Extensions;
using BaseLib.Utils.Patching;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.PotionLab;

namespace BaseLib.Patches.Fixes;

[HarmonyPatch(typeof(NPotionLabCategory), nameof(NPotionLabCategory.LoadPotions))]
class DistinctPotionsInLab
{
    //Adds a "distinct" call to the secondary list of potions generated based on all character potion pools.
    [HarmonyTranspiler]
    static List<CodeInstruction> AddDistinct(IEnumerable<CodeInstruction> code)
    {
        if (!typeof(Enumerable).TryGetMethodExt(nameof(Enumerable.Distinct), out var distinct, 
                parameterTypes: [ null ]))
            throw new Exception("Failed to get Enumerable.Distinct");
        distinct = distinct.MakeGenericMethod(typeof(PotionModel));
        return new InstructionPatcher(code)
            .Match(new CallMatcher(
                typeof(Enumerable).Method(nameof(Enumerable.Concat), generics: [typeof(PotionModel)])))
            .InsertBeforeMatch([
                new CodeInstruction(OpCodes.Call, distinct)
            ]);
    }
}