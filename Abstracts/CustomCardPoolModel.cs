using BaseLib.Patches.Content;
using BaseLib.Patches.UI;
using BaseLib.Utils;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;
using MegaCrit.Sts2.Core.Saves;

namespace BaseLib.Abstracts;

//All card pools must either be a character pool or a shared pool, otherwise they will not be found.
//Character pools are found from CharacterModel.CardPool
//Shared pools are defined in ModelDb.AllSharedCardPools
public abstract class CustomCardPoolModel : CardPoolModel, ICustomModel, ICustomEnergyIconPool
{
    public CustomCardPoolModel()
    {
        if (IsShared) ModelDbSharedCardPoolsPatch.Register(this);
    }

    /// <summary>
    /// Back image of a card. Not required; basegame cards all use the same frames, colored using a shader.
    /// Ancient rarity uses a separate frame that ignores this logic.
    /// </summary>
    public virtual Texture2D? CustomFrame(CustomCardModel card)
    {
        return null;
    }
    /// <summary>
    /// Material is a shader material that will be applied to the frame texture. A custom frame can be used by overriding <seealso cref="CustomFrame"/>.
    /// Override this only if you have a custom shadermaterial.
    /// If not overridden, a custom material will be automatically defined using <seealso cref="ShaderColor"/>.
    /// </summary>
    public override string CardFrameMaterialPath => "card_frame_red";

    /// <summary>
    /// Used for HSV values of material shader.
    /// HSV can instead be overridden directly.
    /// </summary>
    public virtual Color ShaderColor => new("FFFFFF");
    public virtual float H => ShaderColor.H;
    public virtual float S => ShaderColor.S;
    public virtual float V => ShaderColor.V;

    /// <summary>
    /// Returns all cards contained in the pool. This method does not need to be overriden if you are using
    /// CustomCardModel; content will be added through ModHelper.ConcatModelsFromMods
    /// </summary>
    /// <returns></returns>
    protected override CardModel[] GenerateAllCards() => [];

    /// <summary>
    /// Should be true for a pool not tied to a specific character, like the Curse or Status pool.
    /// </summary>
    public virtual bool IsShared => false;

    /// <summary>
    /// Override this to load a custom tres from `images/atlases/ui_atlas.sprites/card/energy_{EnergyColorName}.tres`
    /// Otherwise, override BigEnergyIconPath and TextEnergyIconPath.
    /// </summary>
    public override string EnergyColorName => CustomEnergyIconPatches.GetEnergyColorName(Id);
    
    /// <summary>
    /// Override and provide a .tres or .png or similar
    /// </summary>
    public virtual string? BigEnergyIconPath => null;
    public virtual string? TextEnergyIconPath => null;

    /// <summary>
    /// Override to true if all cards in this pool should automatically be marked as seen in the compendium
    /// </summary>
    public virtual bool SeenByDefault => false;
}

[HarmonyPatch(typeof(NCardLibraryGrid), "RefreshVisibility")]
static class CustomCardPoolMarkAsSeenPatch
{
    [HarmonyPrefix]
    public static void MarkAllAsSeen()
    {
        foreach (var cardPool in ModelDb.AllCardPools)
            if (cardPool is CustomCardPoolModel customCardPool && customCardPool.SeenByDefault)
                foreach (var card in cardPool.AllCards) SaveManager.Instance.MarkCardAsSeen(card);
    }
}

[HarmonyPatch(typeof(CardPoolModel), "FrameMaterial", MethodType.Getter)]
class CustomCardPoolMaterialPatch
{
    private static readonly Dictionary<Type, ShaderMaterial> _poolMaterials = [];
    
    [HarmonyPrefix]
    static bool UseCustomMaterial(CardPoolModel __instance, ref Material __result)
    {
        if (__instance is CustomCardPoolModel customPool) {
            if (!customPool.CardFrameMaterialPath.Equals("card_frame_red")) return true;

            if (!_poolMaterials.TryGetValue(__instance.GetType(), out ShaderMaterial? shaderMaterial))
            {
                shaderMaterial = ShaderUtils.GenerateHsv(customPool.H, customPool.S, customPool.V);
                _poolMaterials[__instance.GetType()] = shaderMaterial;
            }

            __result = shaderMaterial;
            return false;
        }
        return true;
    }
}
