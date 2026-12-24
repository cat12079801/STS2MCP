using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace STS2_MCP;

public static partial class McpMod
{
    // "Choice source: FromHand; models ENTROPY_POWER > ...; hook AfterPlayerTurnStart (2 listeners left)". Details in JSON.
    internal static void AppendChoiceSourceMarkdown(StringBuilder sb, Dictionary<string, object?> selection)
    {
        if (selection.GetValueOrDefault("choice_source") is not Dictionary<string, object?> source) return;
        if (source.GetValueOrDefault("known") is not true)
        {
            var reasons = source.GetValueOrDefault("unavailable_reasons") as List<string> ?? new List<string>();
            sb.AppendLine($"Choice source: unknown ({string.Join("; ", reasons)})");
            sb.AppendLine();
            return;
        }
        var parts = new List<string> { $"{source.GetValueOrDefault("selector")}" };
        if (source.GetValueOrDefault("models") is List<Dictionary<string, object?>> models && models.Count > 0)
            parts.Add("models " + string.Join(" > ", models.Select(m => m.GetValueOrDefault("uid") is string uid ? uid : $"{m.GetValueOrDefault("model_id")}")));
        if (source.GetValueOrDefault("card_play") is Dictionary<string, object?> play)
            parts.Add($"card play {play.GetValueOrDefault("uid")} ({(play.GetValueOrDefault("play_index") is int i ? i + 1 : 0)}/{play.GetValueOrDefault("play_count")})");
        if (source.GetValueOrDefault("hook") is Dictionary<string, object?> hook && hook.GetValueOrDefault("name") is string name)
            parts.Add($"hook {name}" + (hook.GetValueOrDefault("remaining_listeners") is System.Collections.ICollection rest ? $" ({rest.Count} listeners left)" : ""));
        if (source.GetValueOrDefault("await_chain") is Dictionary<string, object?> chain && FormatAwaitChain(chain) is { } awaited)
            parts.Add(awaited);
        sb.AppendLine("Choice source: " + string.Join("; ", parts));
        sb.AppendLine();
    }

    // "awaited by hook AfterShuffle (1 listeners left) < shuffle < shuffle_if_necessary < draw (1 left)": the frames the
    // chain describes, inside out; the others are skipped (null when none is described). Unknown: the reasons.
    private static string? FormatAwaitChain(Dictionary<string, object?> chain)
    {
        if (chain.GetValueOrDefault("known") is not true)
        {
            var reasons = chain.GetValueOrDefault("unavailable_reasons") as List<string> ?? new List<string>();
            return $"await chain unknown ({string.Join("; ", reasons)})";
        }
        var named = new List<string>();
        foreach (var frame in chain.GetValueOrDefault("frames") as List<Dictionary<string, object?>> ?? new List<Dictionary<string, object?>>())
        {
            if (frame.GetValueOrDefault("kind") is not string kind) continue;
            string text = kind switch
            {
                "hook" => $"hook {frame.GetValueOrDefault("awaiting")}"
                    + ((frame.GetValueOrDefault("listener") as Dictionary<string, object?>)?.GetValueOrDefault("remaining_listeners") is System.Collections.ICollection rest
                        ? $" ({rest.Count} listeners left)" : ""),
                "draw" => $"draw ({frame.GetValueOrDefault("remaining_draws")} left{(frame.GetValueOrDefault("from_hand_draw") is true ? ", hand draw" : "")})",
                "auto_play_from_draw_pile" => $"auto-play reservation ({frame.GetValueOrDefault("remaining_reservations")} left)",
                _ => kind
            };
            named.Add(text);
        }
        return named.Count == 0 ? null : "awaited by " + string.Join(" < ", named);
    }
}

