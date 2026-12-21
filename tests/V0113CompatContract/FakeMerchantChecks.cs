using System.Text.Json;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void CheckFakeMerchant()
    {
        var manager = RunManager.Instance;
        var sync = manager.MerchantSynchronizer;
        var canonical = new FakeMerchant();
        var room = new EventRoom(canonical);
        var run = new RunState { CurrentRoom = room, CurrentMapCoord = (3, 11), CurrentActIndex = 2, TotalFloor = 39 };
        var player = new Player(run) { Gold = 50 };
        run.Players.Add(player);
        run.LocalPlayer = player;
        var relicIds = new[] { "FAKE_MANGO", "FAKE_HAPPY_FLOWER", "FAKE_ANCHOR",
            "FAKE_ORICHALCUM", "FAKE_BLOOD_VIAL", "FAKE_VENERABLE_TEA_SET" };
        var slots = relicIds.Select((id, index) =>
            new MerchantRelicEntry(50 + index, new RelicModel(id), player) { Id = (uint)index }).ToArray();
        var inventory = new MerchantInventory([], slots, [], null) { Player = player };
        var panel = new NMerchantInventory { Inventory = inventory };
        var back = panel.BackButton!;
        var ui = new NFakeMerchant(panel);
        var open = ui.MerchantButton;
        var proceed = ui.ProceedButton;
        var eventUi = new NEventRoom { CustomEventNode = ui };
        eventUi.Children.Add(ui);
        ui.Children.AddRange([panel, open, proceed]);
        panel.Children.Add(back);
        NEventRoom.Instance = eventUi;
        NRun.Instance = new() { EventRoom = eventUi };
        var merchant = new FakeMerchant { CanonicalInstance = canonical, Owner = player, Node = ui, Inventory = inventory };
        room.LocalMutableEvent = merchant;
        sync.Inventory = inventory;
        var active = ActiveScreenContext.Instance;

        void ShowInventory(bool isOpen)
        {
            panel.IsOpen = isOpen;
            active.Current = isOpen ? panel : ui;
            open.IsEnabled = proceed.IsEnabled = !isOpen;
            back.IsEnabled = isOpen;
        }
        ShowInventory(false);
        open.OnPressed = () => ShowInventory(true);
        back.OnPressed = () => ShowInventory(false);
        proceed.OnPressed = () => MapVisible = true;

        JsonElement Read() => JsonSerializer.SerializeToElement(BuildFakeMerchantState(room, run)).GetProperty("shop");
        string? Input(JsonElement shop) => shop.GetProperty("input_id").GetString();
        Dictionary<string, JsonElement> Guard(object? token, object? index = null)
        {
            var data = new Dictionary<string, JsonElement> { [FakeMerchantGuard] = JsonSerializer.SerializeToElement(token) };
            if (index != null)
                data["index"] = JsonSerializer.SerializeToElement(index);
            return data;
        }
        static bool Ok(Dictionary<string, object?> response) => Equals(response["status"], "ok");
        bool Buy(object? token, object? index = null) => Ok(ExecuteShopPurchase(player, Guard(token, index)));
        bool Exit(object? token) => Ok(ExecuteProceed(player, Guard(token)));

        var initial = Read();
        var direct = Input(initial);
        Check(initial.GetProperty("standard_solo").GetBoolean()
            && initial.GetProperty("current_position").GetProperty("col").GetInt32() == 3
            && initial.GetProperty("current_position").GetProperty("row").GetInt32() == 11
            && initial.GetProperty("items").GetArrayLength() == 6
            && initial.GetProperty("can_proceed").GetBoolean()
            && JsonElement.DeepEquals(initial, Read()) && open.Presses == 0, "passive reads expose the current position and leave the panel closed");

        TestGameState = () => BuildFakeMerchantState(room, run);
        _passiveRead = false;
        var waitState = ReadPassiveGameState();
        Check(!_passiveRead && open.Presses == 0 && JsonElement.DeepEquals(initial,
            JsonSerializer.SerializeToElement(waitState["shop"])), "guarded wait's state reader preserves the panel and restores the read mode");
        _passiveRead = true;
        TestGameState = null;

#if SHOP_LOCK_WRONG_TYPE
        Check(direct == null && initial.GetProperty("purchase_in_flight").ValueKind == JsonValueKind.Null
            && initial.GetProperty("unavailable_reasons").TryGetProperty("purchase_in_flight", out _)
            && !Buy("stale", 0) && !Exit("stale") && open.Presses == 0 && proceed.Presses == 0,
            "wrong purchase lock type fails closed with a reason");
#else
        var roomId = initial.GetProperty("room_id").GetString();
        Check(direct != null && roomId != null && initial.GetProperty("phase").GetString() == "ready"
            && !initial.GetProperty("purchase_in_flight").GetBoolean()
            && initial.GetProperty("proceed_route").GetString() == "direct", "direct ready input");
        foreach (var token in new object?[] { null, "", " ", 2, true, "stale" })
            Check(!Buy(token, 0) && !Exit(token), "malformed or stale guard");
        foreach (var index in new object?[] { null, "0", true, 0.1, JsonSerializer.Deserialize<JsonElement>("1.0"), -1, 6, long.MaxValue })
            Check(!Buy(direct, index), "guarded purchase requires an in-range integer");
        var mixed = Guard(direct, 0);
        mixed["expected_treasure_input"] = JsonSerializer.SerializeToElement("treasure");
        Check(!Ok(ExecuteShopPurchase(player, mixed)) && !Ok(ExecuteProceed(player, mixed))
            && !Buy(direct, 1) && open.Presses == 0 && proceed.Presses == 0,
            "competing guards and insufficient gold refuse before a click");

        void Blocked(string phase, Action change, Action restore)
        {
            var presses = (open.Presses, back.Presses, proceed.Presses);
            change();
            var state = Read();
            Check(state.GetProperty("phase").GetString() == phase && Input(state) == null
                && state.GetProperty("proceed_route").GetString() == "unavailable"
                && !Buy(direct, 0) && !Exit(direct) && presses == (open.Presses, back.Presses, proceed.Presses),
                "blocked fake merchant has no valid input or click: " + state);
            restore();
        }
        Blocked("loading", () => room.LocalMutableEvent = null, () => room.LocalMutableEvent = merchant);
        Blocked("loading", () => panel.Live = false, () => panel.Live = true);
        Blocked("unavailable", () => merchant.Owner = new Player(run), () => merchant.Owner = player);
        Blocked("unavailable", () => merchant.Node = new NFakeMerchant(panel), () => merchant.Node = ui);
        Blocked("unavailable", () => panel.Inventory = null, () => panel.Inventory = inventory);
        Blocked("unavailable", () => sync.Inventory = new([], [], [], null), () => sync.Inventory = inventory);
        Blocked("unavailable", () => sync.FailRead = true, () => sync.FailRead = false);
        Blocked("unavailable", () => slots[0].Id = 5, () => slots[0].Id = 0);
        Blocked("unavailable", () => inventory.EntriesOverride = slots.Reverse().ToArray(), () => inventory.EntriesOverride = null);
        Blocked("unavailable", () => inventory.EntriesOverride = slots.Take(5).ToArray(), () => inventory.EntriesOverride = null);
        Blocked("unavailable", () => run.IsCustomGame = true, () => run.IsCustomGame = false);
        Blocked("unavailable", () => manager.NetService!.Type = NetGameType.Multiplayer,
            () => manager.NetService!.Type = NetGameType.Singleplayer);
        Blocked("unavailable", () => run.CurrentMapCoord = null, () => run.CurrentMapCoord = (3, 11));
        Blocked("unavailable", () => active.Current = new NRewardsScreen(), () => active.Current = ui);
        Blocked("unavailable", () => TestInputCover = "modal", () => TestInputCover = null);
        Blocked("unavailable", () => TestHotkeyBlock = new ShopNode(), () => TestHotkeyBlock = null);
        Blocked("unavailable", () => NTargetManager.Instance.IsInSelection = true, () => NTargetManager.Instance.IsInSelection = false);
        Blocked("unavailable", () => open.IsEnabled = false, () => open.IsEnabled = true);
        Blocked("resolving", () => manager.IsChangingRooms = true, () => manager.IsChangingRooms = false);
        Blocked("resolving", () => manager.ActionQueueSet!.IsEmpty = false, () => manager.ActionQueueSet!.IsEmpty = true);
        Blocked("resolving", () => manager.ActionExecutor!.CurrentlyRunningAction = new object(),
            () => manager.ActionExecutor!.CurrentlyRunningAction = null);
        Blocked("resolving", () => inventory.PurchaseActive = true, () => inventory.PurchaseActive = false);
        Blocked("combat", () => CombatManager.Instance.IsStarting = true, () => CombatManager.Instance.IsStarting = false);
        Blocked("combat", () => CombatManager.Instance.IsInProgress = true, () => CombatManager.Instance.IsInProgress = false);
        Blocked("combat", () =>
        {
            merchant.StartedFight = true;
            var shop = Read();
            Check(shop.GetProperty("items").GetArrayLength() == 0 && shop.GetProperty("can_proceed").GetBoolean(),
                "preserve legacy post-fight fields");
        }, () => merchant.StartedFight = false);

        player.Creature.CurrentHp--;
        Check(Input(Read()) != direct && !Buy(direct, 0), "changed HP invalidates the old input");
        player.Creature.CurrentHp++;
        slots[4].Cost++;
        Check(Input(Read()) != direct && !Exit(direct), "changed price in another slot invalidates exit");
        slots[4].Cost--;
        var rewards = new NRewardsScreen();
        var rewardsProceed = new NProceedButton { IsEnabled = true };
        rewards.Children.Add(rewardsProceed);
        var normalPanel = new NMerchantInventory { Inventory = inventory };
        var normalShop = new NMerchantRoom { Inventory = normalPanel };
        NMerchantRoom.Instance = normalShop;
        run.CurrentRoom = new MerchantRoom();
        NOverlayStack.Instance.Top = rewards;
        Check(!Buy(direct, 0) && !Exit(direct) && rewardsProceed.Presses == 0 && !normalPanel.IsOpen,
            "fake merchant guard never dispatches to shop or rewards");
        var stalePotionInput = new Dictionary<string, JsonElement> { ["expected_input_id"] = JsonSerializer.SerializeToElement("stale") };
        Check(!Ok(ExecuteProceed(player, stalePotionInput)) && rewardsProceed.Presses == 0,
            "an unmatched potion input never falls through to unguarded reward proceed");
        Check(Ok(ExecuteProceed(player, [])) && rewardsProceed.Presses == 1, "unguarded rewards proceed still works");
        NOverlayStack.Instance.Top = null;
        sync.Purchase = entry => Task.FromResult(ReferenceEquals(entry, slots[0]));
        Check(Ok(ExecuteShopPurchase(player, new() { ["item_index"] = JsonSerializer.SerializeToElement("0") }))
            && normalPanel.IsOpen, "unguarded normal shop still accepts its purchase alias");
        NMerchantRoom.Instance = null;
        run.CurrentRoom = new RestSiteRoom();
        var rest = new NRestSiteRoom();
        rest.ProceedButton.IsEnabled = true;
        NRestSiteRoom.Instance = rest;
        Check(!Exit(direct) && rest.ProceedButton.Presses == 0
            && Ok(ExecuteProceed(player, [])) && rest.ProceedButton.Presses == 1,
            "fake merchant guard refuses rest site; unguarded proceed works");
        NRestSiteRoom.Instance = null;
        run.CurrentRoom = room;

        active.Current = ui;
        Check(Exit(direct) && proceed.Presses == 1 && open.Presses == 0 && back.Presses == 0
            && MapVisible && !Exit(direct), "direct exit clicks only proceed and a map cover refuses replay");
        MapVisible = false;

        int purchases = 0;
        sync.Purchase = entry =>
        {
            purchases++;
            Check(ReferenceEquals(entry, slots[0]) && panel.IsOpen, "purchase uses exactly the observed opened-panel entry");
            player.Gold -= slots[0].Cost;
            player.Relics.Add(slots[0].Model!);
            slots[0].Model = null;
            return Task.FromResult(true);
        };
        open.OnPressed = () =>
        {
            ShowInventory(true);
            player.Gold++;
        };
        Check(!Buy(direct, 0) && open.Presses == 1 && purchases == 0, "resource change while opening stops purchase");
        player.Gold--;
        ShowInventory(false);
        open.OnPressed = () =>
        {
            ShowInventory(true);
            inventory.PurchaseActive = true;
        };
        Check(!Buy(direct, 0) && purchases == 0, "purchase lock change while opening stops purchase");
        inventory.PurchaseActive = false;
        ShowInventory(false);
        open.OnPressed = () => { };
        Check(!Buy(direct, 0) && purchases == 0, "panel must actually open");
        open.OnPressed = () => ShowInventory(true);

        var receipt = ExecuteShopPurchase(player, Guard(direct, 0));
        var opened = Read();
        var openedId = Input(opened);
        var sold = opened.GetProperty("items")[0];
        Check(Ok(receipt) && Equals(receipt["action"], "shop_purchase") && Equals(receipt["input_id"], direct)
            && Equals(receipt["index"], 0) && Equals(receipt["relic_id"], "FAKE_MANGO") && Equals(receipt["price"], 50)
            && receipt["purchase_completed"] is true && receipt["purchase_success"] is true && purchases == 1
            && !sold.GetProperty("is_stocked").GetBoolean() && !sold.TryGetProperty("relic_id", out _)
            && !opened.GetProperty("can_proceed").GetBoolean() && openedId != null && openedId != direct
            && opened.GetProperty("room_id").GetString() == roomId
            && opened.GetProperty("proceed_route").GetString() == "close_inventory_then_proceed"
            && !Buy(direct, 0) && !Buy(openedId, 0) && purchases == 1, "purchase and post-purchase input preserve route, stock and settlement contracts");

        player.Gold = slots[1].Cost;
        var nextId = Input(Read());
        var pending = new TaskCompletionSource<bool>();
        sync.Purchase = entry =>
        {
            Check(ReferenceEquals(entry, slots[1]), "the open panel uses the requested slot");
            purchases++;
            inventory.PurchaseActive = true;
            return pending.Task;
        };
        var submission = ExecuteShopPurchase(player, Guard(nextId, 1));
        Check(Ok(submission) && Equals(submission["input_id"], nextId) && Equals(submission["relic_id"], "FAKE_HAPPY_FLOWER")
            && submission["purchase_completed"] is false && !submission.ContainsKey("purchase_success")
            && Read().GetProperty("purchase_in_flight").GetBoolean() && !Exit(nextId) && !Buy(nextId, 1) && purchases == 2,
            "async submission preserves its guard and an active lock blocks further operations");
        pending.SetResult(true);
        inventory.PurchaseActive = false;
        sync.Purchase = _ => Task.FromResult(false);
        Check(!Buy(nextId, 1), "synchronous false is an error");

        back.IsEnabled = false;
        Check(Input(Read()) == null && !Exit(nextId) && back.Presses == 0, "blocked inventory back refuses a click");
        back.IsEnabled = true;
        back.OnPressed = () => { };
        Check(!Exit(nextId) && back.Presses == 1 && proceed.Presses == 1, "inventory must actually close");
        back.OnPressed = () =>
        {
            ShowInventory(false);
            slots[4].Cost++;
        };
        Check(!Exit(nextId) && back.Presses == 2 && proceed.Presses == 1, "changed stock signature while closing stops exit");
        slots[4].Cost--;
        ShowInventory(true);
        back.OnPressed = () => ShowInventory(false);
        var exit = ExecuteProceed(player, Guard(nextId));
        Check(Ok(exit) && Equals(exit["action"], "proceed") && Equals(exit["input_id"], nextId)
            && back.Presses == 3 && proceed.Presses == 2 && !panel.IsOpen, "guarded panel exit clicks back and then the same room's proceed");

        MapVisible = false;
        var newUi = new NFakeMerchant(panel);
        newUi.Children.AddRange([panel, newUi.MerchantButton, newUi.ProceedButton]);
        newUi.MerchantButton.IsEnabled = newUi.ProceedButton.IsEnabled = true;
        eventUi.Children.Add(newUi);
        eventUi.CustomEventNode = merchant.Node = newUi;
        active.Current = newUi;
        Check(Read().GetProperty("room_id").GetString() != roomId && !Exit(direct) && newUi.ProceedButton.Presses == 0,
            "another UI visit cannot consume an old guard");
#endif
        NEventRoom.Instance = null;
        NRun.Instance = null;
        active.Current = null;
        sync.Inventory = null;
        sync.Purchase = null;
    }
}
