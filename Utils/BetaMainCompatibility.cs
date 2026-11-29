using System.Collections;
using System.Reflection;
using BaseLib.Extensions;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.ValueProps;

namespace BaseLib.Utils;

/// <summary>
/// Utility methods to allow compatibility between main branch and beta branch.
/// </summary>
public static class BetaMainCompatibility
{
    private static Lazy<SemanticVersion> _versionInfo = new(GetVersion);
    /// <summary>
    /// Game version from <see cref="ReleaseInfoManager.SemVer"/>. If this fails to resolve
    /// will return default version of 999.999.999
    /// Intended to be used to determine if certain compatibility patches are necessary, not for 100%
    /// accurate version info.
    /// </summary>
    public static SemanticVersion Version => _versionInfo.Value;

    private static SemanticVersion GetVersion()
    {
        SemanticVersion version;
        // Lazy simple method, just assuming version is too new if it fails
        try
        {
            version = ReleaseInfoManager.Instance.SemVer ?? new SemanticVersion(999, 999, 999);
        }
        catch (Exception)
        {
            version = new SemanticVersion(999, 999, 999);
            BaseLibMain.Logger.Warn("Exception occurred attempting to retrieve semantic version with naive method");
        }
        BaseLibMain.Logger.Info($"Naive game version: {version}");
        
        return version;
    }


    /// <summary>
    /// Compatibility for versions above 111, where this method was adjusted
    /// </summary>
    public static void UndoEndTurnReadyForCardSelect(this CombatManager combatManager, Player player)
    {
        _undoEndTurn.Invoke(combatManager, player);
    }
    private static VariableMethod _undoEndTurn = new(
        (typeof(CombatManager), "UndoReadyToEndTurn",
            [typeof(Player)],
            [0]),
        (typeof(CardSelectCmd), "UndoEndTurnIfNecessary",
            [typeof(Player)],
            [0])
    );
    

    /// <summary>
    /// Compatibility for versions above 111, where card selector stack was moved to RunManager
    /// </summary>
    public static ICardSelector? CurrentCardSelector(Player player)
    {
        if (_cardSelectorStack != null)
        {
            if (RunManager.Instance == null) return null;
            var stack = _cardSelectorStack.Invoke(RunManager.Instance, null);
            if (stack == null) return null;
            _getSelector ??= stack.GetType().GetMethod("GetSelector");
            return _getSelector?.Invoke(stack, [player]) as ICardSelector;
        }

        return _oldSelector?.Invoke(null, null) as ICardSelector;
    }

    private static MethodInfo? _cardSelectorStack = typeof(RunManager).PropertyGetter("CardSelectorStack");
    private static MethodInfo? _getSelector = null;
    private static MethodInfo? _oldSelector = typeof(CardSelectCmd).PropertyGetter("Selector");

    /// <summary>
    /// Compatibility extension for RelicOption for versions above 111
    /// </summary>
    public static EventOption RelicOptionCompatibility(this AncientEventModel ancient, RelicModel relic, string pageName = "INITIAL")
    {
        return _relicOption.Invoke<EventOption>(ancient, relic, pageName, null)!;
    }
    private static VariableMethod _relicOption = new(
        (typeof(AncientEventModel), "RelicOption",
            [typeof(RelicModel), typeof(string), typeof(string)],
            [0, 1, 2]),
        (typeof(AncientEventModel), "RelicOption",
            [typeof(RelicModel), typeof(string)],
            [0, 1])
    );

    /// <summary>
    /// Compatibility extension for versions above 114 where silent bool was added as parameter to UpgradeInternal
    /// </summary>
    /// <param name="card"></param>
    /// <param name="silent"></param>
    public static void UpgradeInternalCompatibility(this CardModel card, bool silent = false)
    {
        _upgradeInternal.Invoke(card, silent);
    }
    private static VariableMethod _upgradeInternal = new(
        (typeof(CardModel), nameof(CardModel.UpgradeInternal),
            [typeof(bool)],
            [0]),
        (typeof(CardModel), nameof(CardModel.UpgradeInternal),
            [],
            [])
    );

