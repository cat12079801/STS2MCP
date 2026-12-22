using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events.Custom;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private const string FakeMerchantGuard = "expected_fake_merchant_input";

    // The optional POST wait takes a snapshot before dispatch and can poll after it.
    // Those reads must not open a shop before a guard is checked.
    private static Dictionary<string, object?> ReadPassiveGameState()
    {
        bool previous = _passiveRead;
        _passiveRead = true;
        try { return BuildGameState(); }
        finally { _passiveRead = previous; }
    }

    private sealed record FakeMerchantSlot(MerchantRelicEntry Entry, string? RelicId,
        int Price, bool IsStocked, bool CanAfford);

    private sealed class FakeMerchantObservation
    {
        internal readonly Dictionary<string, object?> State = new()
        {
            ["room_id"] = null,
            ["current_position"] = null,
            ["standard_solo"] = null,
            ["phase"] = "unavailable",
            [ShopPurchaseInFlightKey] = null,
            ["proceed_route"] = ShopProceedUnavailable,
            ["input_id"] = null
        };

        internal string? InputId => State["input_id"] as string;
        internal string? Reason => State.GetValueOrDefault("reason") as string;
        internal string? ContentId;
        internal MerchantSynchronizer? Synchronizer;
        internal MerchantInventory? Inventory;
        internal NMerchantInventory? Panel;
        internal FakeMerchantSlot[] Slots = [];
        internal NButton? Open;
        internal NButton? Back;
        internal NButton? Proceed;

        internal FakeMerchantObservation Unavailable(string phase, string reason)
        {
            State["phase"] = phase;
            State["reason"] = reason;
            return this;
        }
    }

    private static void AttachFakeMerchantInput(Dictionary<string, object?> shop, EventRoom room, IRunState run)
    {
        foreach (var (key, value) in ObserveFakeMerchant(room, run).State)
            shop[key] = value;
    }

    // State reads and action dispatch both run on the game thread. Observation leaves the UI as it found it.
    private static FakeMerchantObservation ObserveFakeMerchant(EventRoom room, IRunState run)
    {
        var view = new FakeMerchantObservation();
        var state = view.State;
        try
        {
            var manager = RunManager.Instance;
            var player = LocalContext.GetMe(run);
            var standardSolo = IsStandardSoloRoomInput(run);
            state["standard_solo"] = standardSolo;
            if (run.CurrentMapCoord is { } coord)
                state["current_position"] = new Dictionary<string, object?> { ["col"] = coord.col, ["row"] = coord.row };

            if (!manager.IsInProgress || !ReferenceEquals(run.CurrentRoom, room)
                || room.CanonicalEvent is not FakeMerchant canonical)
                return view.Unavailable("unavailable", "not_current_fake_merchant");

            var merchant = room.LocalMutableEvent as FakeMerchant;
            var inventory = merchant?.Inventory;
            bool localOwner = player != null && ReferenceEquals(player.RunState, run)
                && ReferenceEquals(merchant?.Owner, player);
            ReadInternalStateValue(state, ShopPurchaseInFlightKey,
                () => ReadShopPurchaseInFlight(localOwner && ReferenceEquals(inventory?.Player, player) ? inventory : null),
                "fake_merchant.shop");

            if (merchant?.StartedFight == true || canonical.StartedFight
                || CombatManager.Instance.IsInProgress || CombatManager.Instance.IsStarting
                || player?.Creature.CombatState != null)
                return view.Unavailable("combat", "combat_started");
            // UsePotionAction remains active while the FoulPotion animation awaits, before StartedFight.
            if (manager.IsChangingRooms || manager.ActionQueueSet?.IsEmpty == false
                || manager.ActionExecutor?.CurrentlyRunningAction != null)
                return view.Unavailable("resolving", "room_change_or_action_pending");
            if (!standardSolo)
                return view.Unavailable("unavailable", "requires_standard_solo");
            if (merchant == null || player == null || player.Creature == null)
                return view.Unavailable("loading", "local_event_or_player_not_ready");
            if (!localOwner || !ReferenceEquals(merchant.CanonicalInstance, canonical))
                return view.Unavailable("unavailable", "local_event_ownership_mismatch");

            var eventUi = NRun.Instance?.EventRoom;
            if (!IsInputNodeReady(eventUi) || eventUi!.CustomEventNode is not NFakeMerchant ui
                || !IsInputNodeReady(ui) || !IsInputNodeReady(ui.Inventory) || inventory == null)
                return view.Unavailable("loading", "room_ui_or_inventory_not_ready");
            var panel = ui.Inventory;
            if (!ReferenceEquals(merchant.Node, ui) || !IsDescendantOf(ui, eventUi)
                || !IsDescendantOf(panel, ui))
                return view.Unavailable("unavailable", "event_ui_mismatch");
            state["room_id"] = GetRoomInputId(ui);

            var synchronizer = manager.MerchantSynchronizer;
            if (!ReferenceEquals(inventory.Player, player) || !ReferenceEquals(panel.Inventory, inventory)
                || !ReferenceEquals(synchronizer.GetLocalInventory(), inventory))
                return view.Unavailable("unavailable", "local_inventory_mismatch");
            if (state[ShopPurchaseInFlightKey] is true)
                return view.Unavailable("resolving", "purchase_in_flight");
            if (state[ShopPurchaseInFlightKey] is not false || manager.ActionQueueSet?.IsEmpty != true
                || manager.ActionExecutor == null || state["current_position"] == null)
                return view.Unavailable("unavailable", "purchase_lock_queue_or_position_unreadable");

            Control foreground = panel.IsOpen ? panel : ui;
            if (!ReferenceEquals(ActiveScreenContext.Instance.GetCurrentScreen(), foreground)
                || !IsActiveInputNode(foreground) || ReadInputCoverReason() != null || IsMapScreenOpenOrVisible()
                || NTargetManager.Instance is not { IsInSelection: false }
                || ReadActiveHotkeyBlock() is { } block && !IsDescendantOf(foreground, block))
                return view.Unavailable("unavailable", "foreground_or_input_blocked");

            string route;
            if (panel.IsOpen)
            {
                var back = panel.GetNodeOrNull<NBackButton>("%BackButton");
                if (!IsRoomControlReady(back, panel))
                    return view.Unavailable("unavailable", "inventory_back_unavailable");
                view.Back = back;
                route = ShopProceedViaInventory;
            }
            else
            {
                var open = ui.MerchantButton;
                var proceed = ui.GetNodeOrNull<NProceedButton>("%ProceedButton");
                if (!IsRoomControlReady(open, ui) || !IsRoomControlReady(proceed, ui))
                    return view.Unavailable("unavailable", "merchant_or_proceed_button_unavailable");
                view.Open = open;
                view.Proceed = proceed;
                route = ShopProceedDirect;
            }

            if (ReadFakeMerchantSlots(inventory, player, out var slots) is { } invalid)
                return view.Unavailable("unavailable", invalid);
            var contentId = FakeMerchantContentId(state, run, player, merchant, slots);
            var inputId = FakeMerchantInputId(contentId, route);

            view.ContentId = contentId;
            view.Synchronizer = synchronizer;
            view.Inventory = inventory;
            view.Panel = panel;
            view.Slots = slots;
            state["phase"] = "ready";
            state["proceed_route"] = route;
            state["input_id"] = inputId;
            return view;
        }
        catch (Exception ex)
        {
            Warn("fake_merchant.shop.input", ex);
            return view.Unavailable("unavailable", "observation_failed");
        }
    }

    // The headless game has no event UI, foreground or buttons to observe. The action queue, room changes, the run in
    // progress and the player's combat state do exist, but are not read: the host runs the game until it has settled
    // before it reads. Ownership and the six slots are checked as in ObserveFakeMerchant.
    private static FakeMerchantObservation ObserveHeadlessFakeMerchant(EventRoom room, IRunState run,
        string roomId, bool standardSolo)
    {
        var view = new FakeMerchantObservation();
        var state = view.State;
        try
        {
            state["room_id"] = roomId;
            state["standard_solo"] = standardSolo;
            if (run.CurrentMapCoord is { } coord)
                state["current_position"] = new Dictionary<string, object?> { ["col"] = coord.col, ["row"] = coord.row };

            var player = LocalContext.GetMe(run);
            var merchant = room.LocalMutableEvent as FakeMerchant;
            var inventory = merchant?.Inventory;
            ReadInternalStateValue(state, ShopPurchaseInFlightKey, () => ReadShopPurchaseInFlight(inventory),
                "fake_merchant.shop");

            if (merchant?.StartedFight == true || CombatManager.Instance.IsInProgress || CombatManager.Instance.IsStarting)
                return view.Unavailable("combat", "combat_started");
            if (!standardSolo)
                return view.Unavailable("unavailable", "requires_standard_solo");
            if (merchant == null || inventory == null || player == null || player.Creature == null)
                return view.Unavailable("loading", "local_event_or_player_not_ready");
            if (!ReferenceEquals(player.RunState, run) || !ReferenceEquals(merchant.Owner, player)
                || !ReferenceEquals(merchant.CanonicalInstance, room.CanonicalEvent))
                return view.Unavailable("unavailable", "local_event_ownership_mismatch");
            if (!ReferenceEquals(inventory.Player, player)
                || !ReferenceEquals(RunManager.Instance.MerchantSynchronizer.GetLocalInventory(), inventory))
                return view.Unavailable("unavailable", "local_inventory_mismatch");
            if (state[ShopPurchaseInFlightKey] is true)
                return view.Unavailable("resolving", "purchase_in_flight");
            if (state[ShopPurchaseInFlightKey] is not false || state["current_position"] == null)
                return view.Unavailable("unavailable", "purchase_lock_queue_or_position_unreadable");
            if (ReadFakeMerchantSlots(inventory, player, out var slots) is { } invalid)
                return view.Unavailable("unavailable", invalid);

            var contentId = FakeMerchantContentId(state, run, player, merchant, slots);
            var inputId = FakeMerchantInputId(contentId, ShopProceedDirect);
            view.ContentId = contentId;
            view.Slots = slots;
            state["phase"] = "ready";
            state["proceed_route"] = ShopProceedDirect;
            state["input_id"] = inputId;
            return view;
        }
        catch (Exception ex)
        {
            Warn("fake_merchant.shop.input", ex);
            return view.Unavailable("unavailable", "observation_failed");
        }
    }

    // Returns the reason when the six slots or the player's resources are not a consistent, purchasable view.
    private static string? ReadFakeMerchantSlots(MerchantInventory inventory, Player player, out FakeMerchantSlot[] slots)
    {
        slots = [];
        var all = inventory.AllEntries;
        var relics = inventory.RelicEntries;
        if (all.Count != 6 || relics.Count != all.Count || player.Gold < 0 || player.Creature.IsDead)
            return "invalid_inventory_or_player_resources";
        var read = new FakeMerchantSlot[all.Count];
        var stockedIds = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < read.Length; index++)
        {
            var entry = relics[index];
            if (!ReferenceEquals(all[index], entry) || entry.Id != (uint)index
                || !ReferenceEquals(entry.Player, player))
                return "inventory_index_mismatch";
            var slot = new FakeMerchantSlot(entry, entry.Model?.Id.Entry,
                entry.Cost, entry.IsStocked, entry.EnoughGold);
            if (slot.Price <= 0 || slot.CanAfford != (slot.Price <= player.Gold)
                || (slot.IsStocked ? string.IsNullOrWhiteSpace(slot.RelicId) || !stockedIds.Add(slot.RelicId)
                    : slot.RelicId != null))
                return "invalid_inventory_entry";
            read[index] = slot;
        }
        slots = read;
        return null;
    }

    // Digest only visible values. The content digest also lets us recheck an open/close
    // operation when the route is the only expected difference.
    private static string FakeMerchantContentId(Dictionary<string, object?> state, IRunState run, Player player,
        FakeMerchant merchant, FakeMerchantSlot[] slots) => FakeMerchantDigest(new
        {
            Room = state["room_id"], Position = state["current_position"], Player = player.NetId,
            Character = player.Character.Id.Entry, Act = run.CurrentActIndex, Floor = run.TotalFloor,
            StandardSolo = state["standard_solo"], StartedFight = merchant.StartedFight, InCombat = false,
            PurchaseInFlight = state[ShopPurchaseInFlightKey],
            Gold = player.Gold, Hp = player.Creature.CurrentHp, MaxHp = player.Creature.MaxHp,
            Relics = player.Relics.Select(relic => relic.Id.Entry).ToArray(),
            Slots = slots.Select((slot, index) => new
            {
                Index = index, slot.RelicId, Category = "relic", slot.Price, slot.IsStocked, slot.CanAfford
            }).ToArray()
        });

    private static string FakeMerchantInputId(string contentId, string route) =>
        FakeMerchantDigest(new { ContentId = contentId, Route = route });

    private static string FakeMerchantDigest<T>(T value) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    private static bool SameFakeMerchantAfterToggle(FakeMerchantObservation before, FakeMerchantObservation after,
        string route) =>
        after.InputId != null && Equals(after.State["proceed_route"], route)
        && before.ContentId == after.ContentId && ReferenceEquals(before.Panel, after.Panel)
        && ReferenceEquals(before.Inventory, after.Inventory) && ReferenceEquals(before.Synchronizer, after.Synchronizer)
        && before.Slots.Select(slot => slot.Entry).SequenceEqual(after.Slots.Select(slot => slot.Entry),
            ReferenceEqualityComparer.Instance);

    private static Dictionary<string, object?> ExecuteFakeMerchantAction(Player player, string action,
        Dictionary<string, JsonElement> data, JsonElement expected)
    {
        if (expected.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(expected.GetString()))
            return Error($"{FakeMerchantGuard} must be a non-empty string");
        if (data.Keys.Any(key => key != FakeMerchantGuard && key.StartsWith("expected_", StringComparison.Ordinal)))
            return Error($"{FakeMerchantGuard} cannot be combined with other expected inputs");
        var run = player.RunState;
        if (run.CurrentRoom is not EventRoom { CanonicalEvent: FakeMerchant } room)
            return Error("Fake merchant is not the current room");

        bool purchase = action == "shop_purchase";
        int index = -1;
        if (purchase && (!data.TryGetValue("index", out var value) || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt32(out index) || data.ContainsKey("item_index")))
            return Error("Guarded fake merchant purchase requires an integer index");

        var view = ObserveFakeMerchant(room, run);
        if (view.InputId == null)
            return Error($"Fake merchant input is unavailable ({view.Reason}); re-read state");
        if (view.InputId != expected.GetString())
            return Error("Fake merchant input changed; re-read state");

        var inputId = view.InputId;
        Dictionary<string, object?> response;
        if (purchase)
        {
            if (index < 0 || index >= view.Slots.Length)
                return Error($"Fake merchant item index {index} out of range");
            var slot = view.Slots[index];
            if (!slot.IsStocked || !slot.CanAfford)
                return Error("Fake merchant item is sold out or unaffordable");

            if (view.Open is { } open)
            {
                open.ForceClick();
                var opened = ObserveFakeMerchant(room, run);
                if (!SameFakeMerchantAfterToggle(view, opened, ShopProceedViaInventory))
                    return Error("Fake merchant input changed while opening the inventory; re-read state");
                view = opened;
            }

            response = BuildShopPurchaseResult(view.Synchronizer!.PurchaseLocalEntry(slot.Entry), slot.Price);
            if (response.GetValueOrDefault("status") is not "ok")
                return response;
            response["index"] = index;
            response["relic_id"] = slot.RelicId;
            response["price"] = slot.Price;
        }
        else
        {
            if (view.Back is { } back)
            {
                back.ForceClick();
                var closed = ObserveFakeMerchant(room, run);
                if (!SameFakeMerchantAfterToggle(view, closed, ShopProceedDirect))
                    return Error("Fake merchant input changed while closing the inventory; re-read state");
                view = closed;
            }

            view.Proceed!.ForceClick();
            response = new() { ["status"] = "ok", ["message"] = "Proceeding from fake merchant" };
        }

        response["action"] = action;
        response["input_id"] = inputId;
        return response;
    }
}