/// <summary>
/// One card selection the game has opened through <c>CardSelectCmd</c> and not finished yet:
/// the method that opened it, the <c>PlayerChoiceContext</c> it was given (its model stack names
/// the models that started the selection), the choosing player, and what the selection was
/// built from (the cards shown, the combat pile, the hand selection's <c>source</c> model).
/// Free of game types so the contract test can drive it; the game objects are kept as object.
/// </summary>
internal sealed class OpenCardSelection
{
    internal const string ChooseSelector = "FromChooseACardScreen";
    public required string Selector { get; init; }
    public required object Context { get; init; }
    public required object Player { get; init; }
    public string? ChooserPlayerId { get; init; }
    public object? CombatState { get; init; }
    public CombatAttempt? Attempt { get; init; }
    public object? HandSource { get; init; }
    public IReadOnlyList<object?>? Candidates { get; init; }
    public object? Pile { get; init; }
    public long Sequence { get; init; }
    /// <summary>The Task the CardSelectCmd method returned (set by its postfix): the start of choice_source.await_chain.</summary>
    public Task? SelectionTask { get; set; }
    public bool ScreenObserved { get; set; }
    internal bool ChooseActionSubmitted { get; set; }
    public bool Evicted { get; set; }
    /// <summary>decision_context.opener: the nearest game frame that called the entry point (McpMod.DecisionContext.cs).</summary>
    public object? Opener { get; set; }
    public Dictionary<string, object?>? OriginRoom { get; set; }
    public string? OriginRoomUnavailableReason { get; set; }
    /// <summary>combat_log.next_seq when the selection opened: the selection row says where in the fight it began.</summary>
    public long? OpenedAtLogSeq { get; set; }
    /// <summary>Another entry point opened the same selection inside this one (FromHandForDiscard → FromHand): only the
    /// innermost record writes the combat_log selection row.</summary>
    public bool HasInner { get; set; }
    public IReadOnlyList<string> OpenedOuterSelectors { get; init; } = Array.Empty<string>();
    /// <summary>The combat_log selection row's offered cards when the entry point takes no card list: the hand
    /// (FromHand / FromHandForDiscard / FromHandForUpgrade) or the combat pile (FromCombatPile) as it was when the
    /// selection opened, with the pile's name. Null for a draw pile (its order is hidden).</summary>
    public IReadOnlyList<object?>? Offered { get; set; }
    public string? OfferedPile { get; set; }

    internal void WriteChooseResult(Dictionary<string, object?> row, CombatAttempt attempt, object? chosen,
        Func<object, Dictionary<string, object?>> cardRef, Func<object, string?> registeredUid)
    {
        row["choice_identity"] = CombatAttempt.ChoiceIdentity(attempt, this, "no captured choose call");
        row["chooser_player_id"] = ChooserPlayerId;
        row["screen_observed"] = ScreenObserved;
        var reasons = new List<string>();
        row["offered"] = Candidates?.Select(card => card == null ? null : WithUid(card)).ToList();
        row["offered_from"] = "arguments";
        row["chosen"] = chosen == null ? new List<object?>() : new List<object?> { WithUid(chosen) };
        row["skipped"] = chosen == null;
        if (reasons.Count > 0) row["unavailable_reasons"] = reasons.Distinct().ToList();

        Dictionary<string, object?> WithUid(object card)
        {
            var result = cardRef(card);
            result["uid"] = ObservedChooseUid(card, registeredUid, reasons);
            return result;
        }
    }

    private string? ObservedChooseUid(object card, Func<object, string?> registeredUid, List<string> reasons)
    {
        if (Candidates?.Any(candidate => ReferenceEquals(candidate, card)) != true)
            reasons.Add("returned card was not among the offered instances");
        else if (ScreenObserved && registeredUid(card) is { } uid)
            return uid;
        else
            reasons.Add("no observed UID for the offered card instance");
        return null;
    }

    // Grid cards use the shared registry without the choose screen's observation marker.
    internal string? RegisteredGridUid(object card, Func<object, string?> registeredUid, List<string> reasons)
    {
        if (Candidates?.Any(candidate => ReferenceEquals(candidate, card)) != true)
            reasons.Add("card was not among the offered instances");
        else if (registeredUid(card) is { } uid)
            return uid;
        else
            reasons.Add("no registered UID for the offered card instance");
        return null;
    }
}

internal static class OpenCardSelections
{
    // A selection whose task never completes (the combat was torn down while it was open) must
    // not pile up for the rest of the run: the oldest records are dropped past this count.
    internal const int Capacity = 32;

    private static readonly object Gate = new();
    private static readonly List<OpenCardSelection> Open = new();
    private static long _next;

