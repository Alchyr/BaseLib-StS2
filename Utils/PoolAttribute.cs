using HarmonyLib;

namespace BaseLib.Utils;

[AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
public sealed class PoolAttribute : Attribute
{
    private Type? _poolType;
    private string? _poolClassName;
    
    public PoolAttribute(Type poolType)
    {
        _poolType = poolType;
    }

    public PoolAttribute(string poolClassName)
    {
        _poolClassName = poolClassName;
    }

    public Type? PoolType
    {
        get { return _poolType ??= TryGetPoolType(); }
    }

    private Type? TryGetPoolType()
    {
        if (_poolClassName == null) return null;

        var type = AccessTools.TypeByName(_poolClassName);
        if (type == null)
        {
            BaseLibMain.Logger.Debug($"Failed to find pool type {_poolClassName} by name.");
        }
        return type;
    }
}
