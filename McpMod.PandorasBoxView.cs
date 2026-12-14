using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Debug;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;

namespace STS2_MCP;

public static partial class McpMod
{
    private const string PandorasBoxCoverMessage =
        "A card results screen covers the run. Re-read state for the available input.";

    private sealed class PandorasBoxInput
    {
        internal string Id { get; } = "pandora/" + Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{Recorder.CombatRecorder.SessionId}/{Guid.NewGuid():N}")));
        internal bool Submitted { get; set; }
    }

    private static readonly ConditionalWeakTable<NSimpleCardsViewScreen, PandorasBoxInput> PandorasBoxInputs = new();

    private sealed record PandorasBoxObservation(bool Identified, string? Reason,
        string? PlayerId = null, PandorasBoxInput? Input = null,
        List<Dictionary<string, object?>>? Cards = null, NButton? Confirm = null);

    // Type alone is enough to protect the covered room, including unrecognized keys
    // and any inspection screen over the result. Close requires the full observation.
    private static bool PandorasBoxViewCoversRun() =>
        GetRunCapstoneContainer()?.CurrentCapstoneScreen is NSimpleCardsViewScreen;

    // NCapstoneContainer.Instance dereferences GlobalUi, which is assigned in NRun._Ready.
    private static NCapstoneContainer? GetRunCapstoneContainer() => NRun.Instance?.GlobalUi?.CapstoneContainer;

    private static bool IsBehindPandorasBoxView(Node node) =>
        PandorasBoxViewCoversRun() && NRun.Instance?.IsBehindCapstone(node) != false;

    private static void AttachPandorasBoxView(Dictionary<string, object?> result, NSimpleCardsViewScreen view,
        Player? player)
    {
        var overlay = (Dictionary<string, object?>)result["overlay"]!;
        var observation = ObservePandorasBoxView(view, player, result.GetValueOrDefault("player") as Dictionary<string, object?>);
        if (!observation.Identified)
        {
            overlay["reason"] = observation.Reason;
            return;
        }

        overlay["message"] = "Pandora's Box transformation results.";
        overlay["pandoras_box"] = new Dictionary<string, object?>
        {
            ["player_id"] = observation.PlayerId,
            ["cards"] = observation.Cards,
            ["input_id"] = observation.Input?.Id,
            ["can_close"] = observation.Confirm != null,
            ["reason"] = observation.Reason
        };
    }

