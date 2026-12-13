using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Runs;

namespace BaseLib.Extensions;

public static class LocalContextExtensions
{
    //Will require language version set to 14 to use as an extension method.
    extension(LocalContext)
    {
        /// <summary>
        /// Attempt to get the local player, intended for use in contexts where no combatstate/runstate is directly available.
        /// It should be used only for visual purposes, under the assumption that it may fail to get the local player.
        /// </summary>
        public static Player? TryGetMe()
        {
            return LocalContext.GetMe(RunManager.Instance.State);
        }
    }
}