    internal static OpenCardSelection Add(string selector, object context, object player, object? combatState,
        object? handSource = null, IReadOnlyList<object?>? candidates = null, object? pile = null, CombatAttempt? attempt = null,
        string? chooserPlayerId = null)
    {
        lock (Gate)
        {
            // A selection opened in another fight means the old fight's selections can no longer complete.
            if (combatState != null) DropOtherCombatsLocked(combatState, attempt);
            var outerSelectors = new List<string>();
            foreach (var outer in Open)
            {
                // Forwarding happens before the outer method returns its Task. An already suspended
                // call sharing the same context is a separate choice.
                if (outer.SelectionTask != null || !ReferenceEquals(outer.Context, context) || !ReferenceEquals(outer.Player, player)) continue;
                outer.HasInner = true;
                outerSelectors.Add(outer.Selector);
            }
            var record = new OpenCardSelection
            {
                Selector = selector,
                Context = context,
                Player = player,
                ChooserPlayerId = chooserPlayerId,
                CombatState = combatState,
                Attempt = attempt,
                HandSource = handSource,
                Candidates = candidates?.ToArray(),
                Pile = pile,
                OpenedOuterSelectors = outerSelectors,
                Sequence = ++_next
            };
            Open.Add(record);
            if (Open.Count > Capacity)
            {
                Open[0].Evicted = true;
                Open.RemoveAt(0);
            }
            return record;
        }
    }

    internal enum Completion { Ignored, Ready, Evicted }

    internal static Completion Complete(OpenCardSelection record, Task? task)
    {
        lock (Gate)
        {
            if (!ReferenceEquals(record.SelectionTask, task)) return Completion.Ignored;
            bool wasOpen = Open.Remove(record);
            bool wasEvicted = record.Evicted;
            record.Evicted = false;
            if ((!wasOpen && !wasEvicted) || record.HasInner || task?.IsCompletedSuccessfully != true
                || (record.Selector == OpenCardSelection.ChooseSelector && record.Candidates?.Count is not > 0))
                return Completion.Ignored;
            return wasOpen ? Completion.Ready : Completion.Evicted;
        }
    }

    /// <summary>
    /// Drops the records of any fight other than <paramref name="liveCombat"/> (all fight records when no fight is
    /// in progress): their tasks never complete once the fight or the run is gone (save and quit mid-selection).
    /// Records opened outside a fight (no combat state) are kept.
    /// </summary>
    internal static void DropOtherCombats(object? liveCombat, CombatAttempt? attempt = null)
    {
        lock (Gate) DropOtherCombatsLocked(liveCombat, attempt);
    }

    private static void DropOtherCombatsLocked(object? liveCombat, CombatAttempt? attempt) =>
        Open.RemoveAll(r => r.CombatState != null && (!ReferenceEquals(r.CombatState, liveCombat)
            || (r.Attempt != null && !r.Attempt.Matches(attempt))));

    internal static (OpenCardSelection? Record, string Reason) MatchChoose(CombatAttempt attempt, object player, IReadOnlyList<object?> shown)
    {
        if (shown.Count == 0 || shown.Any(card => card == null)) return (null, "choose holders are empty or missing a card");
        lock (Gate)
        {
            var matches = Open.Where(record => record.Selector == OpenCardSelection.ChooseSelector
                && ReferenceEquals(record.Player, player) && attempt.Matches(record.Attempt)
                && Pending(record) && record.Candidates is { } candidates && shown.Count == candidates.Count
                && shown.Zip(candidates).All(pair => ReferenceEquals(pair.First, pair.Second))).Take(2).ToList();
            return matches.Count switch
            {
                1 => (matches[0], ""),
                0 => (null, "no pending choose call matches this chooser, combat and ordered holders"),
                _ => (null, "multiple pending choose calls match this chooser, combat and ordered holders")
            };
        }
    }

    internal static (OpenCardSelection? Record, string? Reason) MatchRelic(
        object player, object? combat, IReadOnlyList<object?> shown)
    {
        if (shown.Count == 0 || shown.Any(relic => relic == null))
            return (null, "relic holders are empty or missing a model");
        if (shown.Distinct(ReferenceEqualityComparer.Instance).Count() != shown.Count)
            return (null, "multiple holders reference the same relic instance");
        lock (Gate)
        {
            var matches = Open.Where(record => SelectorShowsScreen("relic", record.Selector)
                && ReferenceEquals(record.Player, player) && ReferenceEquals(record.CombatState, combat)
                && Pending(record) && ShowsCandidates(record, shown)).Take(2).ToList();
            return matches.Count switch
            {
                1 => (matches[0], null),
                0 => (null, "no pending relic selection matches this chooser, combat and ordered holders"),
                _ => (null, "multiple pending relic selections match this chooser, combat and ordered holders")
            };
        }
    }

    internal static OpenCardSelection? MatchPickupChoose(IReadOnlyList<object?> screenCards)
    {
        if (screenCards.Count == 0 || screenCards.Any(card => card == null)) return null;
        lock (Gate)
        {
            var matches = Open.Where(record => record.Selector == OpenCardSelection.ChooseSelector
                && record.CombatState == null && record.Attempt == null && Pending(record)
                && ShowsCandidates(record, screenCards)).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }
    }