    // Shared by GET and POST on the game thread. SortedCards includes rows whose holders
    // have not been created, and keeps the actual card models when upgrade preview is on.
    private static PandorasBoxObservation ObservePandorasBoxView(NSimpleCardsViewScreen view, Player? player,
        Dictionary<string, object?>? playerState)
    {
        var observation = new PandorasBoxObservation(false, "view_identity_unreadable");
        try
        {
            if (!IsLiveNode(view))
                return observation with { Reason = "view_inactive" };

            var info = ReadDeclaredStateField<LocString?>(view, typeof(NCardsViewScreen), "_infoText", static () => null);
            if (info is not { LocTable: "relics", LocEntryKey: "PANDORAS_BOX.infoText" })
                return observation with { Reason = "unrecognized_view" };

            var input = PandorasBoxInputs.GetValue(view, static _ => new());
            observation = new(true, "results_unreadable", player?.NetId.ToString(), input);

            var results = ReadDeclaredStateField<List<CardPileAddResult>?>(view, typeof(NSimpleCardsViewScreen),
                "_cardResults", static () => null);
            if (results is not { Count: > 0 })
                return observation with { Reason = "results_missing_or_empty" };

            var grid = view.GetNodeOrNull<NCardGrid>("CardGrid");
            if (!IsLiveNode(grid) || grid!.SortedCards is not { } shown || shown.Count != results.Count)
                return observation with { Reason = "result_grid_mismatch" };

            if (player == null || playerState == null || !Equals(playerState.GetValueOrDefault("player_id"), observation.PlayerId)
                || player.Deck?.Cards is not { } deck
                || playerState.GetValueOrDefault("deck") is not List<Dictionary<string, object?>> deckRows
                || !Equals(playerState.GetValueOrDefault("deck_count"), deck.Count) || deckRows.Count != deck.Count)
                return observation with { Reason = "player_deck_unavailable" };

            var deckIndices = new Dictionary<CardModel, int>(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < deck.Count; i++)
            {
                var card = deck[i];
                var row = deckRows[i];
                if (card == null || row == null || !deckIndices.TryAdd(card, i)
                    || !Equals(row.GetValueOrDefault("index"), i)
                    || !Equals(row.GetValueOrDefault("id"), card.Id.Entry)
                    || !Equals(row.GetValueOrDefault("upgrade_level"), card.CurrentUpgradeLevel))
                    return observation with { Reason = "player_deck_mismatch" };
            }

            var usedIndices = new HashSet<int>();
            var cards = new List<Dictionary<string, object?>>(shown.Count);
            for (int i = 0; i < shown.Count; i++)
            {
                var card = shown[i];
                if (card == null || !ReferenceEquals(card, results[i].cardAdded))
                    return observation with { Reason = "result_grid_mismatch" };
                if (!ReferenceEquals(card.Owner, player) || !deckIndices.TryGetValue(card, out int index)
                    || !usedIndices.Add(index))
                    return observation with { Reason = "result_deck_mismatch" };

                var row = BuildCardInfo(card, PileType.Deck);
                if (!Equals(row.GetValueOrDefault("id"), deckRows[index].GetValueOrDefault("id"))
                    || !Equals(row.GetValueOrDefault("upgrade_level"), deckRows[index].GetValueOrDefault("upgrade_level")))
                    return observation with { Reason = "result_deck_mismatch" };
                row["deck_index"] = index;
                cards.Add(row);
            }

            observation = observation with { Cards = cards, Reason = "input_unreadable" };
            if (input.Submitted)
                return observation with { Reason = "close_already_submitted" };
            if (!IsNodeVisible(view) || !view.IsInsideTree() || !view.IsNodeReady() || !view.CanProcess())
                return observation with { Reason = "view_inactive" };
            if (!ReferenceEquals(GetRunCapstoneContainer()?.CurrentCapstoneScreen, view)
                || !ActiveScreenContext.Instance.IsCurrent(view) || GetOpenModalNode() != null
                || NDevConsole.IsConsoleVisible
                || Engine.GetMainLoop() is not SceneTree tree || IsAnyFtueVisible(tree.Root)
                || GetOpenRunSubmenu(tree.Root) != null)
                return observation with { Reason = "view_covered" };

            var confirm = ReadDeclaredStateField<NButton?>(view, typeof(NSimpleCardsViewScreen),
                "_confirmButton", static () => null);
            if (confirm == null || !IsNodeVisible(confirm) || !confirm.IsInsideTree() || !confirm.IsNodeReady()
                || !confirm.CanProcess() || !IsDescendantOf(confirm, view) || !confirm.IsEnabled)
                return observation with { Reason = "confirm_unavailable" };

            // Follow NHotkeyManager.ActiveBlock for controls outside the active screen context.
            var inputBlock = NHotkeyManager.Instance?.BlockingScreens.LastOrDefault(node =>
                IsLiveNode(node) && node.IsInsideTree() && (node is not CanvasItem canvas || IsNodeVisible(canvas)));
            if (inputBlock != null && !IsDescendantOf(confirm, inputBlock))
                return observation with { Reason = "view_covered" };

            return observation with { Reason = null, Confirm = confirm };
        }
        catch (Exception ex)
        {
            Warn("overlay.pandoras_box", ex);
            return observation;
        }
    }

    private static Dictionary<string, object?> ExecuteClosePandorasBox(Player player, Dictionary<string, JsonElement> data)
    {
        if (!data.TryGetValue("expected_input_id", out var expected) || expected.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(expected.GetString()))
            return Error("expected_input_id must be a non-empty string");

        var container = GetRunCapstoneContainer();
        if (container?.CurrentCapstoneScreen is not NSimpleCardsViewScreen view)
            return Error("No Pandora's Box results screen is open");

        Dictionary<string, object?> playerState;
        try { playerState = BuildPlayerState(player, "overlay", handSelect: null); }
        catch (Exception ex)
        {
            Warn("player.deck", ex);
            return Error("Could not read the local player state for Pandora's Box");
        }

        var observation = ObservePandorasBoxView(view, player, playerState);
        const string reread = "No buttons were pressed. Re-read state for the current input_id.";
        if (observation.Input is not { } input || !string.Equals(input.Id, expected.GetString(), StringComparison.Ordinal))
            return Error($"expected_input_id does not match the current Pandora's Box results screen. {reread}");
        if (observation.Confirm is not { } confirm)
            return Error($"Pandora's Box close is unavailable ({observation.Reason}). {reread}");

        // Even if the release fails to close the screen, this input must never be fired again.
        input.Submitted = true;
        try { confirm.ForceClick(); }
        catch (Exception ex) { Warn("overlay.pandoras_box.close", ex); }

        if (!ReferenceEquals(container.CurrentCapstoneScreen, view))
            return new() { ["status"] = "ok", ["input_id"] = input.Id };

        return Error("Pandora's Box close was submitted, but its exit could not be confirmed. Re-read state.");
    }
}
