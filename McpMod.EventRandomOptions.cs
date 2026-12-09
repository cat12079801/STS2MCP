using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Models.Events;

namespace STS2_MCP;

public static partial class McpMod
{
    private enum EventRandomKind
    {
        Upgrade, Tablet, Mirror, Downgrade, Transform, Curse, Potion, UncommonPotion,
        PotionRewards, ChestRewards, TrashCards, TrashRelics, Dolls, CardRewards, ShownRemoval, Unavailable
    }

    private sealed record EventRandomOption(string Key, string Source, EventRandomKind Kind, string? Reason = null)
    {
        public bool UsesDeck => Kind is EventRandomKind.Upgrade or EventRandomKind.Tablet or EventRandomKind.Mirror
            or EventRandomKind.Downgrade or EventRandomKind.Transform or EventRandomKind.ShownRemoval;
    }

    private static EventRandomOption? FindEventRandomOption(Type eventType, string pageOption)
        => Array.Find(EventRandomOptions[eventType], row => row.Key == pageOption);

    // Page and option keys come from the shown EventOption. The source names describe the
    // game method whose input is being read, and are never used to invoke a callback.
    private static readonly Dictionary<Type, EventRandomOption[]> EventRandomOptions = new()
    {
        [typeof(EndlessConveyor)] =
        [
            new("INITIAL.options.OBSERVE_CHEF", "EndlessConveyor.ObserveChef", EventRandomKind.Upgrade),
            new("ALL.options.SPICY_SNAPPY", "EndlessConveyor.SpicySnappy", EventRandomKind.Upgrade),
            new("ALL.options.JELLY_LIVER", "EndlessConveyor.JellyLiver", EventRandomKind.Transform),
            new("ALL.options.SUSPICIOUS_CONDIMENT", "EndlessConveyor.SuspiciousCondiment", EventRandomKind.Potion),
            new("ALL.options.FRIED_EEL", "EndlessConveyor.FriedEel", EventRandomKind.CardRewards)
        ],
        [typeof(TabletOfTruth)] = Enumerable.Range(0, 5).Select(count => new EventRandomOption(
            count == 0 ? "INITIAL.options.DECIPHER_1" : $"DECIPHER_{count}.options.DECIPHER",
            "TabletOfTruth.Decipher;TabletOfTruth.LoseMaxHpAndUpgrade", EventRandomKind.Tablet)).ToArray(),
        // OVERCOME keeps the INITIAL key on every HOLD_ON page. The next card is a hidden draw.
        [typeof(SlipperyBridge)] =
        [
            new("INITIAL.options.OVERCOME", "SlipperyBridge.Overcome;SlipperyBridge.GetNewRandomCard", EventRandomKind.ShownRemoval)
        ],
        [typeof(Reflections)] = [new("INITIAL.options.TOUCH_A_MIRROR", "Reflections.TouchAMirror", EventRandomKind.Mirror)],
        [typeof(WelcomeToWongos)] =
        [
            new("INITIAL.options.LEAVE", "WelcomeToWongos.Leave", EventRandomKind.Downgrade),
            new("INITIAL.options.BARGAIN_BIN", "WelcomeToWongos.BuyBargainBin", EventRandomKind.Unavailable, RelicBagUnavailable),
            new("INITIAL.options.MYSTERY_BOX", "WelcomeToWongos.BuyMysteryBox;WongosMysteryTicket", EventRandomKind.Unavailable,
                "The ticket resolves in later combats.")
        ],
        [typeof(AromaOfChaos)] = [new("INITIAL.options.LET_GO", "AromaOfChaos.LetGo", EventRandomKind.Transform)],
        [typeof(MorphicGrove)] = [new("INITIAL.options.GROUP", "MorphicGrove.Group", EventRandomKind.Transform)],
        [typeof(Symbiote)] = [new("INITIAL.options.KILL_WITH_FIRE", "Symbiote.KillWithFire", EventRandomKind.Transform)],
        [typeof(WhisperingHollow)] =
        [
            new("INITIAL.options.HUG", "WhisperingHollow.Hug", EventRandomKind.Transform),
            new("INITIAL.options.GOLD", "WhisperingHollow.Gold;PotionReward.Populate", EventRandomKind.PotionRewards)
        ],
        [typeof(Trial)] =
        [
            new("NONDESCRIPT.options.INNOCENT", "Trial.NondescriptInnocent", EventRandomKind.Unavailable,
                "The deck changes before the transformation selector opens."),
            new("MERCHANT.options.GUILTY", "Trial.MerchantGuilty", EventRandomKind.Unavailable, RelicBagUnavailable)
        ],
        [typeof(MuseumOfTorture)] = [new("DISPLAY.options.TAKE", "MuseumOfTorture.TakeRelic", EventRandomKind.Curse)],
        [typeof(PotionCourier)] = [new("INITIAL.options.RANSACK", "PotionCourier.Ransack", EventRandomKind.UncommonPotion)],
        [typeof(Wellspring)] = [new("INITIAL.options.BOTTLE", "Wellspring.Bottle", EventRandomKind.Potion)],
        [typeof(WuppyInTrouble)] = [new("INITIAL.options.IGNORE", "WuppyInTrouble.Ignore", EventRandomKind.Potion)],
        [typeof(TheLegendsWereTrue)] = [new("INITIAL.options.SLOWLY_FIND_AN_EXIT", "TheLegendsWereTrue.SlowlyFindAnExit", EventRandomKind.Potion)],
        [typeof(WarHistorianRepy)] = [new("INITIAL.options.UNLOCK_CHEST", "WarHistorianRepy.UnlockChest;PotionReward.Populate", EventRandomKind.ChestRewards)],
        [typeof(TrashHeap)] =
        [
            new("INITIAL.options.GRAB", "TrashHeap.Grab;TrashHeap.Cards", EventRandomKind.TrashCards),
            new("INITIAL.options.DIVE_IN", "TrashHeap.DiveIn;TrashHeap.Relics", EventRandomKind.TrashRelics)
        ],
        [typeof(DollRoom)] =
        [
            new("INITIAL.options.RANDOM", "DollRoom.ChooseRandom", EventRandomKind.Dolls),
            new("INITIAL.options.TAKE_SOME_TIME", "DollRoom.TakeSomeTime", EventRandomKind.Dolls),
            new("INITIAL.options.EXAMINE", "DollRoom.Examine", EventRandomKind.Dolls)
        ],
        [typeof(InfestedAutomaton)] =
        [
            new("INITIAL.options.STUDY", "InfestedAutomaton.Study", EventRandomKind.CardRewards),
            new("INITIAL.options.TOUCH_CORE", "InfestedAutomaton.TouchCore", EventRandomKind.CardRewards)
        ],
        [typeof(WaterfallOfObviousSecrets)] =
        [
            new("ENTER.options.NEGOTIATE", "WaterfallOfObviousSecrets.Negotiate", EventRandomKind.CardRewards),
            new("ENTER.options.BEAT_UP", "WaterfallOfObviousSecrets.BeatUp", EventRandomKind.Unavailable, RelicBagUnavailable)
        ],
        [typeof(BrainLeech)] =
        [
            new("INITIAL.options.SHARE_KNOWLEDGE", "BrainLeech.ShareKnowledge", EventRandomKind.CardRewards),
            new("INITIAL.options.RIP", "BrainLeech.Rip", EventRandomKind.CardRewards)
        ],
        [typeof(RoomFullOfCheese)] = [new("INITIAL.options.GORGE", "RoomFullOfCheese.Gorge", EventRandomKind.CardRewards)],
        [typeof(ColorfulPhilosophers)] = new[] { "NECROBINDER", "IRONCLAD", "REGENT", "FOOL", "SILENT", "DEFECT" }
            .Select(color => new EventRandomOption("INITIAL.options." + color,
                "ColorfulPhilosophers.OfferRewards", EventRandomKind.CardRewards)).ToArray(),
        [typeof(TheFutureOfPotions)] = [new("INITIAL.options.POTION", "TheFutureOfPotions.Trade", EventRandomKind.CardRewards)],
        [typeof(LuminousChoir)] = [new("INITIAL.options.OFFER_TRIBUTE", "LuminousChoir.OfferTribute", EventRandomKind.Unavailable, RelicBagUnavailable)],
        [typeof(RanwidTheElder)] =
        [
            new("INITIAL.options.GOLD", "RanwidTheElder.GiveGold", EventRandomKind.Unavailable, RelicBagUnavailable),
            new("INITIAL.options.POTION", "RanwidTheElder.GivePotion", EventRandomKind.Unavailable, RelicBagUnavailable),
            new("INITIAL.options.RELIC", "RanwidTheElder.GiveRelic", EventRandomKind.Unavailable, RelicBagUnavailable)
        ],
        [typeof(RoundTeaParty)] = [new("PICK_FIGHT.options.CONTINUE_FIGHT", "RoundTeaParty.ContinueFight", EventRandomKind.Unavailable, RelicBagUnavailable)],
        [typeof(ThisOrThat)] = [new("INITIAL.options.ORNATE", "ThisOrThat.Ornate", EventRandomKind.Unavailable, RelicBagUnavailable)],
        [typeof(UnrestSite)] = [new("INITIAL.options.KILL", "UnrestSite.Kill", EventRandomKind.Unavailable, RelicBagUnavailable)],
        [typeof(BattlewornDummy)] = Enumerable.Range(1, 3).Select(setting => new EventRandomOption(
            $"INITIAL.options.SETTING_{setting}", $"BattlewornDummy.Setting{setting};BattlewornDummy.Resume", EventRandomKind.Unavailable,
            "The outcome and reward depend on a later combat.")).ToArray(),
        [typeof(PunchOff)] =
        [
            new("INITIAL.options.NAB", "PunchOff.Nab;RelicReward.Populate", EventRandomKind.Unavailable, RelicBagUnavailable),
            new("I_CAN_TAKE_THEM.options.FIGHT", "PunchOff.Fight;PotionReward.Populate", EventRandomKind.Unavailable,
                "The rewards depend on a later combat.")
        ]
    };

    private const string RelicBagUnavailable = "RelicFactory.PullNextRelicFromFront consumes a hidden relic grab bag.";
}
