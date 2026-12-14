using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Relics;

namespace STS2_MCP;

public static partial class McpMod
{
    internal sealed record TestDeck(IReadOnlyList<CardModel> Cards);

    private static void CheckShopPickupDeck()
    {
        int initialChecks = Checks;
        var run = new RunState();
        var player = new Player(run);
        run.LocalPlayer = player;
        var cards = new CardModel[]
        {
            new("first", 0, 1, new(false, 1), -1),
            new("second", 1, 1, new(false, 1), -1) { Enchantment = new("MOMENTUM", 5) },
            new("skill", 0, 1, new(false, 1), -1) { DeckType = "Skill" },
            new("power", 0, 1, new(false, 1), -1) { DeckType = "Power" },
            new("curse", 0, 1, new(false, 1), -1) { DeckType = "Curse" },
            new("unplayable", 0, 1, new(false, 1), -1) { Unplayable = true }
        };
        player.Deck = new(cards);
        foreach (var card in cards)
        {
            card.Owner = player;
            card.Pile = player.Deck;
        }
        var published = cards.Select((card, i) => new Dictionary<string, object?> { ["index"] = i, ["id"] = card.Id.Entry }).ToList();
        var playerState = new Dictionary<string, object?> { ["deck"] = published, ["deck_count"] = cards.Length };
        var mirror = new DollysMirror();
        var kifuda = new Kifuda();
        RunManager.Instance.MerchantSynchronizer.Inventory = new([], [
            new(218, mirror), new(214, kifuda), new(185, new RoyalStamp()), new(188, new PunchDagger()),
            new(110, new RelicModel("VAJRA")), new(214)
        ], [], null);

        var wire = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        (JsonElement State, string Markdown) Read()
        {
            var shop = BuildShopState(new(), run, out var stocked);
            AttachShopPickupDeck(shop, stocked, player, playerState);
            var markdown = new StringBuilder();
            FormatShopMarkdown(markdown, shop);
            return (JsonSerializer.SerializeToElement(shop, wire), markdown.ToString());
        }
        static JsonElement Targets(JsonElement state, int index)
            => state.GetProperty("items")[index].GetProperty("deck_targets");
        void Failure(JsonElement observation, string path)
        {
            Check(!observation.GetProperty("known").GetBoolean() && observation.GetProperty("rows").GetArrayLength() == 0
                && observation.GetProperty("unavailable_reasons").TryGetProperty(path, out _),
                $"partial observations are discarded and the failure identifies {path}");
        }

        var (shop, markdown) = Read();
        foreach (var (index, expected) in new (int, bool[])[]
        {
            (1, [true, false, true, true, false, false]),
            (2, [true, false, true, false, false, false]),
            (3, [true, false, false, false, false, false])
        })
        {
            var targets = Targets(shop, index);
            Check(targets.GetProperty("known").GetBoolean() && !targets.GetProperty("unavailable_reasons").EnumerateObject().Any(),
                "whole deck availability is known even when the player cannot afford the relic");
            var rows = targets.GetProperty("rows").EnumerateArray().ToArray();
            Check(rows.Select(row => row.GetProperty("can_enchant").GetBoolean()).SequenceEqual(expected),
                "uses this item's canonical enchantment predicate for every card");
            Check(rows.Select(row => row.GetProperty("deck_index").GetInt32()).SequenceEqual(Enumerable.Range(0, cards.Length))
                && rows.All(row => row.GetProperty("card_id").GetString() == "INFLAME"),
                "all same-ID cards occupy their own positions");
        }
        Check(new[] { 0, 4, 5 }.All(i => !shop.GetProperty("items")[i].TryGetProperty("deck_targets", out _)),
            "mirror, unrelated and sold rows have no enchantment targets");
        var pickup = shop.GetProperty("pickup_deck").GetProperty("rows");
        Check(pickup[0].GetProperty("enchantment").ValueKind == JsonValueKind.Null
            && pickup[1].GetProperty("enchantment").GetProperty("id").GetString() == "MOMENTUM"
            && pickup[1].GetProperty("enchantment").GetProperty("amount").GetInt32() == 5,
            "attached model amount and null are represented separately");
        Check(markdown.Contains("[0] INFLAME (eligible)") && markdown.Contains("[1] INFLAME (ineligible)")
            && markdown.Contains("[1] INFLAME (MOMENTUM ×5)"), "Markdown exposes positions, eligibility and attached amounts");

        published[1]["index"] = 0;
        shop = Read().State;
        Failure(Targets(shop, 1), "player.deck[1].index");
        Failure(shop.GetProperty("pickup_deck"), "player.deck[1].index");
        published[1]["index"] = 1;
        cards[2].FailEligibility = true;
        (shop, markdown) = Read();
        Failure(Targets(shop, 1), "rows[2].can_enchant");
        Check(shop.GetProperty("pickup_deck").GetProperty("known").GetBoolean()
            && markdown.Contains("Deck targets: unavailable (rows[2].can_enchant)"), "snapshot and predicate failures are independent");
        cards[2].FailEligibility = false;
        cards[1].Enchantment = new("", 5);
        shop = Read().State;
        Failure(shop.GetProperty("pickup_deck"), "rows[1].enchantment");
        Check(Targets(shop, 3).GetProperty("known").GetBoolean(), "attached ID failure leaves eligibility intact");
        cards[1].Enchantment = new("MOMENTUM", 5);

        RunManager.Instance.MerchantSynchronizer.Inventory = new([], [new(214)], [], null);
        player.Relics.Add(kifuda);
        cards[0].Enchantment = new("ADROIT", 3);
        shop = Read().State;
        Check(!shop.GetProperty("items")[0].GetProperty("is_stocked").GetBoolean()
            && shop.GetProperty("pickup_deck").GetProperty("rows")[0].GetProperty("enchantment").GetProperty("amount").GetInt32() == 3,
            "owned relic keeps the observed effect available after stock clears");
        player.Deck = new([]);
        playerState["deck"] = new List<Dictionary<string, object?>>();
        playerState["deck_count"] = 0;
        pickup = Read().State.GetProperty("pickup_deck");
        Check(pickup.GetProperty("known").GetBoolean() && pickup.GetProperty("rows").GetArrayLength() == 0,
            "genuinely empty deck is known");
        RunManager.Instance.MerchantSynchronizer.Inventory = new([], [new(214, kifuda)], [], null);
        var emptyTargets = Targets(Read().State, 0);
        Check(emptyTargets.GetProperty("known").GetBoolean() && emptyTargets.GetProperty("rows").GetArrayLength() == 0,
            "a stocked enchantment with an empty deck is a known zero");
        RunManager.Instance.MerchantSynchronizer.Inventory = new([], [new(214)], [], null);
        player.Relics.Clear();
        Check(!Read().State.TryGetProperty("pickup_deck", out _), "a sold slot alone does not expose the pickup deck");
        RunManager.Instance.MerchantSynchronizer.Inventory = new([], [new(214, kifuda)], [], null);
        BuildShopState(new(), new() { GameMode = GameMode.Blitz }, out var blitzStock);
        Check(blitzStock == null, "Blitz records no pickup stock to expose");
        RunManager.Instance.MerchantSynchronizer.Inventory = null;
        Console.WriteLine($"Shop pickup deck: {Checks - initialChecks} checks passed (included in Compatibility contract)");
    }
}
