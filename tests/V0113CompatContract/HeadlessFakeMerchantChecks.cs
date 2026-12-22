using System.Text.Json;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Models;

namespace STS2_MCP;

public static partial class McpMod
{
    // No UI node exists here: the headless observation must not need one.
    private static void CheckHeadlessFakeMerchant()
    {
        var sync = RunManager.Instance.MerchantSynchronizer;
        var canonical = new FakeMerchant();
        var room = new EventRoom(canonical);
        var run = new RunState { CurrentRoom = room, CurrentMapCoord = (3, 11), CurrentActIndex = 1, TotalFloor = 20 };
        var player = new Player(run) { Gold = 50 };
        run.Players.Add(player);
        run.LocalPlayer = player;
        var relicIds = new[] { "FAKE_MANGO", "FAKE_HAPPY_FLOWER", "FAKE_ANCHOR",
            "FAKE_ORICHALCUM", "FAKE_BLOOD_VIAL", "FAKE_VENERABLE_TEA_SET" };
        var slots = relicIds.Select((id, index) =>
            new MerchantRelicEntry(50 + index, new RelicModel(id), player) { Id = (uint)index }).ToArray();
        var inventory = new MerchantInventory([], slots, [], null) { Player = player };
        var merchant = new FakeMerchant { CanonicalInstance = canonical, Owner = player, Inventory = inventory };
        room.LocalMutableEvent = merchant;
        sync.Inventory = inventory;

        JsonElement Read(string roomId = "room", bool solo = true) =>
            JsonSerializer.SerializeToElement(ObserveHeadlessFakeMerchant(room, run, roomId, solo).State);
        string? Input(JsonElement shop) => shop.GetProperty("input_id").GetString();
        var liveKeys = new FakeMerchantObservation().State.Keys.ToArray();

        var initial = Read();
        Check(liveKeys.All(key => initial.TryGetProperty(key, out _)), "headless fake merchant reports every live input field");
#if SHOP_LOCK_WRONG_TYPE
        Check(Input(initial) == null && initial.GetProperty("purchase_in_flight").ValueKind == JsonValueKind.Null
            && initial.GetProperty("reason").GetString() == "purchase_lock_queue_or_position_unreadable",
            "headless fake merchant fails closed on an unreadable purchase lock");
#else
        var input = Input(initial);
        Check(input != null && initial.GetProperty("phase").GetString() == "ready"
            && initial.GetProperty("room_id").GetString() == "room" && initial.GetProperty("standard_solo").GetBoolean()
            && initial.GetProperty("current_position").GetProperty("col").GetInt32() == 3
            && initial.GetProperty("current_position").GetProperty("row").GetInt32() == 11
            && !initial.GetProperty("purchase_in_flight").GetBoolean()
            && initial.GetProperty("proceed_route").GetString() == "direct" && !initial.TryGetProperty("reason", out _)
            && JsonElement.DeepEquals(initial, Read()), "headless fake merchant is ready with a stable input");

        void Blocked(string phase, string reason, Action change, Action restore, bool solo = true)
        {
            change();
            var state = Read(solo: solo);
            restore();
            Check(liveKeys.All(key => state.TryGetProperty(key, out _)) && Input(state) == null
                && state.GetProperty("phase").GetString() == phase && state.GetProperty("reason").GetString() == reason
                && state.GetProperty("proceed_route").GetString() == "unavailable", "headless fake merchant blocks: " + state);
        }
        void None() { }
        Blocked("combat", "combat_started", () => merchant.StartedFight = true, () => merchant.StartedFight = false);
        Blocked("combat", "combat_started", () => CombatManager.Instance.IsStarting = true, () => CombatManager.Instance.IsStarting = false);
        Blocked("combat", "combat_started", () => CombatManager.Instance.IsInProgress = true, () => CombatManager.Instance.IsInProgress = false);
        Blocked("unavailable", "requires_standard_solo", None, None, solo: false);
        Blocked("loading", "local_event_or_player_not_ready", () => room.LocalMutableEvent = null, () => room.LocalMutableEvent = merchant);
        Blocked("loading", "local_event_or_player_not_ready", () => merchant.Inventory = null, () => merchant.Inventory = inventory);
        Blocked("loading", "local_event_or_player_not_ready", () => run.LocalPlayer = null, () => run.LocalPlayer = player);
        Blocked("unavailable", "local_event_ownership_mismatch", () => merchant.Owner = new Player(run), () => merchant.Owner = player);
        Blocked("unavailable", "local_event_ownership_mismatch",
            () => merchant.CanonicalInstance = new FakeMerchant(), () => merchant.CanonicalInstance = canonical);
        var other = new Player(new RunState()) { Gold = 50 };
        Blocked("unavailable", "local_event_ownership_mismatch",
            () => { run.LocalPlayer = other; merchant.Owner = other; }, () => { run.LocalPlayer = player; merchant.Owner = player; });
        Blocked("unavailable", "local_inventory_mismatch", () => inventory.Player = other, () => inventory.Player = player);
        Blocked("unavailable", "local_inventory_mismatch", () => sync.Inventory = new([], [], [], null), () => sync.Inventory = inventory);
        Blocked("unavailable", "observation_failed", () => sync.FailRead = true, () => sync.FailRead = false);
        Blocked("resolving", "purchase_in_flight", () => inventory.PurchaseActive = true, () => inventory.PurchaseActive = false);
        Blocked("unavailable", "purchase_lock_queue_or_position_unreadable",
            () => run.CurrentMapCoord = null, () => run.CurrentMapCoord = (3, 11));
        Blocked("unavailable", "invalid_inventory_or_player_resources",
            () => inventory.EntriesOverride = slots.Take(5).ToArray(), () => inventory.EntriesOverride = null);
        Blocked("unavailable", "inventory_index_mismatch", () => slots[0].Id = 5, () => slots[0].Id = 0);
        Blocked("unavailable", "invalid_inventory_entry", () => slots[4].Cost = 0, () => slots[4].Cost = 54);
        Check(Input(Read()) == input, "restored headless fake merchant keeps its input");

        Check(Input(Read("another visit")) != input, "another visit changes the headless input");
        player.Creature.CurrentHp--;
        Check(Input(Read()) != input, "changed HP changes the headless input");
        player.Creature.CurrentHp++;
        player.Gold -= slots[0].Cost;
        player.Relics.Add(slots[0].Model!);
        slots[0].Model = null;
        var bought = Read();
        Check(Input(bought) is { } next && next != input && bought.GetProperty("room_id").GetString() == "room"
            && bought.GetProperty("proceed_route").GetString() == "direct", "a sold slot stays ready with a new headless input");
#endif
        sync.Inventory = null;
    }
}
