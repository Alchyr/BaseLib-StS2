using System.Reflection;
using BaseLib.Cards;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace BaseLib.Patches.Features;

[HarmonyPatch(typeof(Player))]
public class GravePatch
{
    private static MethodInfo? TargetMethod = AccessTools.DeclaredMethod(typeof(Player), "PopulateCombatState");
    
    static IEnumerable<MethodBase> TargetMethods()
    {
        if (TargetMethod != null) yield return TargetMethod;
    }
    
    
    [HarmonyPostfix]
    static void MoveGraveCards(Player __instance)
    {
        List<CardModel> gravecards = new List<CardModel>();
        foreach (CardModel c in __instance.PlayerCombatState.DrawPile.Cards)
        {
            if (IsGrave(c))
            {
                gravecards.Add(c);
            }
        }
        foreach (CardModel c in gravecards)
        {
            __instance.PlayerCombatState.DrawPile.RemoveInternal(c);
            __instance.PlayerCombatState.DiscardPile.AddInternal(c);
        }
    }

    public static bool IsGrave(CardModel c)
    {
        return c.Keywords.Contains(BaseLibKeywords.Grave);
    }
    
}