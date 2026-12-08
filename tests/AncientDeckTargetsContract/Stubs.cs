using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace MegaCrit.Sts2.Core.Entities.Cards
{
    public enum CardType { Attack, Skill, Power, Curse, Quest, Status }
    public enum CardRarity { Basic, Common }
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
        public MegaCrit.Sts2.Core.Runs.RunState? RunState { get; set; }
    }
    public sealed record CardPile(IReadOnlyList<CardModel> Cards);
}

namespace MegaCrit.Sts2.Core.Models
{
    public sealed record ModelId(string Entry);
    public abstract class RelicModel
    {
        public string Title => GetType().Name;
        public string DynamicDescription => "";
    }
    public sealed class CardModel(string id, CardType type)
    {
        public ModelId Id { get; } = new(id);
        public CardType Type { get; } = type;
        public CardTag[] CanonicalTags { get; init; } = [];
        public bool IsBasic { get; init; }
        private int _level;
        private CardTag[]? _tags;
        public bool TagsInitialized => _tags != null;
        public int UpgradeLevel { get => _level; init => _level = value; }
        public int MaxUpgradeLevel { get; init; } = 1;
        public bool IsUpgradable => _level < MaxUpgradeLevel;
        public CardRarity Rarity => IsBasic ? CardRarity.Basic : CardRarity.Common;
        public Player? Owner { get; set; }
        public CardPile? Pile { get; set; }
        public string Title => Id.Entry;
        public string? StarCost { get; init; }
        public bool IsMutable => true;
        public bool FailClone { get; set; }
        public bool FailUpgradedDescription { get; set; }
        public bool FailUpgradedCost { get; set; }
        public bool FailRemovalRead { get; set; }
        public int[] Clones { get; } = [0];
        public CardModel ToMutable()
        {
            Clones[0]++;
            return FailClone ? throw new InvalidOperationException("cannot clone") : (CardModel)MemberwiseClone();
        }
        public void UpgradeInternal(bool silent)
        {
            if (!silent) throw new InvalidOperationException("preview must be silent");
            _level++;
        }
        public IEnumerable<object> HoverTips => [];
        public string ReadCost() => FailUpgradedCost ? throw new InvalidOperationException("cannot read cost") : "1";
        public string GetDescriptionForPile(PileType pile) => FailUpgradedDescription
            ? throw new FormatException("Cannot format upgraded description") : $"Next level {_level}";
        public bool Eternal { get; init; }
        public bool Unplayable { get; init; }
        public bool GainsBlock { get; init; }
        public bool CostsX { get; init; }
        public bool LocalExhaust { get; init; }
        public bool ExternalExhaust { get; init; }
        public EnchantmentModel? Attached { get; set; }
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

    public class EnchantmentModel(string id)
    {
        public ModelId Id { get; } = new(id);
        public int Calls { get; private set; }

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
        public static T Enchantment<T>() where T : EnchantmentModel, new()
            => FailLookup ? throw new InvalidOperationException("Enchantment lookup failed.") : Canonical<T>.Model;

        private static class Canonical<T> where T : EnchantmentModel, new()
        {
            public static readonly T Model = new();
        }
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
    public sealed class OtherRelic : RelicModel;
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
