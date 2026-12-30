using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace MegaCrit.Sts2.Core.Entities.Cards
{
    public enum CardType { Attack, Skill, Power, Curse, Quest, Status }
    public enum CardRarity { Basic, Common, Uncommon, Rare, Ancient }
    public sealed record CardEnergyCost(int Canonical, bool CostsX);
    public enum CardTag { Strike, Defend }
    public enum PileType { Deck, Hand }
}

namespace MegaCrit.Sts2.Core.Entities.Players
{
    public sealed record Player(CardPile? Deck)
    {
        public CharacterModel Character { get; } = new();
        public int Gold { get; set; } = 120;
        public int HitPoints { get; set; } = 45;
        public MegaCrit.Sts2.Core.Runs.RunState RunState { get; set; } = null!;
        public ulong NetId { get; init; } = 1;
        public bool IsActiveForHooks { get; set; } = true;
        public CreatureState Creature { get; } = new();
        public UnlockState UnlockState { get; } = new();
        public IReadOnlyList<RelicModel> Relics { get; set; } = [];
        public IReadOnlyList<PotionModel?> PotionSlots { get; set; } = [];
        public IEnumerable<PotionModel> Potions => PotionSlots.OfType<PotionModel>();
        public List<string> RelicBag { get; } = ["sentinel", "second"];
        public List<string> RewardQueue { get; } = [];
    }
    public sealed class CreatureState
    {
        public int MaxHp { get; set; } = 80;
        public object? CombatState { get; set; }
    }
    public sealed record CardPile(IReadOnlyList<CardModel> Cards);
}

