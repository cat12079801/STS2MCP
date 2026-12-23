using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Enchantments;

static class EventRandomPreviewChecks
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;

    internal static void Run(Type mod, Action<bool, string> check, Player owner)
    {
        object? Call(string name, params object?[] args) => mod.GetMethod(name, Static)!.Invoke(null, args);
        static Dictionary<string, object?> Row(object? value) => (Dictionary<string, object?>)value!;
        var dolls = (IEnumerable<string>)Call("ReadDollRoomRelicIds")!;
        check(dolls.OrderBy(id => id, StringComparer.Ordinal)
            .SequenceEqual(new[] { "BING_BONG", "DAUGHTER_OF_THE_WIND", "MR_STRUGGLES" }),
            "the installed DLL's DollRoom._dolls yields the three fixed relic IDs");
        const string strikeDescription = "Deal {Damage:diff()} damage.";
        var locator = (LocManager)RuntimeHelpers.GetUninitializedObject(typeof(LocManager));
        typeof(LocManager).GetField("_tables", Instance)!.SetValue(locator, new Dictionary<string, LocTable>
        {
            ["cards"] = new("cards", new()
            {
                ["STRIKE_IRONCLAD.title"] = "Strike",
                ["STRIKE_IRONCLAD.description"] = strikeDescription,
                ["DEFEND_IRONCLAD.title"] = "Defend",
                ["DEFEND_IRONCLAD.description"] = "Gain {Block:diff()} Block."
            }),
            ["enchantments"] = new("enchantments", new()
            {
                ["SHARP.title"] = "Sharp",
                ["SHARP.description"] = "Add {Amount} damage.",
                ["NIMBLE.title"] = "Nimble",
                ["NIMBLE.description"] = "Add {Amount} Block.",
                ["INSTINCT.title"] = "Instinct",
                ["INSTINCT.description"] = "Double the damage."
            }),
            ["static_hover_tips"] = new("static_hover_tips", new()
            {
                ["BLOCK.title"] = "Block",
                ["BLOCK.description"] = "Prevents damage.",
                ["SUMMON_STATIC.title"] = "Summon",
                ["SUMMON_STATIC.description"] = "Summon Osty.",
                ["SUMMON_DYNAMIC.title"] = "Summon",
                ["SUMMON_DYNAMIC.description"] = "Summon Osty."
            })
        });
        typeof(LocManager).GetProperty(nameof(LocManager.CultureInfo))!.SetValue(locator, CultureInfo.InvariantCulture);
        typeof(LocManager).GetMethod("LoadLocFormatters", Instance)!.Invoke(locator, null);
        var instance = typeof(LocManager).GetProperty(nameof(LocManager.Instance))!;
        var previousLocator = LocManager.Instance;
        var icon = typeof(EnchantmentModel).GetProperty(nameof(EnchantmentModel.Icon))!.GetMethod!;
        var assets = new Harmony("test.random-event-preview");
        assets.Patch(icon, prefix: new HarmonyMethod(typeof(EventRandomPreviewChecks), nameof(NoIcon)));
        var pool = typeof(CardModel).GetField("_pool", Instance)!;
        CardModel NewStrike()
        {
            var card = ModelDb.Card<StrikeIronclad>().ToMutable();
            card.Owner = owner;
            pool.SetValue(card, ModelDb.CardPool<IroncladCardPool>());
            card.EnchantInternal(ModelDb.Enchantment<Sharp>().ToMutable(), 2m);
            return card;
        }

        // sts2#2392: the numbers printed for the row, one upgrade later and (upgraded cards) one downgrade later.
        // StrikeIronclad is 6 (+3), DefendIronclad 5 (+3); Sharp and Nimble add their amount, Instinct doubles the damage.
        void CheckEnchantedNumbers()
        {
            CardModel Make<T>(EnchantmentModel? added, bool upgraded, bool drawn) where T : CardModel
            {
                var card = ModelDb.Card<T>().ToMutable();
                card.Owner = owner;
                pool.SetValue(card, ModelDb.CardPool<IroncladCardPool>());
                if (added != null)
                {
                    // As CardCmd.Enchant does.
                    card.EnchantInternal(added.ToMutable(), 2m);
                    card.Enchantment!.ModifyCard();
                    card.FinalizeUpgradeInternal();
                }
                if (upgraded)
                {
                    card.UpgradeInternal(silent: true);
                    card.FinalizeUpgradeInternal();
                }
                if (drawn) mod.GetMethod("HeadlessRefreshCardPreview")!.Invoke(null, [card]);
                return card;
            }
            var sharp = ModelDb.Enchantment<Sharp>();
            var nimble = ModelDb.Enchantment<Nimble>();
            var instinct = ModelDb.Enchantment<Instinct>();
            foreach (bool drawn in new[] { false, true })
            {
                var cases = new (string Name, Func<CardModel> New, int Row, int Next, int? Down)[]
                {
                    ("Strike", () => Make<StrikeIronclad>(null, false, drawn), 6, 9, null),
                    ("Strike+", () => Make<StrikeIronclad>(null, true, drawn), 9, 0, 6),
                    ("Sharp Strike", () => Make<StrikeIronclad>(sharp, false, drawn), 8, 11, null),
                    ("Sharp Strike+", () => Make<StrikeIronclad>(sharp, true, drawn), 11, 0, 8),
                    ("Instinct Strike", () => Make<StrikeIronclad>(instinct, false, drawn), 12, 18, null),
                    ("Instinct Strike+", () => Make<StrikeIronclad>(instinct, true, drawn), 18, 0, 12),
                    ("Defend", () => Make<DefendIronclad>(null, false, drawn), 5, 8, null),
                    ("Nimble Defend", () => Make<DefendIronclad>(nimble, false, drawn), 7, 10, null),
                    ("Nimble Defend+", () => Make<DefendIronclad>(nimble, true, drawn), 10, 0, 7)
                };
                string when = drawn ? "drawn by the game" : "never drawn";
                foreach (var (name, make, row, next, down) in cases)
                    check(Number(Call("BuildCardInfo", make(), PileType.None, true)) == row,
                        $"{name} ({when}): a row outside the deck (reward, shop, selection) prints {row}");

                var cards = cases.Select(item => item.New()).ToList();
                foreach (var card in cards) owner.Deck.AddInternal(card, silent: true);
                try
                {
                    var state = new Dictionary<string, object?>();
                    Call("AddDeckState", state, owner, false);
                    var inputs = new Dictionary<string, object?>();
                    var failures = new List<string>();
                    Action<string, Exception> fail = (field, error) => failures.Add($"{field}: {error.Message}");
                    Call("ReadEventDeckStages", inputs,
                        Enum.Parse(mod.GetNestedType("EventRandomKind", BindingFlags.NonPublic)!, "Mirror"),
                        Call("ReadPublishedDeck", owner, state, "player.deck", true), fail);
                    check(failures.Count == 0, $"mirror stages of a deck {when} are all read: {string.Join("; ", failures)}");
                    int[] Indices(bool upgraded) => cases.Select((item, i) => (item, i))
                        .Where(pair => pair.item.Down != null == upgraded).Select(pair => pair.i).ToArray();
                    check(inputs["upgrade_deck_indices"] is List<int> ups && ups.SequenceEqual(Indices(false)) &&
                        inputs["downgrade_deck_indices"] is List<int> downs && downs.SequenceEqual(Indices(true)),
                        $"mirror of a deck {when} lists every upgrade and downgrade candidate");

                    var rows = (List<Dictionary<string, object?>>)state["deck"]!;
                    for (int i = 0; i < cases.Length; i++)
                    {
                        var (name, _, row, next, down) = cases[i];
                        check(Number(rows[i]) == row, $"{name} ({when}): the deck row prints {row}");
                        if (down is { } lower)
                        {
                            var stage = Row(rows[i]["downgrade_preview"]);
                            check(Number(stage) == lower && Number(stage["reupgrade_after"]) == row,
                                $"{name} ({when}): downgraded prints {lower}, upgraded again {row}");
                            // The game's own next step: what the row prints once the event has done it.
                            cards[i].DowngradeInternal(1);
                            check(Number(Call("BuildCardInfo", cards[i], PileType.Deck, true)) == lower,
                                $"{name} ({when}): the real card prints {lower} after the downgrade");
                            continue;
                        }
                        check(Number(rows[i]["upgrade_preview"]) == next && Number(rows[i]["upgrade_after"]) == next,
                            $"{name} ({when}): the event's upgrade prints {next}");
                        var smith = new Dictionary<string, object?>();
                        Call("AttachDeckUpgradePreview", smith, cards[i], "test");
                        var screen = new Dictionary<string, object?>();
                        Call("AttachUpgradePreview", screen, cards[i]);
                        check(Number(smith["upgrade_preview"]) == next && Number(screen["upgrade_preview"]) == next,
                            $"{name} ({when}): the smith's deck row and the selection or reward row preview {next}");
                        cards[i].UpgradeInternal(silent: true);
                        cards[i].FinalizeUpgradeInternal();
                        check(Number(Call("BuildCardInfo", cards[i], PileType.Deck, true)) == next,
                            $"{name} ({when}): the real card prints {next} after the upgrade");
                    }
                }
                finally { foreach (var card in cards) owner.Deck.RemoveInternal(card, silent: true); }
            }
        }

        var original = NewStrike();
        var enchantment = original.Enchantment;
        int notifications = 0;
        original.Upgraded += () => notifications++;
        original.EnchantmentChanged += () => notifications++;
        owner.Deck.AddInternal(original, silent: true);
        try
        {
            instance.SetValue(null, locator);
            var rng = owner.PlayerRng.ToSerializable();
            var runRng = owner.RunState.Rng.ToSerializable();
            string bag = JsonSerializer.Serialize(owner.RelicGrabBag.ToSerializable());
            string sharedBag = JsonSerializer.Serialize(owner.RunState.SharedRelicGrabBag.ToSerializable());
            int gold = owner.Gold;
            int hp = owner.Creature.CurrentHp;
            var actual = NewStrike();
            actual.UpgradeInternal(silent: true);
            actual.FinalizeUpgradeInternal();
            var expected = Row(Call("BuildCardInfo", actual, PileType.Deck, true));

            for (int i = 0; i < 2; i++)
            {
                var state = new Dictionary<string, object?>();
                Call("AddDeckState", state, owner, false);
                var deck = Call("ReadPublishedDeck", owner, state, "player.deck", true);
                var inputs = new Dictionary<string, object?>();
                var mirror = Enum.Parse(mod.GetNestedType("EventRandomKind", BindingFlags.NonPublic)!, "Mirror");
                Action<string, Exception> fail = (field, error) => throw new InvalidOperationException(field, error);
                Call("ReadEventDeckStages", inputs, mirror, deck, fail);
                var row = ((List<Dictionary<string, object?>>)state["deck"]!).Single();
                var finalized = Row(row["upgrade_after"]);
                check(finalized.Keys.All(key => JsonSerializer.Serialize(finalized[key]) == JsonSerializer.Serialize(expected[key])),
                    "random event's finalized Strike with Sharp matches the real game's next deck display");
                check(Row(row["upgrade_preview"])["description"] is string && finalized["keywords"] is ICollection<Dictionary<string, object?>> { Count: 1 },
                    "random event retains a readable Hand preview and enchantment keyword");
                check(original.CurrentUpgradeLevel == 0 && ReferenceEquals(original.Enchantment, enchantment)
                    && notifications == 0 && owner.Deck.Cards.Count == 1 && ReferenceEquals(owner.Deck.Cards[0], original)
                    && owner.PlayerRng.ToSerializable().Rngs.SequenceEqual(rng.Rngs)
                    && owner.RunState.Rng.ToSerializable().Rngs.SequenceEqual(runRng.Rngs)
                    && JsonSerializer.Serialize(owner.RelicGrabBag.ToSerializable()) == bag
                    && JsonSerializer.Serialize(owner.RunState.SharedRelicGrabBag.ToSerializable()) == sharedBag
                    && owner.Gold == gold && owner.Creature.CurrentHp == hp,
                    "reading the real card twice preserves its listeners, both RNG scopes, bags and resources");
            }
            owner.Deck.RemoveInternal(original, silent: true);
            CheckEnchantedNumbers();
        }
        finally
        {
            if (owner.Deck.Cards.Contains(original)) owner.Deck.RemoveInternal(original, silent: true);
            instance.SetValue(null, previousLocator);
            assets.Unpatch(icon, HarmonyPatchType.Prefix, assets.Id);
        }
    }

    private static int Number(object? row)
        => int.Parse(System.Text.RegularExpressions.Regex.Match(
            (string)((Dictionary<string, object?>)row!)["description"]!, @"\d+").Value, CultureInfo.InvariantCulture);

    private static bool NoIcon(ref CompressedTexture2D? __result)
    {
        __result = null;
        return false;
    }
}
