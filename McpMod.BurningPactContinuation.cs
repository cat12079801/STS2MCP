using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;

namespace STS2_MCP;

public static partial class McpMod
{
    private sealed record BurningPactDestination(CombatAttempt Attempt, CardLocation Location);
    private static readonly ConditionalWeakTable<CardModel, BurningPactDestination> _burningPactDestinations = new();

    private static void InstallBurningPactContinuationTracking()
    {
        try
        {
            var method = AccessTools.DeclaredMethod(typeof(Hook), nameof(Hook.ModifyCardPlayResultLocation),
                new[] { typeof(ICombatState), typeof(CardModel), typeof(bool), typeof(ResourceInfo),
                    typeof(CardLocation), typeof(IEnumerable<AbstractModel>).MakeByRefType() })
                ?? throw new MissingMethodException(nameof(Hook), nameof(Hook.ModifyCardPlayResultLocation));
            new Harmony("com.sts2mcp.burningpact").Patch(method,
                postfix: new HarmonyMethod(typeof(McpMod), nameof(CaptureBurningPactDestination)));
        }
        catch (Exception ex) { GD.PrintErr($"[STS2 MCP] Burning Pact destination tracking unavailable: {ex}"); }
    }

    // OnPlayWrapper calls this hook before it creates any CardPlay in the replay series.
    // Save the actual result, without rerunning modifiers or inspecting the async wrapper.
    private static void CaptureBurningPactDestination(ICombatState combatState, CardModel card, CardLocation __result)
    {
        if (card is not BurningPact) return;
        try
        {
            _burningPactDestinations.Remove(card);
            if (CaptureCombatAttempt(combatState, liveOnly: true) is { } attempt)
                _burningPactDestinations.Add(card, new BurningPactDestination(attempt, __result));
        }
        catch (Exception ex) { Warn("hand_select.continuation", ex); }
    }

    private static void AttachBurningPactContinuation(Dictionary<string, object?> handSelection,
        OpenCardSelection selection, CardPlay? play, int modelIndex)
    {
        if (selection.Selector != "FromHand" || selection.SelectionTask is not { IsCompleted: false }
            || selection.HandSource is not BurningPact card
            || selection.Context is not BranchingPlayerChoiceContext context
            || !ReferenceEquals(context.Source, card)
            || !ReferenceEquals(context.ModelStack?.FirstOrDefault(), card)) return;

        var attempt = selection.Attempt is { } recordedAttempt && IsLiveCombatAttempt(recordedAttempt)
            ? recordedAttempt : null;
        var continuation = CombatAttempt.ChoiceIdentity(attempt, selection, "no live attempt for Burning Pact");
        continuation["version"] = 1;
        handSelection["continuation"] = continuation;
        if (play == null || modelIndex != 0 || !ReferenceEquals(play.Card, card)
            || !ReferenceEquals(play.Player, selection.Player) || attempt == null)
        {
            Missing("no matching in-progress Burning Pact CardPlay");
            return;
        }

        CardLocation? destination = null;
        if (_burningPactDestinations.TryGetValue(card, out var captured)
            && captured.Attempt.Matches(attempt) && captured.Location.pileType == play.ResultPile)
            destination = captured.Location;

        continuation["card_play"] = BuildBurningPactContinuationPlay(play, destination);
        if (destination == null) Missing("final Burning Pact CardLocation was not observed");

        void Missing(string reason)
        {
            continuation.TryAdd("card_play", null);
            continuation["known"] = false;
            continuation["unavailable_reasons"] = new List<string> { reason };
            Warn("hand_select.continuation", reason);
        }
    }

    private static Dictionary<string, object?> BuildBurningPactContinuationPlay(CardPlay play, CardLocation? destination)
    {
        // Ordered dispatch stages for the current replay and wrapper. Each stage will resolve its
        // own listeners against the live combat after the exhaust and draw; list no future listeners.
        var hooks = new List<Dictionary<string, object?>>();
        void HookStage(string name, string? modelId = null, bool conditional = false)
            => hooks.Add(new Dictionary<string, object?> { ["name"] = name, ["model_id"] = modelId, ["conditional"] = conditional });

        if (play.Card.Enchantment is { } enchantment) HookStage("Enchantment.OnPlay", enchantment.Id.Entry);
        if (play.Card.Affliction is { } affliction) HookStage("Affliction.OnPlay", affliction.Id.Entry);
        HookStage("AfterCardPlayed", conditional: true);
        HookStage("AfterCardPlayedLate", conditional: true);
        if (!play.IsLastInSeries) HookStage("BeforeCardPlayed", conditional: true);
        HookStage("AfterCardChangedPiles", conditional: true);
        HookStage("AfterCardChangedPilesLate", conditional: true);
        if (play.ResultPile == PileType.Exhaust) HookStage("AfterCardExhausted", conditional: true);
        HookStage("AfterHandEmptied", conditional: true);

        return new Dictionary<string, object?>
        {
            ["uid"] = GetStableCardUid(play.Card),
            ["stage"] = "awaiting_selection",
            ["play_index"] = play.PlayIndex,
            ["play_count"] = play.PlayCount,
            ["result_pile"] = play.ResultPile.ToString(),
            ["result_position"] = destination?.position.ToString(),
            ["result_player_id"] = destination?.player?.NetId.ToString(),
            ["resources"] = new Dictionary<string, object?>
            {
                ["energy_spent"] = play.Resources.EnergySpent,
                ["energy_value"] = play.Resources.EnergyValue,
                ["stars_spent"] = play.Resources.StarsSpent,
                ["star_value"] = play.Resources.StarValue
            },
            ["remaining_hooks"] = hooks
        };
    }
}
