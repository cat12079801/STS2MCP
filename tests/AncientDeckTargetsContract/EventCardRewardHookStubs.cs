using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace MegaCrit.Sts2.Core.Entities.CardRewardAlternatives
{
    public sealed class CardRewardAlternative;
}

namespace MegaCrit.Sts2.Core.Entities.Cards
{
    public sealed class CardCreationResult;
}

namespace MegaCrit.Sts2.Core.Rewards
{
    public abstract class Reward;
    public sealed class CardReward : Reward;
}

namespace MegaCrit.Sts2.Core.Combat
{
    public sealed class CombatManager
    {
        public static CombatManager Instance { get; } = new();
        public bool IsInProgress { get; set; }
    }
}

namespace STS2_MCP
{
    internal static class EventCardRewardHookProbe
    {
        public static int Calls { get; private set; }
        public static Exception Executed()
        {
            Calls++;
            return new InvalidOperationException("Do not invoke reward hooks during observation.");
        }
    }
}

namespace MegaCrit.Sts2.Core.Models.Cards
{
    public sealed class SpoilsMap() : CardModel("SPOILS_MAP", CardType.Quest)
    {
        public override Task AfterCardChangedPiles(CardModel card, PileType oldPile, AbstractModel? clonedBy)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class SovereignBlade() : CardModel("SOVEREIGN_BLADE", CardType.Attack)
    {
        public override Task AfterCardChangedPiles(CardModel card, PileType oldPile, AbstractModel? clonedBy)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }
}

namespace MegaCrit.Sts2.Core.Models.Relics
{
    public sealed class AmethystAubergine : RelicModel
    {
        public override ModelId Id => new("AMETHYST_AUBERGINE");
        public override bool TryModifyRewards(Player player, List<Reward> rewards, AbstractRoom? room)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
        public override Task AfterModifyingRewards()
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class LavaRock : RelicModel
    {
        public override ModelId Id => new("LAVA_ROCK");
        public override bool TryModifyRewards(Player player, List<Reward> rewards, AbstractRoom? room)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class PrayerWheel : RelicModel
    {
        public override ModelId Id => new("PRAYER_WHEEL");
        public override bool TryModifyRewards(Player player, List<Reward> rewards, AbstractRoom? room)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class WhiteStar : RelicModel
    {
        public override ModelId Id => new("WHITE_STAR");
        public override bool TryModifyRewards(Player player, List<Reward> rewards, AbstractRoom? room)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class BlackStar : RelicModel
    {
        public override ModelId Id => new("BLACK_STAR");
        public override bool TryModifyRewards(Player player, List<Reward> rewards, AbstractRoom? room)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed partial class WongosMysteryTicket
    {
        public override bool TryModifyRewards(Player player, List<Reward> rewards, AbstractRoom? room)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
        public override Task AfterModifyingRewards()
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class LastingCandy : RelicModel
    {
        public override ModelId Id => new("LASTING_CANDY");
        public override bool TryModifyCardRewardOptions(Player player, List<CardCreationResult> cards, CardCreationOptions options)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class PaelsWing : RelicModel
    {
        public override ModelId Id => new("PAELS_WING");
        public override bool TryModifyCardRewardAlternatives(Player player, CardReward reward, List<CardRewardAlternative> alternatives)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class Driftwood : RelicModel
    {
        public override ModelId Id => new("DRIFTWOOD");
        public override bool TryModifyRewardsLate(Player player, List<Reward> rewards, AbstractRoom? room)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class PrismaticGem : RelicModel
    {
        public override ModelId Id => new("PRISMATIC_GEM");
        public override CardCreationOptions ModifyCardRewardCreationOptions(Player player, CardCreationOptions options)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class DingyRug : RelicModel
    {
        public override ModelId Id => new("DINGY_RUG");
        public override CardCreationOptions ModifyCardRewardCreationOptions(Player player, CardCreationOptions options)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class LavaLamp : RelicModel
    {
        public override ModelId Id => new("LAVA_LAMP");
        public override bool TryModifyCardRewardOptionsLate(Player player, List<CardCreationResult> cards, CardCreationOptions options)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class BeltBuckle : RelicModel
    {
        public override ModelId Id => new("BELT_BUCKLE");
        public override Task AfterPotionDiscarded(PotionModel potion)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class SilkenTress : RelicModel
    {
        public override ModelId Id => new("SILKEN_TRESS");
        public override bool TryModifyCardRewardOptionsLate(Player player, List<CardCreationResult> cards, CardCreationOptions options)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
        public override Task AfterModifyingCardRewardOptions()
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class SilverCrucible : RelicModel
    {
        public override ModelId Id => new("SILVER_CRUCIBLE");
        public override bool TryModifyCardRewardOptionsLate(Player player, List<CardCreationResult> cards, CardCreationOptions options)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
        public override Task AfterModifyingCardRewardOptions()
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class MoltenEgg : RelicModel
    {
        public override ModelId Id => new("MOLTEN_EGG");
        public override bool TryModifyCardRewardOptionsLate(Player player, List<CardCreationResult> cards, CardCreationOptions options)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
        public override bool TryModifyCardBeingAddedToDeck(CardModel card, out CardModel? replacement)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class ToxicEgg : RelicModel
    {
        public override ModelId Id => new("TOXIC_EGG");
        public override bool TryModifyCardRewardOptionsLate(Player player, List<CardCreationResult> cards, CardCreationOptions options)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
        public override bool TryModifyCardBeingAddedToDeck(CardModel card, out CardModel? replacement)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class BookOfFiveRings : RelicModel
    {
        public override ModelId Id => new("BOOK_OF_FIVE_RINGS");
        public override Task AfterCardChangedPiles(CardModel card, PileType oldPile, AbstractModel? clonedBy)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class LuckyFysh : RelicModel
    {
        public override ModelId Id => new("LUCKY_FYSH");
        public override Task AfterCardChangedPiles(CardModel card, PileType oldPile, AbstractModel? clonedBy)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class DarkstonePeriapt : RelicModel
    {
        public override ModelId Id => new("DARKSTONE_PERIAPT");
        public override Task AfterCardChangedPiles(CardModel card, PileType oldPile, AbstractModel? clonedBy)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed partial class FresnelLens
    {
        public override bool TryModifyCardRewardOptionsLate(Player player, List<CardCreationResult> cards, CardCreationOptions options)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
        public override bool TryModifyCardBeingAddedToDeck(CardModel card, out CardModel? replacement)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class Glitter : RelicModel
    {
        public override ModelId Id => new("GLITTER");
        public override bool TryModifyCardRewardOptionsLate(Player player, List<CardCreationResult> cards, CardCreationOptions options)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }

    public sealed class WingCharm : RelicModel
    {
        public override ModelId Id => new("WING_CHARM");
        public override bool TryModifyCardRewardOptionsLate(Player player, List<CardCreationResult> cards, CardCreationOptions options)
            => throw STS2_MCP.EventCardRewardHookProbe.Executed();
    }
}