    /// <summary>
    /// Compatibility extension for versions above 114 where owner Node was added
    /// </summary>
    public static void RemoveHotkeyPressedBindingCompatibility(this NHotkeyManager hotkeyManager, string hotkey,
        Node owner, Action action)
    {
        _removeHotkeyPressedBinding.Invoke(hotkeyManager, hotkey, owner, action);
    }
    private static VariableMethod _removeHotkeyPressedBinding = new(
        (typeof(NHotkeyManager), nameof(NHotkeyManager.RemoveHotkeyPressedBinding),
            [typeof(string), typeof(Node), typeof(Action)],
            [0, 1, 2]),
        (typeof(NHotkeyManager), nameof(NHotkeyManager.RemoveHotkeyPressedBinding),
            [typeof(string), typeof(Action)],
            [0, 2])
    );

    /// <summary>
    /// Compatibility extension for versions above 114 where owner Node was added
    /// </summary>
    public static void PushHotkeyPressedBindingCompatibility(this NHotkeyManager hotkeyManager, string hotkey,
        Node owner, Action action, long sequence = 0)
    {
        _pushHotkeyPressedBinding.Invoke(hotkeyManager, hotkey, owner, action, sequence);
    }
    private static VariableMethod _pushHotkeyPressedBinding = new(
        (typeof(NHotkeyManager), nameof(NHotkeyManager.PushHotkeyPressedBinding),
            [typeof(string), typeof(Node), typeof(Action), typeof(long)],
            [0, 1, 2, 3]),
        (typeof(NHotkeyManager), nameof(NHotkeyManager.PushHotkeyPressedBinding),
            [typeof(string), typeof(Action), typeof(long)],
            [0, 2, 3]),
        (typeof(NHotkeyManager), nameof(NHotkeyManager.PushHotkeyPressedBinding),
            [typeof(string), typeof(Action)],
            [0, 2])
    );
    
    /// <summary>
    /// Compatibility extension method to use instead of FromCard that works on both main and beta branch.
    /// </summary>
    public static AttackCommand FromCardCompatibility(this AttackCommand command, CardModel card, CardPlay? cardPlay)
    {
        return _fromCard.Invoke<AttackCommand>(command, card, cardPlay)!;
    }
    private static VariableMethod _fromCard = new(
        (typeof(AttackCommand), "FromCard",
            [typeof(CardModel), typeof(CardPlay)],
            [0, 1]),
        (typeof(AttackCommand), "FromCard",
            [typeof(CardModel)],
            [0])
    );

    /// <summary>
    /// Compatibility from 109 -> 110, new control method added to NControllerManager
    /// Equivalent to old IsUsingController, now replaced with IsUsingDirectionalNavigation which also includes keyboard
    /// </summary>
    public static bool IsUsingButtonInputsCompatibility(this NControllerManager controllerManager)
    {
        return _isUsingButtonInput.Get(controllerManager);
    }

    /// <summary>
    /// Compatibility from 107 -> 110, StartRunLobbyPlayer rename of LobbyPlayer type
    /// </summary>
    public static bool LobbyLocalReady(this StartRunLobby lobby)
    {
        return _lobbyPlayerIsReady.Get(_lobbyPlayer.Get(lobby));
    }

    private static Type _lobbyPlayerType = "MegaCrit.Sts2.Core.Entities.Multiplayer.StartRunLobbyPlayer".TryGetType()
                                           ?? "MegaCrit.Sts2.Core.Entities.Multiplayer.LobbyPlayer".TryGetType()
                                           ?? throw new Exception("Unable to find type for StartRunLobbyPlayer");

    private static VariableReference<object> _lobbyPlayer = new(typeof(StartRunLobby), "LocalPlayer");
    private static VariableReference<bool> _lobbyPlayerIsReady = new(_lobbyPlayerType, "isReady");

    private static VariableReference<bool> _isUsingButtonInput = new(
        (typeof(NControllerManager), "IsUsingController"),
        (typeof(NControllerManager), "IsUsingDirectionalNavigation"));

    public static Task SignalPlayerChoiceBegunCompatibility(this PlayerChoiceContext context, Player player,
        PlayerChoiceOptions options)
    {
        return _signalPlayerChoiceBegun.Invoke<Task>(context, player, options)!;
    }
    private static VariableMethod _signalPlayerChoiceBegun = new(
        (typeof(PlayerChoiceContext), "SignalPlayerChoiceBegun",
            [typeof(Player), typeof(PlayerChoiceOptions)],
            [0, 1]),
        (typeof(PlayerChoiceContext), "SignalPlayerChoiceBegun",
            [typeof(PlayerChoiceOptions)],
            [1])
    );

    public static void CacheSavedProperties(Type t)
    {
        _injectSavedPropertiesType.Invoke(null, t);
    }