namespace MegaCrit.Sts2.Core.Models
{
    public sealed record ModelId(string Entry);
    public abstract class AbstractModel
    {
        public virtual ModelId Id => new(GetType().Name);
        public virtual CardCreationOptions ModifyCardRewardCreationOptions(Player player, CardCreationOptions options) => options;
        public virtual CardCreationOptions ModifyCardRewardCreationOptionsLate(Player player, CardCreationOptions options) => options;
        public virtual decimal ModifyCardRewardUpgradeOdds(Player player, CardModel card, decimal odds) => odds;
        public virtual bool TryModifyCardRewardOptions(Player player, List<CardCreationResult> cards, CardCreationOptions options) => false;
        public virtual bool TryModifyCardRewardOptionsLate(Player player, List<CardCreationResult> cards, CardCreationOptions options) => false;
        public virtual Task AfterModifyingCardRewardOptions() => Task.CompletedTask;
        public virtual bool TryModifyCardRewardAlternatives(Player player, CardReward reward, List<CardRewardAlternative> alternatives) => false;
        public virtual bool TryModifyRewards(Player player, List<Reward> rewards, AbstractRoom? room) => false;
        public virtual bool TryModifyRewardsLate(Player player, List<Reward> rewards, AbstractRoom? room) => false;
        public virtual Task AfterModifyingRewards() => Task.CompletedTask;
        public virtual bool ShouldAllowSelectingMoreCardRewards(Player player, CardReward reward) => false;
        public virtual bool ShouldAddToDeck(CardModel card) => true;
        public virtual Task AfterAddToDeckPrevented(CardModel card) => Task.CompletedTask;
        public virtual Task AfterPotionDiscarded(PotionModel potion) => Task.CompletedTask;
        public virtual bool TryModifyCardBeingAddedToDeck(CardModel card, out CardModel? replacement)
        {
            replacement = null;
            return false;
        }
        public virtual bool TryModifyCardBeingAddedToDeckLate(CardModel card, out CardModel? replacement)
        {
            replacement = null;
            return false;
        }
        public virtual Task AfterCardChangedPiles(CardModel card, PileType oldPile, AbstractModel? clonedBy) => Task.CompletedTask;
        public virtual Task AfterCardChangedPilesLate(CardModel card, PileType oldPile, AbstractModel? clonedBy) => Task.CompletedTask;
    }
    public abstract class RelicModel : AbstractModel
    {
        public bool IsMelted { get; set; }
        public bool HasBeenRemovedFromState { get; set; }
        public virtual MegaCrit.Sts2.Core.Localization.LocString Title => new("relics", Id.Entry + ".title");
        public string DynamicDescription => "";
        public bool IsTradable { get; set; } = true;
        public Player? Owner { get; set; }
        private RelicModel? _template;
        private MegaCrit.Sts2.Core.Localization.DynamicVars.DynamicVarSet? _dynamicVars;
        public RelicModel? Template
        {
            get => _template;
            init
            {
                _template = value;
                if (value != null) _dynamicVars = new(CanonicalVars);
            }
        }
        public MegaCrit.Sts2.Core.Localization.DynamicVars.DynamicVarSet? InitializedVars => _dynamicVars;
        public bool IsMutable => Template != null;
        public bool IsCanonical => !IsMutable;
        public RelicModel CanonicalInstance => Template ?? this;
        public virtual string Rarity => "Event";
        public IEnumerable<MegaCrit.Sts2.Core.HoverTips.IHoverTip> HoverTipsExcludingRelic => [];
        protected virtual IEnumerable<MegaCrit.Sts2.Core.Localization.DynamicVars.DynamicVar> CanonicalVars => [];
    }
    public class CardModel(string id, CardType type) : AbstractModel
    {
        public override ModelId Id { get; } = new(id);
        public CardType Type { get; } = type;
        public CardTag[] CanonicalTags { get; init; } = [];
        public bool IsBasic { get; init; }
        private int _level;
        private CardTag[]? _tags;
        public bool TagsInitialized => _tags != null;
        public int UpgradeLevel { get => _level; init => _level = value; }
        public int MaxUpgradeLevel { get; init; } = 1;
        public bool IsUpgradable => _level < MaxUpgradeLevel;
        public bool IsUpgraded => _level > 0;
        public int CurrentUpgradeLevel => _level;
        public CardRarity BaseRarity { get; init; } = CardRarity.Common;
        public bool AllowedInRun { get; init; } = true;
        public bool IsAllowedInRun(MegaCrit.Sts2.Core.Runs.RunState run) => AllowedInRun;
        public CardEnergyCost EnergyCost => new(CanonicalCost, CostsX);
        public int CanonicalCost { get; init; } = 1;
        public bool CanBeGeneratedByModifiers { get; init; } = true;
        public CardModel[]? TransformationOptions { get; set; }
        public bool FinalDisplayDiffers { get; init; }
        private bool _finalized = true;
        public CardRarity Rarity => IsBasic ? CardRarity.Basic : BaseRarity;
        public Player? Owner { get; set; }
        public CardPile? Pile { get; set; }
        public bool HasBeenRemovedFromState { get; set; }
        public string Title => Id.Entry;
        public string? StarCost { get; init; }
        public bool IsMutable => true;
        public bool FailClone { get; set; }
        public bool FailUpgradedDescription { get; set; }
        public bool FailFinalUpgradeDescription { get; init; }
        public bool FailUpgradedCost { get; set; }
        public bool FailRemovalRead { get; set; }
        public int[] Clones { get; } = [0];
        public int[] Upgrades { get; } = [0];
        public CardModel ToMutable()
        {
            Clones[0]++;
            return FailClone ? throw new InvalidOperationException("cannot clone") : (CardModel)MemberwiseClone();
        }
        public void UpgradeInternal(bool silent)
        {
            if (!silent) throw new InvalidOperationException("preview must be silent");
            Upgrades[0]++;
            _level++;
            _finalized = false;
        }
        public void FinalizeUpgradeInternal() => _finalized = true;
        public void DowngradeInternal(int count)
        {
            _level -= count;
            _finalized = true;
        }
        public IEnumerable<MegaCrit.Sts2.Core.HoverTips.IHoverTip> HoverTips { get; init; } = [];
        public string Description => "Card description";
        public string ReadCost() => FailUpgradedCost ? throw new InvalidOperationException("cannot read cost") : "1";
        public string GetDescriptionForPile(PileType pile) => (FailUpgradedDescription && !_finalized) ||
            (FailFinalUpgradeDescription && _finalized && IsUpgraded)
            ? throw new FormatException("Cannot format upgraded description")
            : $"Next level {_level}" + (FinalDisplayDiffers ? (_finalized ? " (final)" : " (preview)") : "");
        public bool Eternal { get; init; }
        public bool Unplayable { get; init; }
        public bool GainsBlock { get; init; }
        public bool CostsX { get; init; }
        public bool LocalExhaust { get; init; }
        public bool ExternalExhaust { get; init; }
        public int? FloorAddedToDeck { get; set; }
        public EnchantmentModel? Attached { get; set; }
        public object? CombatState => null;
        public bool FailDisplayRefresh { get; init; }
        public bool FailEnchantmentRead { get; set; }
        public bool FailTagsRead { get; set; }
        public int EnchantmentReadFailuresRemaining { get; set; }

