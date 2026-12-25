using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Relics;

// The candidate reader of card_select.pickup_transform against the real models: the values, and that reading
// changes neither the deck cards nor any RNG. Card text comes from a stand-in table (no game resources here).
static class PickupTransformChecks
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;

    internal static void Run(Type mod, Action<bool, string> check, Player owner)
    {
        var resultType = mod.GetNestedType("PickupTransformResult", BindingFlags.NonPublic)!;
        var read = mod.GetMethod("ReadPickupTransformCandidates", Static)!;
        List<Dictionary<string, object?>> Read(string result, CardModel card)
            => (List<Dictionary<string, object?>>)read.Invoke(null, [Enum.Parse(resultType, result), card, owner])!;

        // The Ironclad pool needs its real cards; the pool itself is set because there is no full ModelDb to search.
        var pool = ModelDb.CardPool<IroncladCardPool>();
        foreach (var type in typeof(CardModel).Assembly.GetTypes().Where(type => !type.IsAbstract
                     && type.Namespace == typeof(Maul).Namespace && type.IsSubclassOf(typeof(CardModel))).Append(typeof(Claws))
                     .Where(type => !ModelDb.Contains(type)))
            ModelDb.Inject(type);
        foreach (var card in pool.AllCards.Append(ModelDb.Card<Maul>()))
            typeof(CardModel).GetField("_pool", Instance)!.SetValue(card, pool);
        var cards = pool.AllCards.Select(card => card.Id.Entry).Append("MAUL").ToList();
        var locator = (LocManager)RuntimeHelpers.GetUninitializedObject(typeof(LocManager));
        typeof(LocManager).GetField("_tables", Instance)!.SetValue(locator, new Dictionary<string, LocTable>
        {
            ["cards"] = new("cards", cards.SelectMany(id => new[] { (id + ".title", id), (id + ".description", "Text.") })
                .Append(("MAUL.description", "Deal {Damage:diff()} damage twice."))
                .GroupBy(row => row.Item1).ToDictionary(group => group.Key, group => group.Last().Item2)),
            ["card_keywords"] = new("card_keywords", Enum.GetNames<CardKeyword>().SelectMany(name => new[] { ".title", ".description" }
                .Select(field => name.ToUpperInvariant() + field)).Append("PERIOD").ToDictionary(key => key, _ => ".")),
            ["enchantments"] = new("enchantments", new() { ["SHARP.title"] = "Sharp", ["SHARP.description"] = "Add {Amount} damage." })
        });
        typeof(LocManager).GetProperty(nameof(LocManager.CultureInfo))!.SetValue(locator, CultureInfo.InvariantCulture);
        typeof(LocManager).GetMethod("LoadLocFormatters", Instance)!.Invoke(locator, null);
        var instance = typeof(LocManager).GetProperty(nameof(LocManager.Instance))!;
        var previousLocator = LocManager.Instance;
        var assets = new Harmony("test.pickup-transform");
        var icon = typeof(EnchantmentModel).GetProperty(nameof(EnchantmentModel.Icon))!.GetMethod!;
        var tips = typeof(CardModel).GetProperty(nameof(CardModel.HoverTips))!.GetMethod!;
        assets.Patch(icon, prefix: new HarmonyMethod(typeof(PickupTransformChecks), nameof(NoIcon)));
        assets.Patch(tips, prefix: new HarmonyMethod(typeof(PickupTransformChecks), nameof(NoTips)));

        CardModel Add<T>(bool upgraded, int sharp) where T : CardModel
        {
            var card = ModelDb.Card<T>().ToMutable();
            card.Owner = owner;
            if (upgraded)
            {
                card.UpgradeInternal(silent: true);
                card.FinalizeUpgradeInternal();
            }
            if (sharp > 0) card.EnchantInternal(ModelDb.Enchantment<Sharp>().ToMutable(), sharp);
            owner.Deck.AddInternal(card, silent: true);
            return card;
        }
        var plain = Add<StrikeIronclad>(false, 0);
        var strong = Add<StrikeIronclad>(true, 3);
        var claws = (Claws)ModelDb.Relic<Claws>().ToMutable();
        try
        {
            instance.SetValue(null, locator);
            int events = 0;
            foreach (var card in new[] { plain, strong })
            {
                card.Upgraded += () => events++;
                card.EnchantmentChanged += () => events++;
                card.KeywordsChanged += () => events++;
            }
            strong.Enchantment!.StatusChanged += () => events++;
            var enchantment = strong.Enchantment;
            string Snapshot() => JsonSerializer.Serialize(new
            {
                Player = owner.PlayerRng.ToSerializable(), Run = owner.RunState.Rng.ToSerializable(),
                Bag = owner.RelicGrabBag.ToSerializable(), Shared = owner.RunState.SharedRelicGrabBag.ToSerializable(),
                owner.Gold, owner.Creature.CurrentHp
            });
            // Every field of the live models, by value or reference: a lazily filled one would show up too.
            static object?[] Fields(object model)
            {
                var values = new List<object?>();
                for (var type = model.GetType(); type != typeof(object); type = type.BaseType!)
                    values.AddRange(type.GetFields(Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                        .Select(field => field.GetValue(model)));
                return [.. values];
            }
            object[] models = [plain, strong, strong.Enchantment!, claws];
            object?[] FieldsOfAll() => models.SelectMany(Fields).ToArray();
            string before;

            try
            {
                Read("Maul", plain);
                check(false, "Claws result needs the relic");
            }
            catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException) { }
            owner.AddRelicInternal(claws, -1, silent: true);
            before = Snapshot();
            var fields = FieldsOfAll();

            for (int pass = 0; pass < 2; pass++)
            {
                var basic = Read("Maul", plain).Single();
                var upgraded = Read("Maul", strong).Single();
                check(Equals(basic["id"], "MAUL") && Equals(basic["upgrade_level"], 0) && basic["enchantment_id"] == null
                    && basic["enchantment_amount"] == null && Equals(basic["multiplicity"], 1)
                    && Equals(basic["description"], "Deal 5 damage twice."), "Claws turns a plain card into a plain Maul");
                check(Equals(upgraded["upgrade_level"], 1) && Equals(upgraded["is_upgradable"], false)
                    && Equals(upgraded["enchantment_id"], "SHARP") && Equals(upgraded["enchantment_amount"], 3)
                    && Equals(upgraded["name"], "MAUL+"), "Claws keeps one upgrade and the enchantment's amount");

                var random = Read("Random", plain);
                var expected = CardFactory.GetDefaultTransformationOptions(plain, false).Select(card => card.Id.Entry).ToList();
                check(random.Count > 1 && random.Select(row => (string)row["id"]!).Order(StringComparer.Ordinal)
                        .SequenceEqual(expected.Distinct().Order(StringComparer.Ordinal))
                    && random.Sum(row => (int)row["multiplicity"]!) == expected.Count
                    && random.All(row => Equals(row["upgrade_level"], 0) && !row.ContainsKey("upgrade_after")),
                    "NewLeaf lists the game's unupgraded transformation options");
                var improved = Read("RandomUpgraded", plain);
                check(improved.Select(row => row["id"]).SequenceEqual(random.Select(row => row["id"]))
                    && improved.All(row => row["is_upgradable"] is true
                        ? row["upgrade_after"] is Dictionary<string, object?> after && Equals(after["upgrade_level"], 1)
                        : !row.ContainsKey("upgrade_after")), "Astrolabe adds one upgrade to every upgradable option");
            }
            // The cards Trial adds before its selectors, read from the real canonical cards without joining the run.
            for (int pass = 0; pass < 2; pass++)
            {
                Dictionary<string, object?> Pending(Type card, string effect = "transform") => (Dictionary<string, object?>)mod
                    .GetMethod("ReadEventPendingAddition", Static)!.Invoke(null, [card, effect, owner, owner.Deck.Cards.Count])!;
                var doubt = Pending(typeof(Doubt));
                check(Equals(doubt["card_id"], "DOUBT") && Equals(doubt["deck_index"], 2) && Equals(doubt["eligible"], true)
                    && doubt.Count == 3, "the real Doubt goes last and can be transformed");
                check(Equals(Pending(typeof(AscendersBane))["eligible"], false), "an Eternal card in no pile is still not eligible");
                var shame = Pending(typeof(Shame), "upgrade");
                check(Equals(shame["card_id"], "SHAME") && Equals(shame["deck_index"], 2) && Equals(shame["eligible"], false)
                    && shame.Count == 3, "the real Shame goes last and cannot be upgraded");
                check(Equals(Pending(typeof(StrikeIronclad), "upgrade")["eligible"], true), "an upgradable card would join the upgrade list");
            }
            check(FieldsOfAll().SequenceEqual(fields), "reading leaves every field of the deck cards, enchantment and relic alone");
            check(Snapshot() == before && events == 0 && ReferenceEquals(strong.Enchantment, enchantment)
                && ReferenceEquals(enchantment.Card, strong) && owner.Deck.Cards.SequenceEqual([plain, strong]),
                "reading twice keeps the deck, enchantment, listeners, both RNG scopes and bags");
        }
        finally
        {
            instance.SetValue(null, previousLocator);
            if (owner.Relics.Contains(claws)) owner.RemoveRelicInternal(claws, silent: true);
            owner.Deck.RemoveInternal(plain, silent: true);
            owner.Deck.RemoveInternal(strong, silent: true);
            assets.Unpatch(icon, HarmonyPatchType.Prefix, assets.Id);
            assets.Unpatch(tips, HarmonyPatchType.Prefix, assets.Id);
        }
    }

    private static bool NoIcon(ref CompressedTexture2D? __result)
    {
        __result = null;
        return false;
    }

    private static bool NoTips(ref IEnumerable<MegaCrit.Sts2.Core.HoverTips.IHoverTip> __result)
    {
        __result = [];
        return false;
    }
}
