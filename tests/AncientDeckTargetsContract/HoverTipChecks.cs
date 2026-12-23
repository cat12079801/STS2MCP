using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void CheckHoverTipFormatting()
    {
        int initialChecks = _checks;
        var core = ModelDb.Relic<PollinousCore>();
        var cardTip = new CardHoverTip(new CardModel("STRIKE_IRONCLAD", CardType.Attack));
        var powerTip = new HoverTip("POWER.STRENGTH", "Strength", "Attacks deal more damage.", new PowerModel());
        var staticTip = new HoverTip("LocString with Title=relics.WUPPY.title and Description=relics.WUPPY.eventDescription",
            "Wuppy", "Absorbs damage.");
        var missingTip = new HoverTip("static.missing", "Missing description", "");
        var deckCard = new CardModel("TEST", CardType.Skill) { HoverTips = [cardTip, powerTip, staticTip, missingTip] };

        var errors = new List<string>();
        var display = ReadDeckDecisionDisplay(deckCard, PileType.Hand, (path, _) => errors.Add(path));
        var keywords = JsonSerializer.SerializeToElement(display!["keywords"], WireOptions);
        using var expected = JsonDocument.Parse("""
            [
              {"id":"CARD.STRIKE_IRONCLAD","name":"STRIKE_IRONCLAD","description":"Next level 0"},
              {"id":"POWER.STRENGTH","name":"Strength","description":"Attacks deal more damage."},
              {"id":"LocString with Title=relics.WUPPY.title and Description=relics.WUPPY.eventDescription","name":"Wuppy","description":"Absorbs damage."},
              {"id":"static.missing","name":"Missing description","description":null,"description_missing":true}
            ]
            """);
        Check(errors.Count == 0 && JsonElement.DeepEquals(keywords, expected.RootElement),
            "card, power and static tips keep their existing JSON in the strict deck display");

        var relicTip = new HoverTip("relic_tip", "[gold]Core[/gold]", "Relic description.", core);
        var sameTitle = new HoverTip("static.core", "Core", "Static description.");
        var survivingStatic = BuildHoverTips([sameTitle, relicTip]);
        Check(survivingStatic.Count == 1 && Equals(survivingStatic[0]["id"], sameTitle.Id) &&
            !survivingStatic[0].ContainsKey("relic_id"), "a discarded duplicate cannot tag the surviving static tip");
        var survivingRelic = BuildHoverTips([relicTip, sameTitle]);
        Check(survivingRelic.Count == 1 && Equals(survivingRelic[0]["id"], relicTip.Id) &&
            Equals(survivingRelic[0]["relic_id"], "POLLINOUS_CORE"),
            "the surviving relic tip uses its model ID regardless of its tip ID");

        var brokenCard = new CardModel("BROKEN", CardType.Skill) { FailUpgradedDescription = true };
        brokenCard.UpgradeInternal(silent: true);
        var deckCardWithBrokenTip = new CardModel("TEST", CardType.Skill) { HoverTips = [new CardHoverTip(brokenCard)] };
        Check(ReadDeckDecisionDisplay(deckCardWithBrokenTip, PileType.Hand, (path, _) => errors.Add(path)) == null &&
            errors.SequenceEqual(new[] { "keywords" }), "strict deck display still propagates a tip formatting failure");
        var fallback = BuildHoverTips(deckCardWithBrokenTip.HoverTips);
        Check(fallback.Count == 1 && Equals(fallback[0]["description"], brokenCard.Description) &&
            !fallback[0].ContainsKey("relic_id"), "non-strict card tip formatting still uses its existing fallback");

        // sts2#2392: a failed refresh must not pass off the numbers from before the enchantment as an upgraded display.
        var unrefreshed = new CardModel("TEST", CardType.Skill) { FailDisplayRefresh = true, Attached = new("SHARP") };
        errors.Clear();
        Check(ReadDeckDecisionDisplay(unrefreshed, PileType.Hand, (path, _) => errors.Add(path)) == null &&
            errors.SequenceEqual(new[] { "description" }), "a failed enchantment refresh fails the strict description");
        Check(SafeGetCardDescription(unrefreshed) == "Next level 0", "a failed enchantment refresh keeps the row's text");
        var plain = new CardModel("TEST", CardType.Skill) { FailDisplayRefresh = true };
        Check(ReadDeckDecisionDisplay(plain, PileType.Hand, (path, _) => errors.Add(path)) != null && errors.Count == 1,
            "a card without an enchantment is not refreshed");

        Console.WriteLine($"Hover tips: {_checks - initialChecks} checks passed.");
    }
}