        public IEnumerable<CardTag> Tags => FailTagsRead
            ? throw new InvalidOperationException("Tags read failed.") : _tags ??= CanonicalTags;
        public EnchantmentModel? Enchantment
        {
            get
            {
                if (FailEnchantmentRead)
                    throw new InvalidOperationException("Enchantment read failed.");
                if (EnchantmentReadFailuresRemaining > 0)
                {
                    EnchantmentReadFailuresRemaining--;
                    throw new InvalidOperationException("Enchantment read failed once.");
                }
                return Attached;
            }
        }
        public bool IsBasicStrikeOrDefend => IsBasic && Tags.Any(tag => tag is CardTag.Strike or CardTag.Defend);
        public bool IsRemovable => FailRemovalRead
            ? throw new InvalidOperationException("Removal read failed.") : !Eternal;
        public bool IsTransformable => IsRemovable;
    }

    public class EnchantmentModel(string id) : AbstractModel
    {
        public override ModelId Id { get; } = new(id);
        public bool HasCard => Card != null;
        public CardModel? Card { get; set; }
        public int Calls { get; private set; }
        public int Amount { get; set; }
        public string Status { get; set; } = "Active";

        // This double only represents the game predicate on cards in a deck.
        public bool CanEnchant(CardModel card)
        {
            Calls++;
            return card.Type is not (CardType.Curse or CardType.Quest or CardType.Status)
                && CanEnchantCardType(card.Type) && !card.Unplayable && card.Enchantment is null
                && AcceptsCard(card);
        }

        protected virtual bool CanEnchantCardType(CardType type) => true;
        protected virtual bool AcceptsCard(CardModel card) => true;
    }

    public static class ModelDb
    {
        public static bool FailLookup { get; set; }
        public static CardModel? CardOverride { get; set; }
        public static ModelId GetId(Type type) => ((CardModel)Activator.CreateInstance(type)!).Id;
        public static T GetById<T>(ModelId id) where T : CardModel => FailLookup
            ? throw new InvalidOperationException("Card lookup failed.")
            : (T)(CardOverride ?? id.Entry switch
            {
                "DOUBT" => new Cards.Doubt(),
                "SHAME" => new Cards.Shame(),
                _ => throw new InvalidOperationException("Card lookup failed.")
            });
        public static T CardPool<T>() where T : CardPoolModel, new() => new();
        public static T Relic<T>() where T : RelicModel, new() => RelicTemplate<T>.Model;
        public static T Enchantment<T>() where T : EnchantmentModel, new()
            => FailLookup ? throw new InvalidOperationException("Enchantment lookup failed.") : Canonical<T>.Model;

        private static class Canonical<T> where T : EnchantmentModel, new()
        {
            public static readonly T Model = new();
        }
        private static class RelicTemplate<T> where T : RelicModel, new()
        {
            public static readonly T Model = new();
        }
    }
}

namespace MegaCrit.Sts2.Core.Models.Cards
{
    public sealed class Doubt() : CardModel("DOUBT", MegaCrit.Sts2.Core.Entities.Cards.CardType.Curse);
    public sealed class Shame : CardModel
    {
        public Shame() : base("SHAME", MegaCrit.Sts2.Core.Entities.Cards.CardType.Curse) => MaxUpgradeLevel = 0;
    }

