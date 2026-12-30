using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP
{
    public static partial class McpMod
    {
        private static int RunSubscriberCount;
        internal static readonly List<Func<AbstractModel>> RunSubscribers = [];
        private static bool FailRunSubscriberRead;
        private static int CountModHookSubscribers(string field) => field == "_runHookSubscribers"
            && !FailRunSubscriberRead ? RunSubscriberCount + RunSubscribers.Count
                : throw new InvalidOperationException("Cannot read the run hook registry.");
    }
}

namespace MegaCrit.Sts2.Core.Models.Events
{
    public sealed class TabletOfTruth(int times = 0) : EventModel(new("TABLET_OF_TRUTH"), new("石板"))
    {
        private int _decipherCount = times;
        public int Times => _decipherCount;
    }

    public sealed class SlipperyBridge() : EventModel(new("SLIPPERY_BRIDGE"), new("滑りやすい橋"))
    {
        private CardModel? _randomCardToLose;
        public CardModel? Shown { get => _randomCardToLose; set => _randomCardToLose = value; }
    }

    public sealed class TrashHeap() : EventModel(new("TRASH_HEAP"), new("ゴミ"))
    {
        private static CardModel[] Cards => [new("CLASH", CardType.Attack), new("STACK", CardType.Skill)];
        private static RelicModel[] Relics => [new RelicA(), new RelicB()];
        private sealed class RelicA : RelicModel;
        private sealed class RelicB : RelicModel;
    }

    public sealed class Reflections() : EventModel(new("REFLECTIONS"), new("鏡"));
    public sealed partial class WelcomeToWongos() : EventModel(new("WELCOME_TO_WONGOS"), new("ウォンゴズ"));
    public sealed partial class MuseumOfTorture() : EventModel(new("MUSEUM_OF_TORTURE"), new("博物館"));
    public sealed class PotionCourier() : EventModel(new("POTION_COURIER"), new("運び屋"));
    public sealed class WuppyInTrouble() : EventModel(new("WUPPY_IN_TROUBLE"), new("ワッピー"));
    public sealed class TheLegendsWereTrue() : EventModel(new("THE_LEGENDS_WERE_TRUE"), new("伝説"));
    public sealed class WarHistorianRepy() : EventModel(new("WAR_HISTORIAN_REPY"), new("歴史家"));
    public sealed class DollRoom() : EventModel(new("DOLL_ROOM"), new("人形"))
    {
        private sealed class DollChoice(RelicModel model)
        {
            public readonly RelicModel relic = model;
        }

        private static readonly DollChoice[] _dolls = [new(new DaughterOfTheWind()), new(new MrStruggles()), new(new BingBong())];
    }
    public sealed class InfestedAutomaton() : EventModel(new("INFESTED_AUTOMATON"), new("機械"));
    public sealed class WaterfallOfObviousSecrets() : EventModel(new("WATERFALL_OF_OBVIOUS_SECRETS"), new("滝"));
    public sealed class BrainLeech() : EventModel(new("BRAIN_LEECH"), new("ヒル"));
    public sealed class RoomFullOfCheese() : EventModel(new("ROOM_FULL_OF_CHEESE"), new("チーズ"));
    public sealed class ColorfulPhilosophers() : EventModel(new("COLORFUL_PHILOSOPHERS"), new("哲学者"));
    public sealed class TheFutureOfPotions() : EventModel(new("THE_FUTURE_OF_POTIONS"), new("未来"));
    public sealed class RanwidTheElder() : EventModel(new("RANWID_THE_ELDER"), new("長老"));
    public sealed class RoundTeaParty() : EventModel(new("ROUND_TEA_PARTY"), new("お茶会"));
    public sealed class ThisOrThat() : EventModel(new("THIS_OR_THAT"), new("あれかこれ"));
    public sealed class UnrestSite() : EventModel(new("UNREST_SITE"), new("不穏"));
    public sealed class BattlewornDummy() : EventModel(new("BATTLEWORN_DUMMY"), new("ダミー"));
    public sealed class PunchOff() : EventModel(new("PUNCH_OFF"), new("拳"));
}

namespace MegaCrit.Sts2.Core.Models.Relics
{
    public sealed class DaughterOfTheWind : RelicModel
    {
        public override ModelId Id => new("DAUGHTER_OF_THE_WIND");
    }

    public sealed class MrStruggles : RelicModel
    {
        public override ModelId Id => new("MR_STRUGGLES");
    }

    public sealed class BingBong : RelicModel
    {
        public override ModelId Id => new("BING_BONG");
        public override Task AfterCardChangedPiles(CardModel card, PileType oldPile, AbstractModel? clonedBy)
            => throw new InvalidOperationException("Do not invoke BingBong's notification.");
    }