    private static VariableMethod _injectSavedPropertiesType = new(
        ("MegaCrit.Sts2.Core.Saves.Runs.SavedPropertiesTypeCache", "CachePropertiesForType",
            [typeof(Type)],
            [0]),
        ("MegaCrit.Sts2.Core.Multiplayer.Serialization.ModelIdSerializationCache", "CachePropertiesForType",
            [typeof(Type), null, null],
            [0])
    );
    

    public static class AttackCommand_
    {
        [Obsolete("No longer differs between main and beta.")]
        public static VariableMethod TargetingAllOpponents = new((typeof(AttackCommand), "TargetingAllOpponents",
            [null],
            [0])
        );
        [Obsolete("No longer differs between main and beta.")]
        public static VariableMethod TargetingRandomOpponents = new((typeof(AttackCommand), "TargetingRandomOpponents",
                [null, typeof(bool)],
                [0, 1])
        );
    }

    public static class Hook_
    {
        [Obsolete("No longer differs between main and beta.")]
        public static VariableMethod ModifyBlock = new((typeof(Hook), "ModifyBlock", 
                [null, typeof(Creature), typeof(decimal), typeof(ValueProp), typeof(CardModel), typeof(CardPlay), typeof(IEnumerable<AbstractModel>)], 
                [0, 1, 2, 3, 4, 5, 6])
        );
    }

    public static class Creature_
    {
        private static MethodInfo? OldInfiniteHp = typeof(Creature).PropertyGetter("ShowsInfiniteHp");
        private static MethodInfo? NewInfiniteHp = typeof(Creature).PropertyGetter(nameof(Creature.HpDisplay));
        [Obsolete("No longer differs between main and beta.")]
        public static bool ShowsInfiniteHp(Creature creature)
        {
            if (OldInfiniteHp != null) return (bool) (OldInfiniteHp.Invoke(creature, []) ?? throw new InvalidOperationException());
            if (NewInfiniteHp != null)
            {
                var hpDisplayEnumVal = NewInfiniteHp.Invoke(creature, []);
                return Convert.ToInt32(hpDisplayEnumVal) is 1 or 2;
            }

            throw new InvalidOperationException("Could not find property for infinite hp check");
        }
    }

    public static class CardModel_
    {
        
    }

    public static class _ModManifest
    {
        private static readonly FieldInfo DependencyField = typeof(ModManifest).DeclaredField("dependencies");
        
        [Obsolete("No longer differs between main and beta.")]
        public static bool HasDependency(ModManifest modManifest, string dependencyId)
        {
            var dependencies = DependencyField.GetValue(modManifest);
            if (dependencies == null) return false;

            if (dependencies is List<string> stringList)
            {
                return stringList.Contains(dependencyId);
            }

            try
            {
                var dependenciesType = dependencies.GetType();
                if (!dependenciesType.IsConstructedGenericType) return false;
                if (dependencies is not IList untypedList) return false;
                
                var idField = dependenciesType.GenericTypeArguments[0].GetField("id");
                if (idField == null) return false;

                foreach (var dependency in untypedList)
                {
                    var idValue = idField.GetValue(dependency);
                    if (idValue is string s && s == dependencyId)
                        return true;
                }
            }
            catch (Exception e)
            {
                BaseLibMain.Logger.Error(e.Message);
            }

            return false;
        }
    }
}

/// <summary>
/// Reference to a field/property/method with multiple possible names.
/// </summary>
/// <typeparam name="T"></typeparam>
public class VariableReference<T>
{
    private Func<object?, T?> _get;
    
    public static implicit operator T(VariableReference<T> obj)
    {
        return obj._get.Invoke(null)!;
    }

    public T Get(object? obj = null)
    {
        return _get.Invoke(obj)!;
    }
    
    public VariableReference(params (Type, string)[] possibleReferences)
    {
        foreach (var entry in possibleReferences)
        {
            var func = TryName(entry.Item1, entry.Item2);
            if (func == null) continue;
            
            _get = func;
            return;
        }
        throw new Exception(
            $"Unable to find any field or property of type {typeof(T)} from set {string.Join(",", possibleReferences)}");
    }
    
    public VariableReference(Type definingType, params string[] possibleNames)
    {
        foreach (var name in possibleNames)
        {
            var func = TryName(definingType, name);
            if (func == null) continue;
            
            _get = func;
            return;
        }

        throw new Exception(
            $"Unable to find any field or property of type {typeof(T)} with name in \'{string.Join(",", possibleNames)}\' in type {definingType.FullName}");
    }

