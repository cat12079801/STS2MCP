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
                ["STRIKE_IRONCLAD.description"] = strikeDescription
            }),
            ["enchantments"] = new("enchantments", new()
            {
                ["SHARP.title"] = "Sharp",
                ["SHARP.description"] = "Add {Amount} damage."
            }),
            ["static_hover_tips"] = new("static_hover_tips", new()
            {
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
        }
        finally
        {
            owner.Deck.RemoveInternal(original, silent: true);
            instance.SetValue(null, previousLocator);
            assets.Unpatch(icon, HarmonyPatchType.Prefix, assets.Id);
        }
    }

    private static bool NoIcon(ref CompressedTexture2D? __result)
    {
        __result = null;
        return false;
    }
}