    internal static bool ObserveChoose(OpenCardSelection record)
    {
        lock (Gate)
        {
            if (!Open.Contains(record) || !Pending(record)) return false;
            record.ScreenObserved = true;
            return true;
        }
    }

    // The screen's continuation may still be pending after a press. Reserve the action before
    // dispatching it so a second guarded request cannot press again during that window.
    internal static bool TrySubmitChooseAction(OpenCardSelection record)
    {
        lock (Gate)
        {
            if (record.ChooseActionSubmitted || !Open.Contains(record) || !Pending(record)) return false;
            record.ChooseActionSubmitted = true;
            return true;
        }
    }

    private static bool Pending(OpenCardSelection record) => record.SelectionTask is { IsCompleted: false };

    /// <summary>
    /// The entry points that opened the same selection further out: an outer CardSelectCmd method that forwards
    /// to another with the same context (FromHandForDiscard → FromHand, FromCombatPile's 4-argument overload)
    /// leaves an older open record with the same context. Oldest first.
    /// </summary>
    internal static List<string> OuterSelectors(OpenCardSelection record)
    {
        if (record.Selector == OpenCardSelection.ChooseSelector) return record.OpenedOuterSelectors.ToList();
        lock (Gate)
            return Open.Where(r => r.Sequence < record.Sequence && ReferenceEquals(r.Context, record.Context)
                    && ReferenceEquals(r.Player, record.Player))
                .OrderBy(r => r.Sequence).Select(r => r.Selector).ToList();
    }

    /// <summary>The same player's outer call of this name has not returned its Task yet: the call now made is its forward.</summary>
    internal static bool Forwarding(string selector, object player)
    {
        lock (Gate) return Open.Any(r => r.Selector == selector && r.SelectionTask == null && ReferenceEquals(r.Player, player));
    }

    internal static void Clear()
    {
        lock (Gate) Open.Clear();
    }

    internal static int Count
    {
        get { lock (Gate) return Open.Count; }
    }

    /// <summary>The most recently opened selection that is still open and matches.</summary>
    internal static OpenCardSelection? Latest(Func<OpenCardSelection, bool> match)
    {
        lock (Gate)
        {
            for (int i = Open.Count - 1; i >= 0; i--)
                if (match(Open[i])) return Open[i];
            return null;
        }
    }

    /// <summary>
    /// Which <c>CardSelectCmd</c> methods put up which screen (v0.114.0): <c>FromHand</c> and its
    /// wrappers the hand's select mode, <c>FromChooseACardScreen</c> the choose-a-card screen,
    /// <c>FromCombatPile</c> <c>NCombatPileCardSelectScreen</c>, <c>FromSimpleGrid</c> /
    /// <c>FromSimpleGridForRewards</c> <c>NSimpleCardSelectScreen</c>.
    /// </summary>
    internal static bool SelectorShowsScreen(string screenKind, string selector) => screenKind switch
    {
        "hand" => selector is "FromHand" or "FromHandForDiscard" or "FromHandForUpgrade",
        "choose" => selector == OpenCardSelection.ChooseSelector,
        "combat_pile" => selector == "FromCombatPile",
        "simple_grid" => selector is "FromSimpleGrid" or "FromSimpleGridForRewards",
        // The deck screens (NDeckCardSelectScreen / NDeckUpgradeSelectScreen / NDeckTransformSelectScreen /
        // NDeckEnchantSelectScreen) of CardSelectCmd.FromDeck*, NChooseABundleSelectionScreen and NChooseARelicSelection.
        "deck" => selector.StartsWith("FromDeck", StringComparison.Ordinal),
        "bundle" => selector == "FromChooseABundleScreen",
        "relic" => selector == "FromChooseARelicScreen",
        _ => false
    };

    /// <summary>
    /// The screen shows exactly the cards the selection was opened with, in order (reference
    /// equality: the choose-a-card screen holds the same CardModel instances). Null holders are
    /// skipped, as the state's rows skip them.
    /// </summary>
    internal static bool ShowsCandidates(OpenCardSelection record, IReadOnlyList<object?> shown)
    {
        if (record.Candidates == null) return false;
        var visible = shown.Where(card => card != null).ToList();
        return visible.Count == record.Candidates.Count
            && visible.Zip(record.Candidates).All(pair => ReferenceEquals(pair.First, pair.Second));
    }
}
