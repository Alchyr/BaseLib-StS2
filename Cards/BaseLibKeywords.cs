using BaseLib.Patches.Content;
using MegaCrit.Sts2.Core.Entities.Cards;

namespace BaseLib.Cards;

public class BaseLibKeywords
{
    /// See PurgePatch and AfterCardPlayedPatch
    /// <summary>
    /// A card that removes itself from the deck when played.
    /// </summary>
    [CustomEnum] [KeywordProperties(AutoKeywordPosition.After)] public static CardKeyword Purge;
    
    /// See GravePatch
    /// <summary>
    /// A card that starts in the discard pile.
    /// </summary>
    [CustomEnum] [KeywordProperties(AutoKeywordPosition.After)] public static CardKeyword Grave;
}