    // 恒久札の行が読む札ごとの値（この契約では作らない）。
    public sealed class MadScience() : CardModel("MAD_SCIENCE", MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack)
    {
        public string TinkerTimeRider { get; init; } = "None";
    }
    public sealed class Guilty() : CardModel("GUILTY", MegaCrit.Sts2.Core.Entities.Cards.CardType.Curse)
    {
        public sealed class Var { public decimal BaseValue; }
        public Dictionary<string, Var> DynamicVars { get; } = new() { ["Combats"] = new() };
    }
}
namespace MegaCrit.Sts2.Core.Models.Enchantments
{
    public sealed class Sharp() : EnchantmentModel("SHARP")
    {
        protected override bool CanEnchantCardType(CardType type) => type == CardType.Attack;
    }
    public sealed class Nimble() : EnchantmentModel("NIMBLE")
    {
        protected override bool AcceptsCard(CardModel card) => card.GainsBlock;
    }
    public sealed class Swift() : EnchantmentModel("SWIFT");
    public sealed class Vigorous() : EnchantmentModel("VIGOROUS")
    {
        protected override bool CanEnchantCardType(CardType type) => type == CardType.Attack;
    }
    public sealed class Corrupted() : EnchantmentModel("CORRUPTED")
    {
        protected override bool CanEnchantCardType(CardType type) => type == CardType.Attack;
    }
    public sealed class Sown() : EnchantmentModel("SOWN");
    public sealed class Slither() : EnchantmentModel("SLITHER")
    {
        protected override bool AcceptsCard(CardModel card) => !card.CostsX;
    }
    public sealed class Spiral() : EnchantmentModel("SPIRAL")
    {
        protected override bool AcceptsCard(CardModel card) => card.IsBasicStrikeOrDefend;
    }
    public sealed class Steady() : EnchantmentModel("STEADY");
    public sealed class PerfectFit() : EnchantmentModel("PERFECT_FIT");
    public sealed class SoulsPower() : EnchantmentModel("SOULS_POWER")
    {
        protected override bool AcceptsCard(CardModel card) => card.LocalExhaust;
    }
    public sealed class Imbued() : EnchantmentModel("IMBUED")
    {
        protected override bool CanEnchantCardType(CardType type) => type == CardType.Skill;
    }
}

namespace MegaCrit.Sts2.Core.Models.Relics
{
    public sealed class BeautifulBracelet : RelicModel;
    public sealed class ElectricShrymp : RelicModel;
    public sealed class NeowsTalisman : RelicModel;
    public sealed class LeafyPoultice : RelicModel;
    public sealed class Astrolabe : RelicModel;
    public sealed class PandorasBox : RelicModel;
    public sealed class PaelsTooth : RelicModel;
    public sealed class EmptyCage : RelicModel;
    public sealed class PreservedFog : RelicModel;
    public sealed class PreciseScissors : RelicModel;
    public sealed class PrecariousShears : RelicModel;
    public sealed class OtherRelic : RelicModel;
    public sealed class OrobasTipRelic(string id) : RelicModel
    {
        public override ModelId Id { get; } = new(id);
    }
}

namespace STS2_MCP
{
    public static partial class McpMod
    {
        private static Dictionary<string, object?> BuildGameStateCore() => throw new NotSupportedException();
        private static Dictionary<string, object?> BuildMultiplayerGameStateCore() => throw new NotSupportedException();

        // The generated file also contains entries for unrelated sections.
        internal sealed record StateAllowlistEntry(string Section, string Model, string DeclaringType, string Member,
            StateMemberKind Kind, string Key, StateValueConverter Converter, StateMarkdown Markdown, string Note);
        internal enum StateMemberKind { Field, AutoProperty, DataField }
        internal enum StateMarkdown { Always, Never, NonDefault, DiffersFromAmount }
        internal enum StateValueConverter
        {
            Bool, Int, NullableInt, Decimal, EnumName, CardUid, CardModelId, CardPlayCardUid, CreatureCombatId,
            CreatureCombatIds, KeywordNames, PowerRefs, SerializableCards, ModifierIds
        }
    }
}
