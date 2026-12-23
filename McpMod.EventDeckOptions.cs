using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Events;

namespace STS2_MCP;

public static partial class McpMod
{
    // DeckChangesFirst rows report no candidates. PendingAddition instead names the one card that the
    // callback puts at the end of the deck before the selector opens; the current deck still gives the rows.
    private sealed record EventDeckOption(string TextKey, string Method, string Effect, int? Count = 1,
        CardTag? BasicTag = null, string? ResultCardId = null, bool DeckChangesFirst = false,
        Type? PendingAddition = null);

    // EventOption.TextKey and the callback that opens the selector in sts2-ae309f85.
    // ZenWeaver opens removal from a shared method. Conveyor opens transformation
    // from JellyLiver only, after the shown dish's callback has started.
    // Trial.NondescriptInnocent (sts2-370a9fc5) awaits AddCurseToDeck<Doubt>, then FromDeckForTransformation(2).
    private static readonly Dictionary<Type, EventDeckOption[]> EventDeckOptions = new()
    {
        [typeof(DoorsOfLightAndDark)] =
        [
            new("DOORS_OF_LIGHT_AND_DARK.pages.INITIAL.options.LIGHT", "Light", "upgrade"),
            new("DOORS_OF_LIGHT_AND_DARK.pages.INITIAL.options.DARK", "Dark", "remove")
        ],
        [typeof(AromaOfChaos)] =
        [
            new("AROMA_OF_CHAOS.pages.INITIAL.options.MAINTAIN_CONTROL", "MaintainControl", "upgrade"),
            new("AROMA_OF_CHAOS.pages.INITIAL.options.LET_GO", "LetGo", "transform")
        ],
        [typeof(SpiritGrafter)] = [new("SPIRIT_GRAFTER.pages.INITIAL.options.REJECTION", "Rejection", "upgrade")],
        [typeof(SapphireSeed)] = [new("SAPPHIRE_SEED.pages.INITIAL.options.EAT", "Eat", "upgrade")],
        [typeof(Wellspring)] = [new("WELLSPRING.pages.INITIAL.options.BATHE", "Bathe", "remove")],
        [typeof(LuminousChoir)] = [new("LUMINOUS_CHOIR.pages.INITIAL.options.REACH_INTO_THE_FLESH", "ReachIntoTheFlesh", "remove", 2)],
        [typeof(FieldOfManSizedHoles)] = [new("FIELD_OF_MAN_SIZED_HOLES.pages.INITIAL.options.RESIST", "Resist", "remove", Count: null)],
        [typeof(ZenWeaver)] =
        [
            new("ZEN_WEAVER.pages.INITIAL.options.EMOTIONAL_AWARENESS", "RemoveCardsAndProceed", "remove"),
            new("ZEN_WEAVER.pages.INITIAL.options.ARACHNID_ACUPUNCTURE", "RemoveCardsAndProceed", "remove", 2)
        ],
        [typeof(Amalgamator)] =
        [
            new("AMALGAMATOR.pages.INITIAL.options.COMBINE_STRIKES", "CombineStrikes", "remove", 2, CardTag.Strike),
            new("AMALGAMATOR.pages.INITIAL.options.COMBINE_DEFENDS", "CombineDefends", "remove", 2, CardTag.Defend)
        ],
        [typeof(WhisperingHollow)] = [new("WHISPERING_HOLLOW.pages.INITIAL.options.HUG", "Hug", "transform")],
        [typeof(MorphicGrove)] = [new("MORPHIC_GROVE.pages.INITIAL.options.GROUP", "Group", "transform", 2)],
        [typeof(Symbiote)] = [new("SYMBIOTE.pages.INITIAL.options.KILL_WITH_FIRE", "KillWithFire", "transform", Count: null)],
        [typeof(WoodCarvings)] =
        [
            new("WOOD_CARVINGS.pages.INITIAL.options.BIRD", "Bird", "transform", ResultCardId: "PECK"),
            new("WOOD_CARVINGS.pages.INITIAL.options.TORUS", "Torus", "transform", ResultCardId: "TORIC_TOUGHNESS")
        ],
        [typeof(EndlessConveyor)] = [new("ENDLESS_CONVEYOR.pages.ALL.options.JELLY_LIVER", "JellyLiver", "transform")],
        [typeof(Trial)] =
        [
            new("TRIAL.pages.MERCHANT.options.INNOCENT", "MerchantInnocent", "upgrade", 2, DeckChangesFirst: true),
            new("TRIAL.pages.NONDESCRIPT.options.INNOCENT", "NondescriptInnocent", "transform", 2, PendingAddition: typeof(Doubt))
        ]
    };
}