    public sealed class FrozenEgg : RelicModel
    {
        public override bool TryModifyCardRewardOptionsLate(Player player, List<CardCreationResult> cards, CardCreationOptions options)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();

        public override bool TryModifyCardBeingAddedToDeck(CardModel card, out CardModel? replacement)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }
}

namespace MegaCrit.Sts2.Core.Entities.Cards
{
    public static class CardLocalization
    {
        public static LocString ToLocString(this CardType type) => new(type.ToString());
        public static LocString ToLocString(this CardRarity rarity) => new(rarity.ToString());
    }
}

namespace MegaCrit.Sts2.Core.Entities.Potions
{
    public enum PotionRarity { Common, Uncommon, Rare, Event, Token }
}

namespace MegaCrit.Sts2.Core.Models
{
    public class PotionModel(string id, PotionRarity rarity) : AbstractModel
    {
        public override ModelId Id { get; } = new(id);
        public Player? Owner { get; set; }
        public bool HasBeenRemovedFromState { get; set; }
        public PotionRarity Rarity { get; } = rarity;
        public LocString Title { get; } = new(id);
    }

    public sealed class UnlockState
    {
        public IReadOnlyList<CardPoolModel> CharacterCardPools { get; set; } = [];
    }

    public class CardPoolModel
    {
        public CardModel[] Cards { get; init; } = [];
        public string EnergyColorName { get; init; } = "ironclad";
        public virtual IEnumerable<CardModel> GetUnlockedCards(UnlockState unlocks, int constraint) => Cards;
    }
}

namespace MegaCrit.Sts2.Core.Models.CardPools
{
    public sealed class ColorlessCardPool : CardPoolModel
    {
        public override IEnumerable<CardModel> GetUnlockedCards(UnlockState unlocks, int constraint) =>
            [new("COLORLESS_1", CardType.Attack), new("COLORLESS_2", CardType.Skill), new("COLORLESS_3", CardType.Power)];
    }
    public sealed class CurseCardPool : CardPoolModel
    {
        public override IEnumerable<CardModel> GetUnlockedCards(UnlockState unlocks, int constraint) =>
            [new("DOUBT", CardType.Curse), new("BANE", CardType.Curse) { CanBeGeneratedByModifiers = false }];
    }
}

namespace MegaCrit.Sts2.Core.Factories
{
    public static class CardFactory
    {
        public static IEnumerable<CardModel> GetDefaultTransformationOptions(CardModel original, bool isInCombat)
        {
            if (isInCombat) throw new InvalidOperationException("Expected the out-of-combat filter.");
            return original.TransformationOptions ?? [new("TRANSFORMED", CardType.Attack)];
        }
    }
}

namespace MegaCrit.Sts2.Core.Runs
{
    [Flags]
    public enum CardCreationFlags { NoUpgradeRoll = 1, NoCardPoolModifications = 2, NoRarityModification = 4, IsCardReward = 8, NoModifyHooks = 16, IsFromCombat = 32 }
    public enum CardCreationSource { Other }
    public enum CardRarityOddsType { Uniform, RegularEncounter }

    public sealed record CardCreationOptions(CardPoolModel[] Pools, CardCreationSource Source, CardRarityOddsType RarityOdds,
        Func<CardModel, bool>? Filter = null)
    {
        public CardCreationFlags Flags { get; init; }
        public CardCreationOptions WithFlags(CardCreationFlags flags) => this with { Flags = Flags | flags };
        public IEnumerable<CardModel> GetPossibleCards(Player player) => Pools
            .SelectMany(pool => pool.GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint))
            .Where(card => Filter == null || Filter(card));
        public static CardCreationOptions ForNonCombatWithDefaultOdds(CardPoolModel[] pools, Func<CardModel, bool>? filter = null)
            => new(pools, CardCreationSource.Other, CardRarityOddsType.RegularEncounter, filter) { Flags = CardCreationFlags.NoUpgradeRoll };
        public static CardCreationOptions ForNonCombatWithUniformOdds(CardPoolModel[] pools, Func<CardModel, bool>? filter = null)
            => new(pools, CardCreationSource.Other, CardRarityOddsType.Uniform, filter) { Flags = CardCreationFlags.NoUpgradeRoll };
    }
}

namespace MegaCrit.Sts2.Core.Odds
{
    public static class CardRarityOdds
    {
        public const float RegularRareOdds = 0.03f;
        public const float regularUncommonOdds = 0.37f;
    }
}

namespace MegaCrit.Sts2.Core.Entities.Ascension
{
    public enum AscensionLevel { Scarcity }
}

namespace MegaCrit.Sts2.Core.Helpers
{
    public static class AscensionHelper
    {
        public static decimal GetValueIfAscension(MegaCrit.Sts2.Core.Entities.Ascension.AscensionLevel level,
            decimal ascension, decimal baseline) => baseline;
    }
}
