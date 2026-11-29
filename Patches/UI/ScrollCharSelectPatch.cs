using System.Reflection;
using BaseLib.Abstracts;
using BaseLib.BaseLibScenes;
using BaseLib.Extensions;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;

namespace BaseLib.Patches.UI;

[HarmonyPatch]
class ScrollCharSelectPatch
{
    private const int VisibleButtons = 8;
    private static readonly int ButtonCount = ModelDb.AllCharacters.Count(character => character is not CustomCharacterModel
        { HideFromVanillaCharacterSelect: true }) + 1; //+1 to count random button
    private static readonly bool ScrollEnabled = ButtonCount >= VisibleButtons;

    static IEnumerable<MethodBase> TargetMethods()
    {
        List<MethodBase> methods =
        [
            typeof(NCharacterSelectScreen).DeclaredMethod("_Ready")
        ];
        var method = nameof(MegaCrit.Sts2.Core.Nodes.Screens.Dread.NDreadScreen).TryGetType()?.DeclaredMethod("_Ready");
        if (method != null) methods.Add(method);
        method = nameof(MegaCrit.Sts2.Core.Nodes.Screens.Blitz.NBlitzScreen).TryGetType()?.DeclaredMethod("_Ready");
        if (method != null) methods.Add(method);
        return methods;
    }
    
    [HarmonyPrefix]
    static void AdjustCharSelectButtons(Node __instance)
    {
        if (!ScrollEnabled)
            return;
        
        BaseLibMain.Logger.Debug("More than 8 selection options, enabling character select scroll");
        
        var selectButtons = __instance.GetNode<Control>("CharSelectButtons");
        var buttonContainer = selectButtons.GetNode<Control>("ButtonContainer");

        var horizontalScroll = NHorizontalScrollContainer.Create("CharSelectButtons", buttonContainer, control =>
        {
            control.Size = control.CustomMinimumSize = new(Math.Min(116f * ButtonCount, 1800f), 200);
        });
        
        selectButtons.ReplaceBy(horizontalScroll);
        horizontalScroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterBottom, Control.LayoutPresetMode.KeepSize);
        buttonContainer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft, Control.LayoutPresetMode.KeepSize);
        
        selectButtons.QueueFree();
    }

    [HarmonyPostfix]
    static void AdjustMouseBehavior(Node __instance)
    {
        if (!ScrollEnabled)
            return;
    
        var horizontalScroll = __instance.GetNode("CharSelectButtons") as NHorizontalScrollContainer;
        if (horizontalScroll == null)
            return;
    
        var buttonContainer = horizontalScroll.GetNode<Control>("ButtonContainer");

        horizontalScroll.CallDeferred(Node.MethodName.SetProcessInput, false);
    
        foreach (var selectButton in buttonContainer.GetChildren().OfType<NCharacterSelectButton>())
            selectButton.MouseFilter = Control.MouseFilterEnum.Pass;

        horizontalScroll.InitFocusScrolling();
    }
}