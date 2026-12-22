using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace STS2_MCP;

public static partial class McpMod
{
    // Deck positions survive reloads without depending on hidden draw order.
    // Cards created in combat use OS randomness, independent of the game's RNG.
    private static readonly CardUidRegistry _cardUidRegistry = new(
        () => _headlessCardUidNumbers?.Invoke() ?? RandomNumberGenerator.GetInt32(int.MaxValue));

    private static Func<int>? _headlessCardUidNumbers;

    /// <summary>
    /// Headless checks replay a rebuilt combat against the original, so both must
    /// label generated cards alike. Null returns to the OS randomness of the real game.
    /// Pass nonnegative numbers that advance on every call. The source outlives combats and
    /// headless initialization, so the caller restores null in a finally block.
    /// Use it only to compare combats, never where moves are chosen: with sequential numbers,
    /// tied generated cards in the draw pile are displayed in their hidden draw order.
    /// </summary>
    public static void HeadlessSetCardUidNumbers(Func<int>? next)
    {
        if (!_headlessCombat) throw new InvalidOperationException("Headless combat is not initialized");
        _headlessCardUidNumbers = next;
    }

    /// <summary>
    /// Returns an instance's combat-stable uid. DeckVersion identifies its public
    /// deck position. Generated cards and clones use a separate "#g<number>" space.
    /// </summary>
    internal static string GetStableCardUid(CardModel card) => _cardUidRegistry.GetUid(card);

    /// <summary>
    /// The uid this combat's registry already gave the instance, without assigning one.
    /// For references that must not mint a uid for a card no state row has shown.
    /// </summary>
    internal static bool TryGetRegisteredCardUid(CardModel card, out string uid) =>
        _cardUidRegistry.TryGetUid(card, out uid);

    public static void HeadlessAssignCardUids(ICombatState combat, IReadOnlyList<(CardModel card, string uid)> pairs,
        IReadOnlyDictionary<CardModel, string[]>? deckUids = null)
    {
        if (!_headlessCombat) throw new InvalidOperationException("Headless combat is not initialized");
        _cardUidRegistry.Assign(combat, pairs, deckUids);
    }

    internal static string[] GetDeckCombatUids(CardModel deckCard) =>
        _cardUidRegistry.GetDeckCombatUids(deckCard);

    internal static void RefreshCardUidRegistry(ICombatState combatState) =>
        _cardUidRegistry.RefreshCombat(combatState);

    private static IEnumerable<CardModel> OrderPileCardsForDisplay(IEnumerable<CardModel> cards, PileType pile)
    {
        // v0.113.0 NCardPileScreen.OnPileContentsChanged sorts only Draw by
        // Rarity, then CardModel.CompareTo. NCardGrid.SetCards(Ascending) keeps
        // that order; Discard/Exhaust (and our Play pile) keep their input order.
        // The UI's stable ties must not preserve hidden draw order in state:
        // resolve them with independent, fixed UIDs. Never mutate a game pile.
        if (pile != PileType.Draw) return cards;
        var snapshot = cards.ToList();
        try
        {
            return snapshot.OrderBy(card => card.Rarity).ThenBy(card => card)
                .ThenBy(GetStableCardUid, StringComparer.Ordinal).ToList();
        }
        catch (Exception ex)
        {
            Warn("draw_pile.order", ex);
            return snapshot.OrderBy(card => card.Rarity)
                .ThenBy(card => card.Id.Entry, StringComparer.Ordinal)
                .ThenBy(GetStableCardUid, StringComparer.Ordinal).ToList();
        }
    }

    // The number source is a boundary so collision handling can be tested with
    // fixed values; the real game always uses the OS cryptographic RNG above.
    private sealed class CardUidRegistry(Func<int> nextNumber)
    {
        private readonly ConditionalWeakTable<CardModel, string> _uids = new();
        private Dictionary<CardModel, string> _deckUids = new(ReferenceEqualityComparer.Instance);
        // Keep issued labels reserved even if their card is removed/collected:
        // combat history and clients can still hold references to those labels.
        private readonly HashSet<string> _issuedUids = new(StringComparer.Ordinal);
        // Store only public labels, so a copy can leave combat and be collected.
        private readonly Dictionary<CardModel, List<string>> _combatUidsByDeckCard = new(ReferenceEqualityComparer.Instance);
        private ICombatState? _combatToken;

        internal string GetUid(CardModel card)
        {
            if (_uids.TryGetValue(card, out var existing)) return existing;

            var deckVersion = card.DeckVersion;
            if (deckVersion == null || !_deckUids.TryGetValue(deckVersion, out var uid) || !_issuedUids.Add(uid))
            {
                string baseId = SafeGetText(() => card.Id.Entry) ?? "unknown";
                do
                {
                    uid = baseId + "#g" + nextNumber().ToString(CultureInfo.InvariantCulture);
                } while (!_issuedUids.Add(uid));
            }
            _uids.Add(card, uid);
            if (_combatToken != null && deckVersion != null)
            {
                if (!_combatUidsByDeckCard.TryGetValue(deckVersion, out var uids))
                    _combatUidsByDeckCard.Add(deckVersion, uids = new List<string>());
                uids.Add(uid);
            }
            return uid;
        }

        internal string[] GetDeckCombatUids(CardModel deckCard) =>
            _combatUidsByDeckCard.TryGetValue(deckCard, out var uids)
                ? uids.OrderBy(uid => uid, StringComparer.Ordinal).ToArray()
                : Array.Empty<string>();

        internal bool TryGetUid(CardModel card, out string uid)
        {
            if (_uids.TryGetValue(card, out var existing)) { uid = existing; return true; }
            uid = "";
            return false;
        }

        internal void Assign(ICombatState combat, IReadOnlyList<(CardModel card, string uid)> pairs,
            IReadOnlyDictionary<CardModel, string[]>? deckUids)
        {
            _combatToken = null;
            RefreshCombat(combat);
            foreach (var (card, uid) in pairs)
            {
                if (!_issuedUids.Add(uid))
                    throw new InvalidOperationException($"Duplicate combat card UID: {uid}");
                _uids.Add(card, uid);
            }
            if (deckUids == null) return;
            foreach (var (card, ids) in deckUids)
            {
                _combatUidsByDeckCard.Add(card, ids.ToList());
                foreach (string uid in ids) _issuedUids.Add(uid);
            }
        }

        internal void RefreshCombat(ICombatState combatState)
        {
            if (ReferenceEquals(_combatToken, combatState)) return;
            var deckUids = new Dictionary<CardModel, string>(ReferenceEqualityComparer.Instance);
            foreach (var player in combatState.Players)
            {
                var deck = player.Deck.Cards;
                for (int index = 0; index < deck.Count; index++)
                {
                    string suffix = index.ToString(CultureInfo.InvariantCulture);
                    // Separate players' equal deck positions deterministically.
                    if (combatState.Players.Count > 1)
                        suffix += "p" + player.NetId.ToString(CultureInfo.InvariantCulture);
                    deckUids.Add(deck[index], deck[index].Id.Entry + "#" + suffix);
                }
            }
            _combatToken = combatState;
            _uids.Clear();
            _issuedUids.Clear();
            _combatUidsByDeckCard.Clear();
            _deckUids = deckUids;
        }
    }
}
