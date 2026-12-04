using System.Text.Json;
using System.Text.Json.Serialization;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void CheckShopCardState()
    {
        // 同じ ID の別個体で、強化段階も本文も店頭の現物を読むことを確かめる。
        var baseCard = new CardModel("力を2得る。", 0, 1, new(false, 1), -1);
        var upgradedCard = new CardModel("力を3得る。", 2, 2, new(true, 0), 2);
        RunManager.Instance.MerchantSynchronizer.Inventory = new(
            CardEntries: [new(38, Card: baseCard, IsOnSale: true), new(78, Card: upgradedCard), new(65)],
            RelicEntries: [new(150, Model: new("VAJRA"))],
            PotionEntries: [new(50, Model: new("FIRE_POTION"))],
            CardRemovalEntry: new(75, Model: new("REMOVAL")));

        var jsonOptions = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        var shop = BuildShopState(new(), new());
        var items = JsonSerializer.SerializeToElement(shop, jsonOptions).GetProperty("items");
        Check(items.GetArrayLength() == 6, "売り切れも含めて商品枠を維持する");
        foreach (var (index, category, price, stocked, affordable) in new[]
        {
            (0, "card", 38, true, true), (1, "card", 78, true, false), (2, "card", 65, false, true),
            (3, "relic", 150, true, false), (4, "potion", 50, true, true), (5, "card_removal", 75, true, true)
        })
        {
            var item = items[index];
            Check(item.GetProperty("index").GetInt32() == index && item.GetProperty("category").GetString() == category
                && item.GetProperty("price").GetInt32() == price && item.GetProperty("is_stocked").GetBoolean() == stocked
                && item.GetProperty("can_afford").GetBoolean() == affordable, $"商品枠 {index} の従来の欄を維持する");
            Check(item.TryGetProperty("card", out _) == (stocked && category == "card"),
                $"商品枠 {index} の card の有無は札の在庫で決まる");
        }

        var flatKeys = new[] { "id", "name", "type", "cost", "star_cost", "rarity", "description", "keywords" };
        foreach (var (index, model, cost, stars) in new[]
        {
            (0, baseCard, "1", (string?)null), (1, upgradedCard, "X", "2")
        })
        {
            var item = items[index];
            var card = item.GetProperty("card");
            foreach (string key in flatKeys)
            {
                string flatKey = key == "keywords" ? key : "card_" + key;
                Check(JsonElement.DeepEquals(card.GetProperty(key), item.GetProperty(flatKey)),
                    $"商品枠 {index} の {flatKey} は card.{key} と一致する");
            }
            Check(card.GetProperty("id").GetString() == "INFLAME"
                && card.GetProperty("description").GetString() == model.Description && model.DescriptionReads == 1,
                $"商品枠 {index} の ID と本文を現物から一度だけ組み立てる");
            Check(card.GetProperty("cost").GetString() == cost && card.GetProperty("star_cost").GetString() == stars,
                $"商品枠 {index} の札コストは文字列または null");
            Check(card.GetProperty("is_upgraded").GetBoolean() == (index == 1)
                && card.GetProperty("is_upgradable").GetBoolean() == (index == 0)
                && card.GetProperty("upgrade_level").GetInt32() == (index == 0 ? 0 : 2)
                && card.GetProperty("max_upgrade_level").GetInt32() == index + 1,
                $"商品枠 {index} の強化フラグと段階は現物の値を返す");
        }
        Check(items[0].GetProperty("on_sale").GetBoolean() && !items[1].GetProperty("on_sale").GetBoolean(),
            "セールの印と表示価格を維持する");
        Check(!items[2].TryGetProperty("card_id", out _) && !items[2].TryGetProperty("card_description", out _),
            "売り切れでは従来の札の表示欄も省く");

        RunManager.Instance.MerchantSynchronizer.Inventory = null;
        var waiting = JsonSerializer.SerializeToElement(BuildShopState(new(), new()), jsonOptions);
        Check(waiting.GetProperty("items").GetArrayLength() == 0 && waiting.TryGetProperty("error", out _),
            "在庫準備中は空の商品一覧とエラーを返す");
    }

    // 本番の表示コードをコンパイルするためのゲーム側のダブル。
    private sealed record ModelId(string Entry);
    private enum PileType { None }
    private sealed record CardCost(bool CostsX, int Amount)
    {
        public int GetAmountToSpend() => Amount;
    }
    private sealed record CardModel(string Description, int CurrentUpgradeLevel, int MaxUpgradeLevel,
        CardCost EnergyCost, int CurrentStarCost)
    {
        public ModelId Id => new("INFLAME");
        public string Title => "発火";
        public string Rarity => "Uncommon";
        public string Type => "Power";
        public bool IsUpgraded => CurrentUpgradeLevel > 0;
        public bool IsUpgradable => CurrentUpgradeLevel < MaxUpgradeLevel;
        public bool HasStarCostX => false;
        public int GetStarCostWithModifiers() => CurrentStarCost;
        public string[] HoverTips => ["筋力"];
        public int DescriptionReads { get; set; }
    }
    private static string SafeGetCardDescription(CardModel card, PileType pile)
    {
        card.DescriptionReads++;
        return card.Description;
    }
    private static List<Dictionary<string, object?>> BuildHoverTips(string[] tips)
        => tips.Select(tip => new Dictionary<string, object?> { ["title"] = tip }).ToList();

    private sealed record CardCreationResult(CardModel Card);
    private sealed record ShopModel(string Title)
    {
        public ModelId Id => new(Title);
        public string DynamicDescription => "説明";
        public string[] HoverTipsExcludingRelic => [];
        public string[] ExtraHoverTips => [];
    }
    private sealed record MerchantEntry(int Cost, CardModel? Card = null, ShopModel? Model = null, bool IsOnSale = false)
    {
        public CardCreationResult? CreationResult => Card == null ? null : new(Card);
        public bool IsStocked => Card != null || Model != null;
        public bool EnoughGold => Cost <= 75;
    }
    private sealed record MerchantInventory(MerchantEntry[] CardEntries, MerchantEntry[] RelicEntries,
        MerchantEntry[] PotionEntries, MerchantEntry? CardRemovalEntry);
    private sealed class MerchantSynchronizer
    {
        public MerchantInventory? Inventory { get; set; }
        public MerchantInventory? GetLocalInventory() => Inventory;
    }
    private sealed class RunManager
    {
        public static RunManager Instance { get; } = new();
        public MerchantSynchronizer MerchantSynchronizer { get; } = new();
    }
    private sealed class MerchantRoom;
    private sealed class RunState;
    private sealed record ProceedButton(bool IsEnabled);
    private sealed record NMerchantRoom(ProceedButton ProceedButton)
    {
        public static NMerchantRoom? Instance => null;
    }
    private sealed class LocalContext
    {
        public static LocalContext? GetMe(RunState runState) => null;
        public List<ShopModel> PotionSlots => [];
        public ShopModel? GetPotionAtSlotIndex(int slot) => null;
    }
    private static bool _passiveRead = false;
    private static bool CanSellPotionToMerchantNow(LocalContext player, ShopModel potion) => false;
    private static bool CanSellPotionToMerchant(LocalContext player, ShopModel potion) => false;
}
