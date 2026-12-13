using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;

namespace BaseLib.Extensions;

public static class ModelExtensions
{
    public static string LocKey(this AbstractModel model, string subKey)
    {
        return $"{model.Id.Entry}.{subKey}";
    }

    public static DynamicVarSet? GetDynamicVarSet(this AbstractModel model)
    {
        return model switch
        {
            CardModel card => card.DynamicVars,
            RelicModel relic => relic.DynamicVars,
            PowerModel power => power.DynamicVars,
            PotionModel potion => potion.DynamicVars,
            EnchantmentModel enchantment => enchantment.DynamicVars,
            EventModel ev => ev.DynamicVars,
            _ => null
        };
    }

    public static DynamicVar GetDynamicVar(this AbstractModel model, string varKey)
    {
        return model.GetDynamicVarSet()?[varKey] ?? throw new Exception($"{model.GetType().Name} does not have dynamic vars (or is unsupported by GetDynamicVar)");
    }

    internal static Creature? GetModelOwner(this AbstractModel model)
    {
        if (model is CardModel card) return card.Owner.Creature;
        if (model is RelicModel relic) return relic.Owner.Creature;
        if (model is PotionModel potion) return potion.Owner.Creature;
        if (model is PowerModel power) return power.Owner;
        if (model is OrbModel orb) return orb.Owner.Creature;

        try
        {
            var ownerProp = model.GetType().GetProperty("Owner");
            return ownerProp?.GetValue(model) as Creature;
        }
        catch (Exception)
        {
            // ignored
        }

        return null;
    }
}