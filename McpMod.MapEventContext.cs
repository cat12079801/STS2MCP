using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Timeline.Epochs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void AttachMapEventContext(Dictionary<string, object?> state, RunState run, Player? player)
    {
        if (state.GetValueOrDefault("state_type") is not "map" || state.GetValueOrDefault("is_resolving") is not false
            || state.ContainsKey("battle") || state.GetValueOrDefault("map") is not Dictionary<string, object?> map
            || map.GetValueOrDefault("travel_enabled") is not true
            || map.GetValueOrDefault("next_options") is not List<Dictionary<string, object?>> { Count: > 0 })
            return;

        string? unavailable = null;
        try
        {
            var manager = RunManager.Instance;
            var mode = run.GameMode;
            if (manager.IsChangingRooms || run.IsCustomGame || run.Players.Count > 1
                || (Enum.IsDefined(mode) && mode != GameMode.Standard))
                return;

            var session = manager.NetService?.Type;
            if (session is { } type && Enum.IsDefined(type) && type != NetGameType.Singleplayer)
                return;

            if (!Enum.IsDefined(mode))
                unavailable = "game_mode_unreadable";
            else if (session != NetGameType.Singleplayer)
                unavailable = "session_unavailable";
            else if (!ReferenceEquals(manager.DebugOnlyGetState(), run))
                unavailable = "run_mismatch";
            else if (player == null || run.Players.Count != 1 || !ReferenceEquals(run.Players[0], player)
                || !ReferenceEquals(ReadLocalRunPlayer(run), player))
                unavailable = "local_player_mismatch";
            else if (!player.IsActiveForHooks)
                return;
        }
        catch (Exception) { unavailable = "run_scope_unreadable"; }

        map[MapEventContextKey] = ReadMapEventContext(run, player,
            state.GetValueOrDefault("player") as Dictionary<string, object?>, unavailable);
    }

    private static Dictionary<string, object?> ReadMapEventContext(RunState run, Player? player,
        Dictionary<string, object?>? playerState, string? scopeUnavailable)
    {
        var reasons = new Dictionary<string, string>();
        var epochs = new Dictionary<string, object?>();
        var deck = new Dictionary<string, object?>();
        var context = new Dictionary<string, object?>
        {
            ["epochs"] = epochs,
            ["deck"] = deck,
            ["unavailable_reasons"] = reasons
        };

        void Read(Dictionary<string, object?> section, string key, string path, Func<object?> read,
            string? unavailable = null)
        {
            if (unavailable == null)
            {
                try
                {
                    section[key] = read();
                    return;
                }
                catch (Exception) { unavailable = "read_failed"; }
            }
            section[key] = null;
            reasons[path] = unavailable;
        }

        void ReadContext(string key, Func<object?> read, string? unavailable = null)
            => Read(context, key, key, read, scopeUnavailable ?? unavailable);
        void ReadEpoch(string key, Func<bool> read)
            => Read(epochs, key, $"epochs.{key}", () => read(), scopeUnavailable);

        ReadContext("region_id", () => ReadMapEventRegion(run));
        ReadContext("visited_event_ids", () => ReadVisitedEventIds(run));
        ReadEpoch("EVENT1_EPOCH", () => run.UnlockState.IsEpochRevealed<Event1Epoch>());
        ReadEpoch("EVENT2_EPOCH", () => run.UnlockState.IsEpochRevealed<Event2Epoch>());
        ReadEpoch("EVENT3_EPOCH", () => run.UnlockState.IsEpochRevealed<Event3Epoch>());
        ReadContext("non_fool_pool_count", () => player!.UnlockState.CharacterCardPools.Count(pool =>
            (pool ?? throw new InvalidOperationException()) is not FoolCardPool));

        string? relicUnavailable = scopeUnavailable;
        if (relicUnavailable == null)
        {
            try
            {
                var seen = new HashSet<RelicModel>(ReferenceEqualityComparer.Instance);
                foreach (var relic in player!.Relics)
                    if (relic == null || !ReferenceEquals(relic.Owner, player) || !seen.Add(relic))
                        throw new InvalidOperationException();
            }
            catch (Exception) { relicUnavailable = "owned_relics_unverified"; }
        }

        string? deckUnavailable = scopeUnavailable;
        PublishedDeck? published = null;
        if (deckUnavailable == null)
        {
            try
            {
                string path = "player.deck";
                var observed = ReadPublishedDeck(player, playerState, ref path, verifyInstances: true);
                if (player!.Deck.Type != PileType.Deck || observed.Cards.Any(card => card.CombatState != null))
                    throw new InvalidOperationException();
                published = observed;
            }
            catch (Exception) { deckUnavailable = "published_deck_unverified"; }
        }

        ReadContext("has_event_pet", () => player!.HasEventPet(), relicUnavailable ?? deckUnavailable);
        ReadContext("tradable_count", () => player!.Relics.Count(relic => relic.IsTradable), relicUnavailable);

        CardModel[] cards = [];
        if (published != null)
        {
            try
            {
                // Tags and LocalKeywords initialize caches on first read. Use the copy even for IsRemovable.
                cards = published.Cards.Select(card =>
                {
                    var copy = (CardModel)ShallowCloneMethod.Invoke(card, null)!;
                    // CardModel.Pile can fall back to the real owner's lazily initialized Player.Piles.
                    copy.Owner = null!;
                    return copy;
                }).ToArray();
            }
            catch (Exception) { deckUnavailable = "deck_copy_failed"; }
        }

        void ReadDeck(string key, Func<object?> read)
            => Read(deck, key, $"deck.{key}", read, deckUnavailable);

        ReadDeck("removable_count", () => cards.Count(card => card.IsRemovable));
        // CardModel.IsTransformable adds a non-Deck exception to IsRemovable. Deck membership was
        // checked before cloning, so the two counts coincide here even though the copies have no pile.
        deck["transformable_count"] = deck["removable_count"];
        if (reasons.TryGetValue("deck.removable_count", out var removalReason))
            reasons["deck.transformable_count"] = removalReason;
        ReadDeck("removable_basic_count", () => cards.Count(IsRemovableBasic));
        ReadDeck("strike_count", () => cards.Count(card => IsRemovableBasic(card) && card.Tags.Contains(CardTag.Strike)));
        ReadDeck("defend_count", () => cards.Count(card => IsRemovableBasic(card) && card.Tags.Contains(CardTag.Defend)));
        ReadDeck("can_spiral", () => CanEnchant<Spiral>(cards));
        ReadDeck("can_perfect_fit", () => CanEnchant<PerfectFit>(cards));
        ReadDeck("can_souls_power", () => CanEnchant<SoulsPower>(cards));
        return context;

        static bool IsRemovableBasic(CardModel card) => card.IsRemovable && IsBasic(card);
        static bool IsBasic(CardModel card)
        {
            var rarity = card.Rarity;
            if (!Enum.IsDefined(rarity) || rarity == CardRarity.None)
                throw new InvalidOperationException();
            return rarity == CardRarity.Basic;
        }

        static bool CanEnchant<T>(CardModel[] cards) where T : EnchantmentModel
        {
            if (cards.Length == 0)
                return false;
            var enchantment = ModelDb.Enchantment<T>();
            return cards.Count(card =>
            {
                // The base predicate checks Unplayable only on a card in the Deck pile.
                if (card.Keywords.Contains(CardKeyword.Unplayable))
                    return false;
                var type = card.Type;
                if (!Enum.IsDefined(type) || type == CardType.None)
                    throw new InvalidOperationException();
                if (enchantment is Spiral)
                    return IsBasic(card) && enchantment.CanEnchant(card);
                return enchantment.CanEnchant(card);
            }) > 0;
        }
    }

    private static string ReadMapEventRegion(RunState run)
    {
        var id = run.Act.Id;
        if (id.Category != "ACT" || id.Entry is not ("OVERGROWTH" or "UNDERDOCKS" or "HIVE" or "GLORY"))
            throw new InvalidOperationException();
        return id.Entry;
    }

    private static string[] ReadVisitedEventIds(RunState run)
    {
        var ids = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var id in run.VisitedEventIds)
        {
            if (id?.Category != "EVENT" || string.IsNullOrWhiteSpace(id.Entry))
                throw new InvalidOperationException();
            ids.Add(id.Entry);
        }
        return ids.ToArray();
    }

    private static void FormatMapEventContextMarkdown(StringBuilder sb, Dictionary<string, object?> map)
    {
        if (map.GetValueOrDefault(MapEventContextKey) is not Dictionary<string, object?> context)
            return;

        sb.AppendLine($"**Region:** {context.GetValueOrDefault("region_id") as string ?? "Unknown"}");
        string visited = context.GetValueOrDefault("visited_event_ids") is string[] ids
            ? (ids.Length == 0 ? "None" : string.Join(", ", ids)) : "Unknown";
        sb.AppendLine($"**Run event history:** {visited}");
        if (context.GetValueOrDefault("epochs") is Dictionary<string, object?> epochs)
            sb.AppendLine("**Event unlocks:** " + string.Join(", ", epochs.Select(row =>
                $"{row.Key} = {row.Value switch { true => "revealed", false => "locked", _ => "unknown" }}")));
        if (context.GetValueOrDefault("unavailable_reasons") is Dictionary<string, string> { Count: > 0 } reasons)
            sb.AppendLine("**Event context unavailable:** " + string.Join(", ", reasons.Select(row => $"{row.Key} ({row.Value})")));
        sb.AppendLine();
    }
}