    private Func<object?, T?>? TryName(Type t, string name)
    {
        if (name.EndsWith("()")) //method
        {
            var method = t.GetMethod(name[..^2], BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
            if (method == null) return null;
            
            if (method.GetParameters().Length > 0) throw new Exception("VariableReference only supports no-param methods; use VariableMethod instead");
            return obj => (T?) method.Invoke(obj, []);
        }
        
        var field = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
        if (field != null)
        {
            return obj => (T?)field.GetValue(obj);
        }

        var prop = t.GetProperty(name);
        if (prop != null)
        {
            return obj => (T?)prop.GetValue(obj);
        }

        return null;
    }
}

public class VariableMethod
{
    private MethodInfo? _method;

    private readonly Dictionary<Type, MethodInfo> _genericCalls = [];
    private readonly int[] _paramIndicies;
    private readonly int _requiredParamCount;
    
    public int ParamCount => _paramIndicies.Length;
    

    public VariableMethod(params (string, string, Type?[], int[])[] possibleDefinitions) : this(possibleDefinitions.Select(def 
        => (def.Item1.TryGetType(), def.Item2, def.Item3, def.Item4, (Func<MethodInfo, bool>?) null)).ToArray())
    {
    }

    public VariableMethod(params (Type?, string, Type?[], int[])[] possibleDefinitions) : this(possibleDefinitions.Select(def 
        => (def.Item1, def.Item2, def.Item3, def.Item4, (Func<MethodInfo, bool>?) null)).ToArray())
    {
    }

    public VariableMethod(params (Type?, string, Type?[], int[], Func<MethodInfo, bool>?)[] possibleDefinitions)
    {
        _paramIndicies = [];
        foreach (var possible in possibleDefinitions)
        {
            if (possible.Item1 == null) continue;

            _requiredParamCount = possible.Item3.Length;
            _method = possible.Item1.GetMethodExt(possible.Item2, extraFilter: possible.Item5, parameterTypes: possible.Item3);
            if (_method != null)
            {
                _paramIndicies = possible.Item4;
                break;
            }
        }

        if (_method == null)
            throw new Exception($"Failed to get VariableMethod {possibleDefinitions.Join(
                def => $"[{def.Item1?.Name ?? "UNKNOWN"}.{def.Item2}({def.Item3.Join(paramType => paramType?.Name ?? "ANY")})]")}");
    }
    
    public void Invoke(object? instance, params object?[] args)
    {
        var finalArgs = new object?[_requiredParamCount];
        int i = 0;
        for (; i < _paramIndicies.Length; ++i)
            finalArgs[i] = args[_paramIndicies[i]];
        for (; i < _requiredParamCount; ++i)
            finalArgs[i] = null;
        
        _method!.Invoke(instance, finalArgs);
    }
    
    public T? Invoke<T>(object? instance, params object?[] args)
    {
        var finalArgs = new object?[_requiredParamCount];
        int i = 0;
        for (; i < _paramIndicies.Length; ++i)
            finalArgs[i] = args[_paramIndicies[i]];
        for (; i < _requiredParamCount; ++i)
            finalArgs[i] = null;
        
        return (T?) _method!.Invoke(instance, finalArgs);
    }
    public TReturn? InvokeGeneric<TReturn, TGeneric>(object? instance, params object?[] args)
    {
        if (!_genericCalls.TryGetValue(typeof(TGeneric), out var method))
        {
            method = _method!.MakeGenericMethod(typeof(TGeneric));
            _genericCalls[typeof(TGeneric)] = method;
        }

        var finalArgs = new object?[_requiredParamCount];
        int i = 0;
        for (; i < _paramIndicies.Length; ++i)
            finalArgs[i] = args[_paramIndicies[i]];
        for (; i < _requiredParamCount; ++i)
            finalArgs[i] = null;
        
        return (TReturn?) method.Invoke(instance, finalArgs);
    }
    public void InvokeGeneric<TGeneric>(object? instance, params object?[] args)
    {
        if (!_genericCalls.TryGetValue(typeof(TGeneric), out var method))
        {
            method = _method!.MakeGenericMethod(typeof(TGeneric));
            _genericCalls[typeof(TGeneric)] = method;
        }

        var finalArgs = new object?[_requiredParamCount];
        int i = 0;
        for (; i < _paramIndicies.Length; ++i)
            finalArgs[i] = args[_paramIndicies[i]];
        for (; i < _requiredParamCount; ++i)
            finalArgs[i] = null;
        
        method.Invoke(instance, finalArgs);
    }
}