using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;

namespace STS2_MCP;

public static partial class McpMod
{
    private const BindingFlags CardSelectFields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static bool TryGetCardSelectGrid(NCardGridSelectionScreen screen, out NCardGrid? grid, out string reason)
    {
        grid = null;
        reason = "";
        try
        {
            grid = typeof(NCardGridSelectionScreen).GetField("_grid", CardSelectFields)?.GetValue(screen) as NCardGrid;
            if (grid != null && IsLiveNode(grid)) return true;
            reason = "selection screen has no live, initialized _grid";
        }
        catch (Exception ex)
        {
            reason = $"{ex.GetType().Name}: {ex.Message}";
        }
        return false;
    }

    // Read the owning grid, never the screen's similarly named _cards (empty on
    // combat-pile screens) or its recycled, partially instantiated holders.
    private static bool TryGetCardSelectCandidates(NCardGridSelectionScreen screen,
        out NCardGrid? grid, out CardModel[] candidates, out string reason)
    {
        grid = null;
        candidates = Array.Empty<CardModel>();
        reason = "";
        if (_headlessRun?.GridCards is { } headlessCards)
        {
            candidates = headlessCards.ToArray();
            return true;
        }
        try
        {
            if (!TryGetCardSelectGrid(screen, out grid, out reason)) return false;
            if (typeof(NCardGrid).GetField("_cards", CardSelectFields)?.GetValue(grid) is not IReadOnlyList<CardModel> cards)
            {
                reason = "grid has no readable _cards list";
                return false;
            }
            var snapshot = new CardModel[cards.Count];
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (cards[i] is not { } card)
                {
                    reason = $"grid _cards contains null at index {i}";
                    return false;
                }
                snapshot[i] = card;
            }
            OrderDrawPileSelectionTies(screen, snapshot);
            candidates = snapshot;
            return true;
        }
        catch (Exception ex)
        {
            reason = $"{ex.GetType().Name}: {ex.Message}";
            return false;
        }
    }

    private static void OrderDrawPileSelectionTies(NCardGridSelectionScreen screen, CardModel[] cards)
    {
        if (screen is not NCombatPileCardSelectScreen) return;
        var pile = GetInstanceFieldValue(screen, "_pile") as CardPile
            ?? throw new InvalidOperationException("combat selection pile is unavailable");
        if (pile.Type != PileType.Draw) return;
        var manager = CombatManager.Instance;
        var combatState = manager is { IsInProgress: true } ? manager.DebugOnlyGetState() : null;
        if (combatState == null) return;
        RefreshCardUidRegistry(combatState);

        // The UI leaves visually identical draw-pile cards in hidden pile order.
        // Within each maximal grid-key tie, normalize every CompareTo equivalence
        // class, including separated members. Keep each class's occupied positions.
        // Both rows and clicks consume this snapshot of the original models.
        var cardOrder = Comparer<CardModel>.Create((a, b) => a.CompareTo(b));
        for (int start = 0; start < cards.Length;)
        {
            int end = start + 1;
            while (end < cards.Length && cards[start].Rarity == cards[end].Rarity
                && cards[start].Id.CompareTo(cards[end].Id) == 0
                && string.Equals(cards[start].Title, cards[end].Title, StringComparison.Ordinal))
                end++;

            var positionsByClass = new SortedDictionary<CardModel, List<int>>(cardOrder);
            for (int index = start; index < end; index++)
            {
                if (!positionsByClass.TryGetValue(cards[index], out var positions))
                {
                    positions = new List<int>();
                    positionsByClass.Add(cards[index], positions);
                }
                positions.Add(index);
            }
            foreach (var positions in positionsByClass.Values)
            {
                var ordered = positions.Select(index => cards[index])
                    .OrderBy(GetStableCardUid, StringComparer.Ordinal).ToArray();
                for (int index = 0; index < positions.Count; index++)
                    cards[positions[index]] = ordered[index];
            }
            start = end;
        }
    }

    private static bool IsShopRemovalSelection(Dictionary<string, object?> decision, string localPlayerId)
    {
        const string removal = nameof(CardSelectCmd.FromDeckForRemoval);
        return decision.GetValueOrDefault("known") is true
            && decision.GetValueOrDefault("screen") is "deck"
            && decision.GetValueOrDefault("in_combat") is false
            && decision.GetValueOrDefault("chooser_player_id") is string chooser && chooser == localPlayerId
            && (decision.GetValueOrDefault("selector") is removal
                || (decision.GetValueOrDefault("selector") is nameof(CardSelectCmd.FromDeckGeneric)
                    && decision.GetValueOrDefault("outer_selectors") is List<string> outer && outer.Contains(removal)))
            && decision.GetValueOrDefault("opener") is Dictionary<string, object?> opener
            && opener.GetValueOrDefault("kind") is "other"
            && opener.GetValueOrDefault("model_type") is nameof(MerchantCardRemovalEntry)
            && opener.GetValueOrDefault("method") is nameof(MerchantCardRemovalEntry.DoCardRemoval);
    }

    // NDeckEnchantSelectScreen.ShowScreen stores the model and the amount separately.
    private static void AttachCardSelectEnchantment(Dictionary<string, object?> state, NDeckEnchantSelectScreen screen)
    {
        ReadInternalStateValue(state, CardSelectEnchantmentIdKey,
            () => GetInstanceFieldValue(screen, "_enchantment") is EnchantmentModel enchantment
                && enchantment.Id.Entry is { } id && !string.IsNullOrWhiteSpace(id) ? id
                : throw new InvalidOperationException("Screen has no readable _enchantment model ID"), "card_select");
        ReadInternalStateValue(state, CardSelectEnchantmentAmountKey,
            () => GetInstanceFieldValue(screen, "_enchantmentAmount") is int amount ? amount
                : throw new InvalidOperationException("Screen has no readable int _enchantmentAmount"), "card_select");
    }

    private static Dictionary<CardModel, int?> ReadDeckIndices(Player player)
    {
        var cards = PileType.Deck.GetPile(player).Cards;
        var indices = new Dictionary<CardModel, int?>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            if (!indices.TryAdd(card, i))
                indices[card] = null;
        }
        return indices;
    }

    private static List<Dictionary<string, object?>>? BuildCardSelectCardRows(
        NCardGridSelectionScreen screen, HashSet<CardModel>? selection, Player? deckPlayer = null,
        bool enchantSelection = false, bool deckEffectSelection = false,
        Dictionary<string, object?>? completeDeckJoinState = null)
    {
        if (!TryGetCardSelectCandidates(screen, out _, out var candidates, out var reason))
        {
            Warn("card_select.cards", reason);
            if (completeDeckJoinState != null)
                RecordInternalStateFailure(completeDeckJoinState, "deck_index", new InvalidOperationException(reason), "card_select");
            return null;
        }

        // Overlays can bypass BuildBattleState. Use the existing instance registry
        // only during a live combat with an available state.
        var combatManager = CombatManager.Instance;
        var combatState = combatManager is { IsInProgress: true } ? combatManager.DebugOnlyGetState() : null;
        if (combatState != null) RefreshCardUidRegistry(combatState);

        Dictionary<CardModel, int?>? deckIndices = null;
        Exception? deckReadError = null;
        if (deckPlayer != null)
        {
            try { deckIndices = ReadDeckIndices(deckPlayer); }
            catch (Exception ex) { deckReadError = ex; }
        }

        var duplicateCandidates = deckEffectSelection
            ? candidates.GroupBy(card => card, ReferenceEqualityComparer.Instance)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key).ToHashSet(ReferenceEqualityComparer.Instance)
            : null;
        var rows = new List<Dictionary<string, object?>>(candidates.Length);
        int selectedCount = 0;
        for (int i = 0; i < candidates.Length; i++)
        {
            var card = candidates[i];
            var row = BuildCardInfo(card);
            row["index"] = i;
            if (deckPlayer != null || enchantSelection)
            {
                ReadInternalStateValue(row, "deck_index", () =>
                {
                    if (deckPlayer == null)
                        throw new InvalidOperationException("Local player is unavailable");
                    if (deckReadError != null)
                        throw deckReadError;
                    if ((enchantSelection || deckEffectSelection) && (!ReferenceEquals(card.Owner, deckPlayer)
                        || !ReferenceEquals(card.Pile, deckPlayer.Deck)))
                        throw new InvalidOperationException("Candidate does not belong to the local deck");
                    if (duplicateCandidates?.Contains(card) == true)
                        throw new InvalidOperationException("Candidate occurs more than once in the selection.");
                    return deckIndices!.GetValueOrDefault(card)
                        ?? throw new InvalidOperationException("Candidate does not identify a unique card in the local deck");
                }, $"card_select.cards[{i}]");
            }
            if (combatState != null)
            {
                row["uid"] = GetStableCardUid(card);
                row["exhaust_on_next_play"] = SafeGetBool(() => card.ExhaustOnNextPlay);
                row["energy_cost"] = BuildCardEnergyCostState(card);
                // Which instance the candidate is: a combat pile row (by uid) or a detached card
                // with its own effect inputs (sts2#1019). Out of combat the row is unchanged.
                row["combat_instance"] = BuildSelectionCandidateInstance(card);
            }
            if (selection != null)
            {
                bool selected = selection.Contains(card);
                row["selected"] = selected;
                if (selected) selectedCount++;
            }
            if (screen is NDeckUpgradeSelectScreen) AttachUpgradePreview(row, card);
            rows.Add(row);
        }
        if (selection != null && selectedCount != selection.Count)
            Warn("card_select.selected", $"candidate selected count {selectedCount} differs from screen selected count {selection.Count}");
        if (completeDeckJoinState != null && rows.Any(row => row.GetValueOrDefault("deck_index") is not int))
        {
            foreach (var row in rows) row["deck_index"] = null;
            RecordInternalStateFailure(completeDeckJoinState, "deck_index",
                new InvalidOperationException("Could not identify every candidate in the local deck."), "card_select");
        }
        return rows;
    }

    private static MethodInfo? FindCardSelectClickMethod(Type screenType)
    {
        for (Type? type = screenType; type != null && typeof(NCardGridSelectionScreen).IsAssignableFrom(type); type = type.BaseType)
        {
            foreach (var method in type.GetMethods(CardSelectFields | BindingFlags.Public))
            {
                var parameters = method.GetParameters();
                if (method.Name == "OnCardClicked" && !method.IsAbstract && !method.ContainsGenericParameters
                    && method.ReturnType == typeof(void) && parameters.Length == 1 && parameters[0].ParameterType == typeof(CardModel))
                    return method;
            }
        }
        return null;
    }

    private static Dictionary<string, object?> ExecuteSelectGridCard(NCardGridSelectionScreen screen, int index,
        string? expectedUid = null)
    {
        if (!IsCardSelectScreenStillOpen(screen) || !screen.IsInsideTree())
            return Error("Card selection screen is not the live current overlay");
        // Inspect only the owning grid before checking preview/candidates.
        if (!TryGetCardSelectGrid(screen, out var grid, out var reason))
            return Error($"Cannot read card selection grid: {reason}");
        if (!grid!.IsInsideTree())
            return Error("Card selection grid is not initialized");
        // Validate the request before changing what is on screen.
        if (!TryGetCardSelectCandidates(screen, out _, out var candidates, out reason))
            return Error($"Cannot read card selection candidates: {reason}");
        if (index < 0 || index >= candidates.Length)
            return Error($"Card index {index} out of range ({candidates.Length} cards available)");
        var method = FindCardSelectClickMethod(screen.GetType());
        if (method == null)
            return Error("No concrete OnCardClicked(CardModel) method on selection screen");

        // UID-checked pick (sts2#1037): refuse before anything on screen changes; checked again
        // below on the snapshot the click uses.
        if (expectedUid != null && GridExpectedUidMismatch(expectedUid, index, candidates[index]) is { } mismatch)
            return Error(mismatch);

        // A screen hidden under the map (or a peek) is brought back the player's way first:
        // a hidden preview would otherwise be invisible to the check below.
        var revealed = new List<string>();
        if (RevealCardSelectScreen(screen, revealed) is { } revealError)
            return WithRevealed(revealError, revealed);
        if (!IsCardSelectScreenStillOpen(screen) || !IsNodeVisible(screen) || !IsNodeVisible(grid))
            return WithRevealed(Error("Card selection grid is not visible after revealing the screen - re-read state"), revealed);
        if (FindVisibleCardSelectPreview(screen) != null)
            return WithRevealed(Error("A selection preview is open - use confirm_selection to apply it, or cancel_selection to go back to the grid"), revealed);
        if (revealed.Count > 0)
        {
            // Revealing does not touch the grid's list, but click what the screen holds now.
            if (!TryGetCardSelectCandidates(screen, out _, out candidates, out reason))
                return WithRevealed(Error($"Cannot read card selection candidates: {reason}"), revealed);
            if (index >= candidates.Length)
                return WithRevealed(Error($"Card index {index} out of range ({candidates.Length} cards available)"), revealed);
        }

        var card = candidates[index];
        if (expectedUid != null && GridExpectedUidMismatch(expectedUid, index, card) is { } mismatchAfterReveal)
            return WithRevealed(Error(mismatchAfterReveal), revealed);
        string cardName = SafeGetText(() => card.Title) ?? "unknown";
        var before = GetCardSelectSelection(screen);
        bool? wasSelected = before?.Contains(card);
        try
        {
            // Same endpoint as the game's HolderPressed receiver, once, with the
            // original model. Highlighting and completion are owned by the game.
            method.Invoke(screen, new object[] { card });
        }
        catch (Exception ex)
        {
            var cause = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
            return WithRevealed(Error($"OnCardClicked failed: {cause.GetType().Name}: {cause.Message}. Re-read state before another action"), revealed);
        }

        // Immediate completion can dispose the screen; do not read its fields again.
        if (!IsCardSelectScreenStillOpen(screen))
            return WithRevealed(new Dictionary<string, object?>
            {
                ["status"] = "ok",
                ["message"] = $"Selected {cardName} - selection complete, screen closed"
            }, revealed);

        // Combat-pile updates can replace the HashSet during the call.
        var after = GetCardSelectSelection(screen);
        if (!wasSelected.HasValue || after == null)
            return WithRevealed(new Dictionary<string, object?> { ["status"] = "ok", ["message"] = $"Toggling card selection: {cardName}" }, revealed);
        bool isSelected = after.Contains(card);
        var prefs = GetCardSelectPrefs(screen);
        if (wasSelected.Value == isSelected)
            return WithRevealed(Error(isSelected
                ? $"{cardName} is still selected - the screen did not accept the press"
                : prefs.HasValue
                    ? $"{cardName} was not selected - at most {prefs.Value.MaxSelect} card(s) can be selected, deselect one first"
                    : $"{cardName} was not selected - the screen did not accept the press"), revealed);

        var result = new Dictionary<string, object?>
        {
            ["status"] = "ok",
            ["message"] = $"{(isSelected ? "Selected" : "Deselected")} {cardName}",
            ["selected"] = isSelected,
            ["selected_count"] = after.Count
        };
        if (prefs.HasValue)
        {
            result["min_select"] = prefs.Value.MinSelect;
            result["max_select"] = prefs.Value.MaxSelect;
        }
        if (FindVisibleCardSelectPreview(screen) != null) result["preview_showing"] = true;
        return WithRevealed(result, revealed);
    }

    /// <summary>
    /// expected_uid against the grid candidate at <paramref name="index"/>, read like the rows
    /// (BuildCardSelectCardRows): uids exist only during a live combat.
    /// </summary>
    private static string? GridExpectedUidMismatch(string expectedUid, int index, CardModel card)
    {
        var combatManager = CombatManager.Instance;
        var combatState = combatManager is { IsInProgress: true } ? combatManager.DebugOnlyGetState() : null;
        if (combatState != null) RefreshCardUidRegistry(combatState);
        return ExpectedUidMismatch(expectedUid, index, combatState != null ? GetStableCardUid(card) : null,
            "grid rows carry uids only during a live combat");
    }

    /// <summary>
    /// The cards the screen currently has selected. Every subclass keeps them in its own
    /// private `_selectedCards` HashSet - the same set OnCardClicked toggles - so this is
    /// the game's own answer, not a guess reconstructed from highlights.
    /// Null means the field could not be read (a renamed field in a future game build).
    /// </summary>
    internal static HashSet<CardModel>? GetCardSelectSelection(NCardGridSelectionScreen screen)
    {
        try
        {
            return GetInstanceFieldValue(screen, "_selectedCards") as HashSet<CardModel>;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// How many cards the screen wants: `_prefs` carries MinSelect/MaxSelect, which is what
    /// the game itself checks before it will complete the selection.
    /// </summary>
    internal static CardSelectorPrefs? GetCardSelectPrefs(NCardGridSelectionScreen screen)
    {
        try
        {
            return GetInstanceFieldValue(screen, "_prefs") as CardSelectorPrefs?;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether a selection screen is still the screen being driven. The screens take
    /// themselves off the overlay stack (NOverlayStack.Remove) the moment they complete,
    /// so this going false is the proof that a confirm press actually landed.
    /// </summary>
    private static bool IsCardSelectScreenStillOpen(NCardGridSelectionScreen screen)
        => IsLiveNode(screen) && ReferenceEquals(NOverlayStack.Instance?.Peek(), screen);
}
