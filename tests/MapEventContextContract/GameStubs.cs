using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;

internal static class ForbiddenGameRead
{
    internal static int Count { get; private set; }

    internal static object Read()
    {
        Count++;
        throw new InvalidOperationException("private game state or effect");
    }
}

namespace MegaCrit.Sts2.Core.Entities.Cards
{
    public enum CardTag { Strike, Defend }
    public enum CardType { None, Attack, Skill, Power, Status, Curse, Quest }
    public enum CardRarity { None, Basic, Common }
    public enum CardKeyword { Eternal, Unplayable, Exhaust }
    public enum PileType { Deck, Draw }

    public sealed class CardPile(PileType type)
    {
        public PileType Type { get; } = type;
        public List<CardModel> Cards { get; } = [];
    }
}

namespace MegaCrit.Sts2.Core.Models
{
    public record ModelId(string Category, string Entry);
    public sealed record ActModel(ModelId Id)
    {
        public object RoomSet => ForbiddenGameRead.Read();
        public object NextEvent => ForbiddenGameRead.Read();
    }

    public class CardPoolModel
    {
        public object AllCards => ForbiddenGameRead.Read();
    }

    public class CardModel(string id)
    {
        private HashSet<CardKeyword>? _keywords;
        private CardTag[]? _tags;

        public ModelId Id { get; } = new("CARD", id);
        public Player? Owner { get; set; }
        public CardPile? OtherPile { get; set; }
        public CardPile? Pile => OtherPile ?? (Owner == null ? null : Owner.Deck.Cards.Contains(this) ? Owner.Deck
            : (CardPile)ForbiddenGameRead.Read());
        public object? CombatState { get; set; }
        public CardType Type { get; set; } = CardType.Attack;
        public CardRarity Rarity { get; set; } = CardRarity.Basic;
        public CardTag[] CanonicalTags { get; init; } = [];
        public CardKeyword[] CanonicalKeywords { get; init; } = [];
        public CardKeyword[] GlobalKeywords { get; init; } = [];
        public bool TagsThrow { get; init; }
        public bool CachesPristine => _keywords == null && _tags == null;
        public EnchantmentModel? Enchantment { get; init; }

        public IEnumerable<CardTag> Tags => TagsThrow ? throw new InvalidOperationException("tag detail") : _tags ??= CanonicalTags;
        public IReadOnlySet<CardKeyword> LocalKeywords => _keywords ??= CanonicalKeywords.ToHashSet();
        public IEnumerable<CardKeyword> Keywords => CombatState == null ? LocalKeywords
            : (IEnumerable<CardKeyword>)ForbiddenGameRead.Read();
        public bool IsRemovable => !Keywords.Contains(CardKeyword.Eternal);
    }

    public class EnchantmentModel
    {
        public virtual bool CanEnchant(CardModel card) =>
            card.Type is CardType.Attack or CardType.Skill or CardType.Power
            && (card.Pile?.Type != PileType.Deck || !card.Keywords.Contains(CardKeyword.Unplayable))
            && card.Enchantment == null;

        public object OnEnchant() => ForbiddenGameRead.Read();
    }

    public sealed class RelicModel
    {
        public Player? Owner { get; init; }
        public bool AddsPet { get; init; }
        public bool Tradable { get; init; }
        public bool TradableThrows { get; init; }
        public bool IsTradable => TradableThrows ? throw new InvalidOperationException("relic detail") : Tradable;
    }

    public sealed class UnlockState
    {
        public IEnumerable<CardPoolModel> CharacterCardPools { get; set; } = [];
        public Dictionary<Type, bool> Epochs { get; } = [];
        public Type? FailingEpoch { get; set; }
        public bool IsEpochRevealed<T>() => typeof(T) == FailingEpoch
            ? throw new InvalidOperationException("unlock detail") : Epochs.GetValueOrDefault(typeof(T));
    }

    public static class ModelDb
    {
        public static T Enchantment<T>() where T : EnchantmentModel => (T)EnchantmentsByType[typeof(T)];

        private static readonly Dictionary<Type, EnchantmentModel> EnchantmentsByType = new()
        {
            [typeof(Enchantments.Spiral)] = new Enchantments.Spiral(),
            [typeof(Enchantments.PerfectFit)] = new Enchantments.PerfectFit(),
            [typeof(Enchantments.SoulsPower)] = new Enchantments.SoulsPower()
        };
    }
}

namespace MegaCrit.Sts2.Core.Models.CardPools
{
    public sealed class FoolCardPool : CardPoolModel;
}

namespace MegaCrit.Sts2.Core.Models.Enchantments
{
    public sealed class Spiral : EnchantmentModel
    {
        public override bool CanEnchant(CardModel card) => base.CanEnchant(card) && card.Rarity == CardRarity.Basic
            && (card.Tags.Contains(CardTag.Strike) || card.Tags.Contains(CardTag.Defend));
    }

    public sealed class PerfectFit : EnchantmentModel;

    public sealed class SoulsPower : EnchantmentModel
    {
        public override bool CanEnchant(CardModel card) => base.CanEnchant(card) && card.LocalKeywords.Contains(CardKeyword.Exhaust);
    }
}

namespace MegaCrit.Sts2.Core.Entities.Players
{
    public sealed class ByrdonisEgg() : CardModel("BYRDONIS_EGG");

    public sealed class Player
    {
        public ulong NetId { get; init; } = 1;
        public RunState? RunState { get; set; }
        public bool IsActiveForHooks { get; set; } = true;
        public CardPile Deck { get; } = new(PileType.Deck);
        public UnlockState UnlockState { get; } = new();
        public List<RelicModel> Relics { get; } = [];
        public bool HasEventPet() => Relics.Any(relic => relic.AddsPet) || Deck.Cards.Any(card => card is ByrdonisEgg);
        public object RelicGrabBag => ForbiddenGameRead.Read();
    }
}

namespace MegaCrit.Sts2.Core.Runs
{
    public enum GameMode { Standard, Blitz, Daily }

    public sealed class RunState
    {
        public GameMode GameMode { get; set; }
        public bool IsCustomGame { get; set; }
        public List<Player> Players { get; } = [];
        public ActModel Act { get; set; } = new(new("ACT", "UNDERDOCKS"));
        public UnlockState UnlockState { get; } = new();
        public IEnumerable<ModelId> VisitedEventIds { get; set; } = [];
        public Player? GetPlayer(ulong id) => Players.Find(player => player.NetId == id);
        public object Rng => ForbiddenGameRead.Read();
        public object SharedRelicGrabBag => ForbiddenGameRead.Read();
        public object IterateHookListeners() => ForbiddenGameRead.Read();
    }

    public sealed class RunManager
    {
        public static RunManager Instance { get; } = new();
        public NetSession? NetService { get; set; }
        public bool IsChangingRooms { get; set; }
        public RunState? Run { get; set; }
        public RunState? DebugOnlyGetState() => Run;
    }
}

namespace MegaCrit.Sts2.Core.Context
{
    public static class LocalContext
    {
        public static ulong? NetId { get; set; }
        public static Player? GetMe(RunState run) => NetId is ulong id
            ? run.GetPlayer(id) ?? throw new InvalidOperationException("missing local player")
            : null;
    }
}

namespace MegaCrit.Sts2.Core.Multiplayer.Game
{
    public enum NetGameType { Singleplayer, Host, Client, Replay }
    public sealed record NetSession(NetGameType Type);
}

namespace MegaCrit.Sts2.Core.Timeline.Epochs
{
    public sealed class Event1Epoch;
    public sealed class Event2Epoch;
    public sealed class Event3Epoch;
}
