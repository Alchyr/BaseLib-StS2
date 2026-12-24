using System.Text.RegularExpressions;
using Godot;
using MegaCrit.Sts2.Core.Modding;

namespace BaseLib.Config;

/// <summary>
/// Copies one config's file from its old location, <c>user://mod_configs/</c>, to the mod storage. The old file is
/// then renamed (<c>MyMod.cfg</c> to <c>MyMod.migrated.cfg</c>), not deleted: unlike the storage, it can be shared
/// by multiple Steam accounts, which may also want to use it.
///
/// This entire class is intended to be removed in the future, if raw I/O becomes entirely disallowed; for that reason,
/// all ModConfig raw I/O is now in this class.
/// </summary>
internal sealed partial class LegacyConfigMigration
{
    private readonly string _path;
    private readonly string _migratedPath;

    /// <param name="name">The filename passed to the config's constructor, or else its root namespace.</param>
    public LegacyConfigMigration(string name)
    {
        name = SpecialCharRegex().Replace(name, "");
        if (!name.Contains('.')) name += ".cfg";

        var folder = Path.Combine(OS.GetUserDataDir(), "mod_configs");
        _path = Path.Combine(folder, name);
        // The real extension stays last, as Windows may hide it
        _migratedPath = Path.Combine(folder, name.Insert(name.LastIndexOf('.'), ".migrated"));
    }

    public bool HasFile => HasContent(_migratedPath) || HasContent(_path);

    private static bool HasContent(string path) => new FileInfo(path) is { Exists: true, Length: > 0 };

    /// <summary>Copies the file to the storage as it is, and renames the old one.</summary>
    /// <param name="storage">The storage to copy to.</param>
    /// <param name="storageName">The file's new name in the storage.</param>
    /// <returns>The file's content, even if writing it to the storage failed. Null if it couldn't be read.</returns>
    public byte[]? Migrate(ModStorage storage, string storageName)
    {
        // If both exist, the renamed file has the original settings. The other one was then written by an older BaseLib
        // after a downgrade, starting from defaults.
        var source = HasContent(_migratedPath) ? _migratedPath : _path;
        var sourceName = Path.GetFileName(source);
        byte[]? bytes = null;

        // Retry briefly: antivirus software or sync tools may lock the file for a moment
        for (var attempt = 1; bytes == null; attempt++)
        {
            try
            {
                bytes = File.ReadAllBytes(source);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 4)
                {
                    BaseLibMain.Logger.Warn($"Couldn't read the old config file {sourceName}: {e.Message}");
                    return null;
                }

                Thread.Sleep(100);
            }
        }

        if (!storage.WriteBytes(storageName, bytes))
        {
            BaseLibMain.Logger.Warn($"Couldn't copy the old config file {sourceName} to {storageName} in the mod storage.");
            return bytes;
        }

        BaseLibMain.Logger.Info($"Copied the old config file {sourceName} to {storageName} in the mod storage.");
        Retire();
        return bytes;
    }

    /// <summary>
    /// Renames the old file, so that nobody edits it by mistake. Never overwrites an already renamed file: it may be
    /// the only copy of another account's settings.
    /// </summary>
    public void Retire()
    {
        try
        {
            if (File.Exists(_path) && !File.Exists(_migratedPath)) File.Move(_path, _migratedPath);
        }
        catch (Exception e)
        {
            BaseLibMain.Logger.Warn($"Couldn't rename the old config file {Path.GetFileName(_path)}: {e.Message}");
        }
    }

    [GeneratedRegex("[^a-zA-Z0-9_.]")]
    private static partial Regex SpecialCharRegex();
}
