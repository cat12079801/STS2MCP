using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MegaCrit.Sts2.Core.Hooks;

namespace STS2_MCP;

public static partial class McpMod
{
    private static T? FindFirst<T>(ShopNode node) where T : ShopNode
        => node.Children.OfType<T>().FirstOrDefault();

    private static void CheckShopTransactions()
    {
        var run = new RunState { CurrentRoom = new MerchantRoom() };
        var player = new Player(run);
        run.LocalPlayer = player;
        var inventory = new MerchantInventory([], [], [], null);
        var sync = RunManager.Instance.MerchantSynchronizer;
        sync.Inventory = inventory;
        var panel = new NMerchantInventory { Inventory = inventory };
        var room = new NMerchantRoom { Inventory = panel };
        room.ProceedButton.IsEnabled = true;
        NMerchantRoom.Instance = room;
        var active = ActiveScreenContext.Instance;
        active.Current = room;
        var back = panel.BackButton!;

        var jsonOptions = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        Dictionary<string, object?> ReadShop() => BuildShopState(new(), run, out _);
        JsonElement Read() => JsonSerializer.SerializeToElement(ReadShop(), jsonOptions);
        bool Proceed() => Equals(ExecuteProceed(player, [])["status"], "ok");
        static string Markdown(Dictionary<string, object?> shop)
        {
            var sb = new StringBuilder();
            FormatShopMarkdown(sb, shop);
            return sb.ToString();
        }
        static bool IsUnknown(JsonElement row, string key) => row.GetProperty(key).ValueKind == JsonValueKind.Null
            && !string.IsNullOrWhiteSpace(row.GetProperty("unavailable_reasons").GetProperty(key).GetString());

        var rewards = new NRewardsScreen();
        var rewardsButton = new NProceedButton();
        rewards.Children.Add(rewardsButton);
        NOverlayStack.Instance.Top = rewards;
        active.Current = rewards;
        inventory.PurchaseActive = true;
        panel.IsOpen = true;
        back.IsEnabled = true;
        Check(!Proceed() && rewardsButton.Presses == 0 && back.Presses == 0 && room.ProceedButton.Presses == 0,
            "disabled rewards button falls through to the shop guard without clicking");
        rewardsButton.IsEnabled = true;
        var proceededFromRewards = ExecuteProceed(player, []);
        Check(Equals(proceededFromRewards["status"], "ok")
            && Equals(proceededFromRewards["message"], "Proceeding from rewards")
            && rewardsButton.Presses == 1 && back.Presses == 0 && room.ProceedButton.Presses == 0,
            "enabled rewards button takes priority over the shop purchase lock");
        NOverlayStack.Instance.Top = null;
        active.Current = room;
        panel.IsOpen = false;
        inventory.PurchaseActive = false;

#if SHOP_LOCK_WRONG_TYPE
        var unknown = Read();
        Check(IsUnknown(unknown, "purchase_in_flight") && IsUnknown(unknown, "proceed_route")
            && unknown.GetProperty("can_proceed").GetBoolean(), "non-bool lock leaves the old button field readable");
        Check(!Proceed() && room.ProceedButton.Presses == 0 && back.Presses == 0, "unknown lock refuses all shop clicks");
        var unknownMarkdown = Markdown(ReadShop());
        Check(unknownMarkdown.Contains("**Proceed route:** Unknown") &&
            unknownMarkdown.Contains("**Purchase in flight:** Unknown"), "Markdown distinguishes unknown shop transaction state");
#else
        JsonElement Sale(JsonElement shop) => shop.GetProperty("sellable_potions").EnumerateArray().Single();
        string? Route(JsonElement shop) => shop.GetProperty("proceed_route").GetString();
        var direct = Read();
        Check(!direct.GetProperty("purchase_in_flight").GetBoolean() && Route(direct) == "direct"
            && direct.GetProperty("can_proceed").GetBoolean(), "closed active shop advertises direct");
        Check(Proceed() && room.ProceedButton.Presses == 1 && back.Presses == 0, "direct proceed clicks only the room button");
        room.ProceedButton.IsEnabled = false;
        Check(Route(Read()) == "unavailable" && !Proceed(), "disabled room button is unavailable");
        room.ProceedButton.IsEnabled = true;
        active.Current = new ShopNode();
        Check(Route(Read()) == "unavailable" && !Proceed() && room.ProceedButton.Presses == 1,
            "covered room cannot proceed with an enabled room button");

        inventory.PurchaseActive = true;
        active.Current = room;
        var locked = Read();
        Check(locked.GetProperty("purchase_in_flight").GetBoolean() && locked.GetProperty("can_proceed").GetBoolean()
            && Route(locked) == "unavailable" && !Proceed(), "pending purchase blocks direct proceed without changing can_proceed");
        var lockedMarkdown = Markdown(ReadShop());
        Check(lockedMarkdown.Contains("**Proceed route:** unavailable") &&
            lockedMarkdown.Contains("**Purchase in flight:** Yes"), "Markdown shows the purchase lock and unavailable route");
        inventory.PurchaseActive = false;

        var potion = new FoulPotion();
        player.PotionSlots.AddRange([null, potion, new ShopModel("FIRE_POTION")]);
        panel.IsOpen = true;
        back.IsEnabled = true;
        room.ProceedButton.IsEnabled = false;
        active.Current = panel;
        var open = Read();
        Check(Route(open) == "close_inventory_then_proceed" && !open.GetProperty("can_proceed").GetBoolean(),
            "open active inventory offers its own enabled back button");
        var openMarkdown = Markdown(ReadShop());
        Check(openMarkdown.Contains("**Can proceed:** No") && openMarkdown.Contains("**Proceed route:** close_inventory_then_proceed")
            && openMarkdown.Contains("**Purchase in flight:** No"), "Markdown shows the panel route beside the disabled room button");
        Check(!open.TryGetProperty("sellable_potions", out _) && JsonElement.DeepEquals(Read(), open)
            && panel.IsOpen && back.Presses == 0 && room.ProceedButton.Presses == 1,
            "two passive reads neither close the panel nor expose a sale");
        inventory.PurchaseActive = true;
        Check(Route(Read()) == "unavailable" && !Proceed() && back.Presses == 0, "pending purchase blocks the panel route");
        inventory.PurchaseActive = false;
        active.Current = new ShopNode();
        Check(Route(Read()) == "unavailable" && !Proceed(), "covered panel is unavailable");
        active.Current = panel;
        back.IsEnabled = false;
        Check(Route(Read()) == "unavailable" && !Proceed(), "disabled back button is unavailable");
        back.IsEnabled = true;
        panel.BackButton = null;
        Check(IsUnknown(Read(), "proceed_route") && !Proceed(), "missing exact back button is unknown");
        panel.BackButton = back;
        panel.Inventory = new([], [], [], null);
        Check(IsUnknown(Read(), "proceed_route") && !Proceed() && back.Presses == 0, "foreign inventory panel is unknown");
        panel.Inventory = inventory;

        Check(!Proceed() && back.Presses == 1 && room.ProceedButton.Presses == 1, "a panel that stays open is not clicked twice");
        back.OnPressed = () =>
        {
            panel.IsOpen = false;
            active.Current = new ShopNode();
            room.ProceedButton.IsEnabled = true;
        };
        Check(!Proceed() && back.Presses == 2 && room.ProceedButton.Presses == 1, "foreground change after closing stops proceed");
        panel.IsOpen = true;
        active.Current = panel;
        back.OnPressed = () =>
        {
            panel.IsOpen = false;
            active.Current = room;
            room.ProceedButton.IsEnabled = false;
        };
        Check(!Proceed() && back.Presses == 3 && room.ProceedButton.Presses == 1, "recheck refuses disabled proceed after closing");
        panel.IsOpen = true;
        active.Current = panel;
        back.OnPressed = () =>
        {
            panel.IsOpen = false;
            active.Current = room;
            room.ProceedButton.IsEnabled = true;
        };
        Check(Proceed() && back.Presses == 4 && room.ProceedButton.Presses == 2 && !panel.IsOpen,
            "panel route clicks exact back and freshly enabled proceed once each");

        foreach (var (multiplier, expected) in new[] { (1m, 100), (1.25m, 125), (0m, 0), (-1m, 0) })
        {
            Hook.Multiplier = multiplier;
            int before = Hook.Reads;
            var first = Sale(Read());
            var second = Sale(Read());
            Check(first.GetProperty("gold_gain").GetInt32() == expected && first.GetProperty("slot").GetInt32() == 1
                && first.GetProperty("action").GetString() == "sell_potion" && first.GetProperty("potion_id").GetString() == "FOUL_POTION",
                $"sellable held Foul Potion has the hook-adjusted value {expected}");
            Check(JsonElement.DeepEquals(first, second) && Hook.Reads == before + 2 && player.Gold == 70
                && ReferenceEquals(player.PotionSlots[1], potion) && !potion.VarsInitialized && back.Presses == 4
                && room.ProceedButton.Presses == 2, "repeated sale quote leaves the held instance, slots, gold and UI intact");
            Check(Markdown(ReadShop()).Contains($"`sell_potion slot 1` | Gold gain: {expected}g"),
                $"Markdown shows the sale action with its {expected}g quote");
        }
        player.PotionSlots[1] = new FoulPotion(99);
        Hook.Multiplier = 1.25m;
        Check(Sale(Read()).GetProperty("gold_gain").GetInt32() == 123, "use the held potion's base value and truncate as GainGold does");
        Hook.FailRead = true;
        ShopWarnings.Clear();
        Check(IsUnknown(Sale(Read()), "gold_gain") && ShopWarnings.Single().StartsWith("shop.sellable_potions.gold_gain:"),
            "gold hook read failure differs from zero gain");
        Check(Markdown(ReadShop()).Contains("`sell_potion slot 1` | Gold gain: Unknown"),
            "Markdown distinguishes unreadable gold gain from a zero-gold sale");
        Hook.FailRead = false;

        sync.Inventory = null;
        var waiting = Read();
        Check(IsUnknown(waiting, "purchase_in_flight") && IsUnknown(waiting, "proceed_route") && !Proceed()
            && waiting.GetProperty("error").ValueKind == JsonValueKind.String && waiting.GetProperty("items").GetArrayLength() == 0,
            "inventory initialization leaves both new fields unknown and the legacy waiting shape intact");
        sync.Inventory = inventory;
        sync.FailRead = true;
        var failedLookup = Read();
        Check(IsUnknown(failedLookup, "purchase_in_flight") && IsUnknown(failedLookup, "proceed_route")
            && failedLookup.GetProperty("error").GetString()!.Contains("Inventory lookup failed"), "inventory lookup failure is diagnosed");
        sync.FailRead = false;
        var blitz = BuildShopState(new(), new() { GameMode = GameMode.Blitz }, out _);
        Check(!blitz.ContainsKey("purchase_in_flight") && !blitz.ContainsKey("proceed_route"), "new route is scoped to normal shops");
        var blitzMarkdown = Markdown(blitz);
        Check(!blitzMarkdown.Contains("**Proceed route:**") && !blitzMarkdown.Contains("**Purchase in flight:**"),
            "Markdown omits transaction fields when absent from shop state");
#endif
    }
}
