using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Nodes.TreasureRooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static readonly ConditionalWeakTable<NTreasureRoom, string> TreasureRoomIds = new();

    private sealed record TreasureOffer(int Index, RelicModel Model, NTreasureRoomRelicHolder Holder);

    private sealed class TreasureObservation
    {
        internal readonly Dictionary<string, object?> State = new()
        {
            ["phase"] = "loading",
            ["room_id"] = null,
            ["game_mode"] = null,
            ["chest_visible"] = null,
            ["chest_enabled"] = null,
            ["can_open"] = null,
            ["can_proceed"] = null,
            ["proceed_is_skip"] = null,
            ["candidates_complete"] = null,
            [TreasureEmptyChestKey] = null,
            [TreasurePickRoundKey] = null,
            ["input_id"] = null
        };

        internal NTreasureButton? Open;
        internal NProceedButton? Proceed;
        internal NProceedButton? Skip;
        internal List<TreasureOffer>? Offers;
        internal TreasureRoomRelicSynchronizer? Bidding;

        internal TreasureObservation Wait(string phase, string reason)
        {
            State["phase"] = phase;
            State["message"] = reason;
            return this;
        }

        internal TreasureObservation Ready(string phase, ulong playerId)
        {
            State["phase"] = phase;
            // Bind to this UI instance and the ordered, public inputs for the local player.
            // Neither the room ID nor the digest encodes unopened contents.
            State["input_id"] = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Room = State["room_id"], Mode = State["game_mode"], Player = playerId, Phase = phase,
                Round = State[TreasurePickRoundKey], Skip = State["proceed_is_skip"],
                Offers = Offers?.Select(o => new { o.Index, Id = o.Model.Id.Entry }).ToArray()
            })));
            return this;
        }
    }

    private static TreasureObservation ObserveTreasure(TreasureRoom room, IRunState runState)
    {
        var view = new TreasureObservation();
        var state = view.State;
        try
        {
            state["game_mode"] = runState.GameMode.ToString();
            if (!ReferenceEquals(runState.CurrentRoom, room))
                return view.Wait("unknown", "Treasure is no longer the current room");

            // NRun.TreasureRoom refers to CurrentScene. NTreasureRoom.Create binds that scene to _room.
            var ui = NRun.Instance?.TreasureRoom;
            if (ui == null || !IsLiveNode(ui) || !ui.IsInsideTree() || !ui.IsNodeReady())
                return view.Wait("loading", "Treasure room UI is not ready");
            if (!ReferenceEquals(ReadDeclaredStateField<TreasureRoom>(ui, typeof(NTreasureRoom), "_room"), room))
                return view.Wait("loading", "Treasure room UI belongs to a different room");

            state["room_id"] = TreasureRoomIds.GetValue(ui, _ => Guid.NewGuid().ToString("N"));
            var chest = ui.GetNodeOrNull<NTreasureButton>("%Chest");
            var proceed = ui.ProceedButton;
            bool? chestVisible = null;
            bool? chestEnabled = null;
            if (IsLiveNode(chest))
            {
                state["chest_visible"] = chestVisible = IsNodeVisible(chest);
                state["chest_enabled"] = chestEnabled = chest!.IsEnabled;
            }
            if (IsLiveNode(proceed))
            {
                state["can_proceed"] = proceed.IsEnabled;
                state["proceed_is_skip"] = proceed.IsSkip;
            }

            // EnterInternal installs the UI before awaiting AfterRoomEntered. It assigns _runState
            // immediately before BeginRelicPicking (also for a suppressed, empty chest).
            var initializedRun = ReadDeclaredStateField<IRunState?>(room, typeof(TreasureRoom), "_runState", () => null);
            if (initializedRun == null || RunManager.Instance.IsChangingRooms)
            {
                state["can_open"] = false;
                return view.Wait("loading", "Treasure room entry is still resolving");
            }
            if (!ReferenceEquals(initializedRun, runState))
                return view.Wait("unknown", "Treasure room belongs to a different run");

            if (NModalContainer.Instance?.OpenModal != null || IsMapScreenOpenOrVisible()
                || !ActiveScreenContext.Instance.IsCurrent(ui) || !IsNodeVisible(ui)
                || (Engine.GetMainLoop() is SceneTree tree && IsAnyFtueVisible(tree.Root)))
            {
                state["can_open"] = false;
                return view.Wait("unknown", "Treasure room is covered by another screen");
            }

            var player = LocalContext.GetMe(runState);
            var collection = ui.GetNodeOrNull<NTreasureRoomRelicCollection>("%RelicCollection");
            if (chest == null || chestEnabled == null || !IsLiveNode(proceed) ||
                collection == null || !IsLiveNode(collection) || player == null)
                return view.Wait("unknown", "Treasure buttons, relic collection, or local player are unavailable");

            bool collectionOpen = ReadDeclaredStateField<bool>(ui, typeof(NTreasureRoom), "_isRelicCollectionOpen");
            var finished = collection.RelicPickingFinished();
            if (finished.IsCanceled || finished.IsFaulted)
                return view.Wait("unknown", "Treasure relic picking did not finish successfully");

            if (!collectionOpen && !finished.IsCompleted && chestVisible == true && chestEnabled == true)
            {
                view.Open = chest;
                state["can_open"] = true;
                state["candidates_complete"] = false;
                return view.Ready("closed", player.NetId);
            }

            state["can_open"] = false;
            state["candidates_complete"] = false;
            if (finished.IsCompletedSuccessfully || (collectionOpen && IsNodeVisible(collection)))
                state[TreasureEmptyChestKey] = ReadDeclaredStateField<bool>(
                    collection, typeof(NTreasureRoomRelicCollection), "_isEmptyChest");

            if (finished.IsCompletedSuccessfully && !collectionOpen && !proceed.IsSkip
                && proceed.IsEnabled && IsNodeVisible(proceed))
            {
                view.Proceed = proceed;
                return view.Ready("finished", player.NetId);
            }

            // Read CurrentRelics only while the collection is presented. It is populated before
            // the chest opens and changes before AnimateRelicAwards has finished rebinding holders.
            if (finished.IsCompleted || !collectionOpen || !IsNodeVisible(collection) || state[TreasureEmptyChestKey] is true)
                return view.Wait("resolving", "Waiting for treasure room input");

            var sync = RunManager.Instance.TreasureRoomRelicSynchronizer;
            var currentRelics = sync.CurrentRelics;
            if (currentRelics == null)
                return view.Wait("resolving", "Treasure relic awards are resolving");

            int round = ReadDeclaredStateField<int>(sync, typeof(TreasureRoomRelicSynchronizer), "_currentRound");
            int rounds = ReadDeclaredStateField<int>(sync, typeof(TreasureRoomRelicSynchronizer), "_rounds");
            if (round < 0 || round >= rounds)
                return view.Wait("unknown", "Treasure pick round is out of range");

            ulong openedTicks = ReadDeclaredStateField<ulong>(collection, typeof(NTreasureRoomRelicCollection), "_openedTicks");
            var offers = ReadTreasureOffers(collection.HoldersInUse, currentRelics, Time.GetTicksMsec() - openedTicks > 200);
            if (offers == null)
                return view.Wait("resolving", "Treasure holders are incomplete or cannot be pressed");

            view.Bidding = sync;
            // GetPlayerVote includes the locally predicted vote, before its network round trip.
            if (sync.GetPlayerVote(player) is { voteReceived: true })
                return view.Wait("resolving", "The local treasure choice has already been submitted");

            state["relics"] = offers.Select(o => BuildRelicCandidate(o.Model, o.Index, "treasure")).ToList();
            view.Offers = offers;
            if (proceed.IsSkip && proceed.IsEnabled && IsNodeVisible(proceed))
                view.Skip = proceed;
            state[TreasurePickRoundKey] = round;
            state["candidates_complete"] = true;
            return view.Ready("offered", player.NetId);
        }
        catch (Exception ex)
        {
            RecordInternalStateFailure(state, "observation", ex, "treasure");
            // Never dispatch on a partially constructed observation.
            view.Open = null;
            view.Offers = null;
            view.Proceed = null;
            view.Skip = null;
            view.Bidding = null;
            state.Remove("relics");
            state["input_id"] = null;
            state["can_open"] = null;
            state["candidates_complete"] = null;
            state[TreasurePickRoundKey] = null;
            return view.Wait("unknown", "Could not read treasure room input");
        }
    }

    private static List<TreasureOffer>? ReadTreasureOffers(IReadOnlyList<NTreasureRoomRelicHolder> holders,
        IReadOnlyList<RelicModel> currentRelics, bool pastInputDelay)
    {
        if (!pastInputDelay || holders.Count == 0 || holders.Count != currentRelics.Count)
            return null;

        var offers = new List<TreasureOffer>(holders.Count);
        var indices = new HashSet<int>();
        foreach (var holder in holders)
        {
            if (holder == null || !IsNodeVisible(holder) || !holder.IsEnabled
                || holder.MouseFilter == Control.MouseFilterEnum.Ignore)
                return null;

            int index = holder.Index;
            var relicNode = holder.Relic;
            if (index < 0 || index >= currentRelics.Count || !indices.Add(index) || !IsNodeVisible(relicNode)
                || relicNode?.Model is not { } model || !ReferenceEquals(model, currentRelics[index]))
                return null;
            offers.Add(new(index, model, holder));
        }
        return offers;
    }

    private static Dictionary<string, object?> BuildTreasureState(TreasureRoom room, RunState runState,
        bool includeBids = false)
    {
        var view = ObserveTreasure(room, runState);
        var state = view.State;
        if (includeBids)
        {
            state["is_bidding_phase"] = view.Bidding != null;
            if (view.Bidding is { } sync)
            {
                ReadInternalStateValue(state, "bids", () => runState.Players.Select(player =>
                {
                    var vote = sync.GetPlayerVote(player);
                    bool voted = vote?.voteReceived == true;
                    return new Dictionary<string, object?>
                    {
                        ["player"] = SafeGetText(() => player.Character.Title),
                        ["is_local"] = LocalContext.IsMe(player),
                        ["voted"] = voted,
                        ["vote_relic_index"] = voted ? vote!.index : null
                    };
                }).ToList(), "treasure");
                state["all_bid"] = state["bids"] is List<Dictionary<string, object?>> bids
                    ? bids.All(b => b["voted"] is true) : null;
            }
        }
        return state;
    }

    private static Dictionary<string, object?> ExecuteTreasureAction(IRunState runState, string action,
        Dictionary<string, JsonElement> data)
    {
        bool guarded = data.TryGetValue("expected_treasure_input", out var expected);
        if (guarded && (expected.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(expected.GetString())))
            return Error("expected_treasure_input must be a non-empty string");
        if (runState.CurrentRoom is not TreasureRoom room)
            return Error("Treasure is not the current room");

        var view = ObserveTreasure(room, runState);
        var input = view.State["input_id"] as string;
        if (guarded && (input == null || input != expected.GetString()))
            return Error("Treasure input changed; read current state before acting");

        TreasureOffer? offer = null;
        NButton? button;
        if (action == "claim_treasure_relic")
        {
            if (!TryGetIntParam(data, out int index, "index", "relic_index"))
                return MissingIntParam("relic index", "index", "relic_index");
            offer = view.Offers?.Find(o => o.Index == index);
            button = offer?.Holder;
        }
        else if (action == "open_treasure_chest")
        {
            button = view.Open;
        }
        else if (action == "proceed")
        {
            // An explicit input ID authorizes only normal exit. Unguarded proceed still allows
            // the game's Skip button for manual play.
            button = view.Proceed ?? (guarded ? null : view.Skip);
        }
        else
        {
            return Error($"Unknown treasure action: {action}");
        }

        if (input == null || button == null)
            return Error(view.State.GetValueOrDefault("message") as string ?? "Requested treasure input is unavailable");

        var response = new Dictionary<string, object?>
        {
            ["status"] = "ok",
            ["action"] = action,
            ["input_id"] = input,
            ["message"] = action switch
            {
                "open_treasure_chest" => "Opening treasure chest",
                "claim_treasure_relic" => "Claiming treasure relic",
                _ => view.Skip == button ? "Skipping treasure relic" : "Proceeding from treasure room"
            }
        };
        if (offer != null)
        {
            response["index"] = offer.Index;
            response["relic_id"] = offer.Model.Id.Entry;
        }
        button.ForceClick();
        return response;
    }
}
