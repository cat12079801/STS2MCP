using System.Text;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    // Boundary: PatchTargetsContract and the headless host read the real candidates.
    private static string Flatten(string text) => text;
    private static CardModel? PickupCandidateFailure;
    private static readonly List<(PickupTransformResult Result, CardModel Card)> PickupCandidateCalls = [];
    private static List<Dictionary<string, object?>> ReadPickupTransformCandidates(PickupTransformResult result,
        CardModel original, Player player)
    {
        PickupCandidateCalls.Add((result, original));
        if (ReferenceEquals(original, PickupCandidateFailure)) throw new InvalidOperationException("sample unavailable");
        return result == PickupTransformResult.Maul
            ? [new() { ["id"] = "MAUL", ["name"] = "Maul", ["upgrade_level"] = original.CurrentUpgradeLevel,
                ["enchantment_id"] = original.Enchantment?.Id.Entry, ["enchantment_amount"] = original.Enchantment?.Amount }]
            : [new() { ["id"] = "A" }, new() { ["id"] = "B" }];
    }

    private static void CheckPickupTransform()
    {
        int before = Checks;
        var run = new RunState();
        var player = new Player { NetId = 1, RunState = run };
        run.Players = [player, new Player { NetId = 2, RunState = run }];
        LocalContext.NetId = player.NetId;
        var first = new CardModel("STRIKE");
        var second = new CardModel("STRIKE") { Enchantment = new(new("SHARP"), 3), CurrentUpgradeLevel = 1, IsUpgradable = false };
        var quest = new CardModel("MAP") { Type = CardType.Quest };
        var eternal = new CardModel("BANE") { IsTransformable = false };
        var curse = new CardModel("DOUBT") { Type = CardType.Curse };
        CardModel[] modelDeck = [first, quest, second, eternal, curse];
        player.Deck = new(PileType.Deck) { Cards = modelDeck };
        foreach (var card in modelDeck)
        {
            card.Owner = player;
            card.Pile = player.Deck;
        }

        Dictionary<string, object?> Open(EventModel canonical, string selector, string relic, string id, params string[] callers)
        {
            run.CurrentRoom = new EventRoom(canonical,
                new EventModel(canonical.Id, canonical.Title) { CanonicalInstance = canonical, Owner = player });
            var opener = new Dictionary<string, object?>
            {
                ["kind"] = "relic", ["model_type"] = relic, ["model_id"] = id, ["method"] = "AfterObtained",
                ["call_stack"] = new List<string> { $"{relic}.AfterObtained", "RelicCmd.Obtain" }.Concat(callers).ToList()
            };
            DeckDecision = new()
            {
                ["known"] = true, ["screen"] = "deck", ["selector"] = selector, ["in_combat"] = false,
                ["chooser_player_id"] = "1", ["opener"] = opener, ["outer_selectors"] = new List<string>()
            };
            return opener;
        }
        const string option = "AncientEventModel.RelicOption";
        const string transformSelector = "FromDeckForTransformation";
        Dictionary<string, object?> Read(NCardGridSelectionScreen screen)
        {
            Warnings.Clear();
            NOverlayStack.Instance!.Top = screen;
            return BuildCardSelectState(screen, run, LocalContext.GetMe(run));
        }
        static List<Dictionary<string, object?>> Rows(Dictionary<string, object?> state)
            => (List<Dictionary<string, object?>>)state["cards"]!;
        static Dictionary<string, object?> Transform(Dictionary<string, object?> state)
            => (Dictionary<string, object?>)state["pickup_transform"]!;
        static Dictionary<string, string> Reasons(Dictionary<string, object?> transform)
            => (Dictionary<string, string>)transform["unavailable_reasons"]!;
        NDeckTransformSelectScreen Grid(params CardModel[] cards)
        {
            var screen = new NDeckTransformSelectScreen(new NCardGrid(cards));
            screen.SetPrefs(0, 6);
            return screen;
        }
        void Absent(Dictionary<string, object?> state, string message)
            => Check(!state.ContainsKey("pickup_transform") && !state.ContainsKey("unavailable_reasons")
                && Rows(state).All(row => !row.ContainsKey("deck_index")), message);

        // The upgrade relic only gains positions; the transform field stays off its screen.
        Open(new Neow(), "FromDeckForUpgrade", "Pomander", "POMANDER", option);
        var state = Read(new NDeckUpgradeSelectScreen(new NCardGrid(new[] { curse, first })));
        Check(Rows(state).Select(row => (int)row["deck_index"]!).SequenceEqual([4, 0]) && !state.ContainsKey("pickup_transform"),
            "Pomander joins the upgrade candidates and has no transform results");

        foreach (var (canonical, relic, id, result) in new (EventModel, string, string, PickupTransformResult)[]
        {
            (new Neow(), "NewLeaf", "NEW_LEAF", PickupTransformResult.Random),
            (new Darv(), "Astrolabe", "ASTROLABE", PickupTransformResult.RandomUpgraded),
            (new Tanx(), "Claws", "CLAWS", PickupTransformResult.Maul)
        })
        {
            Open(canonical, transformSelector, relic, id, "AncientEventModel.<RelicOption");
            PickupCandidateCalls.Clear();
            state = Read(Grid(curse, second, first));
            var known = Transform(state);
            var rows = (List<Dictionary<string, object?>>)known["rows"]!;
            Check(known["known"] is true && Reasons(known).Count == 0 && Equals(known["source"], $"{relic}.AfterObtained")
                && known.Keys.SequenceEqual(["known", "source", "unavailable_reasons", "rows", "selected_indices"]),
                $"{relic} publishes the documented fields");
            Check(rows.Select(row => (int)row["deck_index"]!).SequenceEqual([0, 2, 4])
                && rows.Select(row => (string)row["card_id"]!).SequenceEqual(["STRIKE", "STRIKE", "DOUBT"])
                && rows.Select(row => row["enchantment_id"]).SequenceEqual([null, "SHARP", null]),
                $"{relic} rows follow the deck, skip quest and non-transformable cards, and separate same-name instances");
            Check(PickupCandidateCalls.SequenceEqual([(result, first), (result, second), (result, curse)]),
                $"{relic} reads each original instance once with its own rule");
            Check(Rows(state).Select(row => (int)row["deck_index"]!).SequenceEqual([4, 2, 0]), $"{relic} rows on the screen have positions");
            Check(known["selected_indices"] is List<int> { Count: 0 }, $"{relic} starts with an empty selection");
        }

        // The Claws rows above came from the same instances; now follow clicks instead of display or deck order.
        var screen = Grid(curse, second, first);
        Read(screen);
        foreach (int index in new[] { 2, 0, 1 }) Check(Equals(ExecuteSelectGridCard(screen, index)["status"], "ok"), "pick");
        Check(((List<int>)Transform(Read(screen))["selected_indices"]!).SequenceEqual([2, 0, 1]), "order is the screen's own enumeration");
        ExecuteSelectGridCard(screen, 2);
        ExecuteSelectGridCard(screen, 2);
        var returned = GetCardSelectSelection(screen)!.ToList();
        state = Read(screen);
        Check(((List<int>)Transform(state)["selected_indices"]!).SequenceEqual(returned.Select(card => Array.IndexOf([curse, second, first], card))),
            "removing and re-adding a card follows the set the screen returns, not the click history");
        var markdown = new StringBuilder();
        FormatCardSelectMarkdown(markdown, state);
        Check(markdown.ToString().Contains("Transform Results: Claws.AfterObtained (known)")
            && markdown.ToString().Contains("- Deck [2] `STRIKE` -> **Maul** (level 1) with SHARP 3"), "Markdown shows each fixed result");

        PickupCandidateFailure = second;
        state = Read(screen);
        var partial = Transform(state);
        var partialRows = (List<Dictionary<string, object?>>)partial["rows"]!;
        Check(partial["known"] is false && Reasons(partial).Keys.SequenceEqual(["rows[1].candidates"])
            && partialRows[1]["candidates"] == null && partialRows[0]["candidates"] != null && partialRows[2]["candidates"] != null
            && Warnings.Any(warning => warning.StartsWith("card_select.pickup_transform.rows[1].candidates")),
            "one failed sample keeps the other rows and names the failed one");
        PickupCandidateFailure = null;

        void Broken(NCardGridSelectionScreen broken, string reason, string message)
        {
            var transform = Transform(Read(broken));
            Check(transform["known"] is false && transform["rows"] == null && Reasons(transform).ContainsKey(reason), message);
        }
        Broken(Grid(first, first, second, curse), "cards", "a repeated candidate has no unique position");
        Broken(Grid(first, second), "rows", "a missing eligible card breaks the join");
        Broken(Grid(first, second, curse, eternal), "rows", "an extra ineligible card breaks the join");
        Broken(Grid(new CardModel("STRIKE") { Owner = player, Pile = player.Deck }, second, curse), "rows",
            "a detached card with the same name is not the deck card");
        modelDeck[1] = first;
        Broken(Grid(first, second, curse), "rows", "a repeated deck reference has no unique position");
        modelDeck[1] = quest;
        second.Pile = new(PileType.Deck);
        Broken(Grid(first, second, curse), "rows", "a card of another pile is refused");
        second.Pile = player.Deck;
        var foreign = Grid(first, second, curse);
        foreign.SetSelection([new CardModel("STRIKE")]);
        var foreignTransform = Transform(Read(foreign));
        Check(foreignTransform["known"] is false && foreignTransform["selected_indices"] == null
            && foreignTransform["rows"] != null && Reasons(foreignTransform).Keys.SequenceEqual(["selected_indices"]),
            "an unmatched selection keeps the rows");
        foreign.SetSelection(null);
        Check(Reasons(Transform(Read(foreign))).ContainsKey("selected_indices"), "an unreadable selection is not an empty one");

        var full = Grid(first, second, curse);
        DeckDecision!["chooser_player_id"] = "2";
        Broken(full, "context", "another chooser is unavailable");
        DeckDecision["chooser_player_id"] = "1";
        DeckDecision["selector"] = "FromDeckForUpgrade";
        Broken(full, "context", "another selector is unavailable");
        DeckDecision["selector"] = transformSelector;
        ((EventRoom)run.CurrentRoom!).LocalMutableEvent.IsFinished = true;
        Broken(full, "context", "a finished event is unavailable");

        // Screens this contract does not own carry neither field.
        Open(new Neow(), transformSelector, "NewLeaf", "NEW_LEAF", "RelicReward.OnSelect", "Reward.SelectUnsynchronized");
        Absent(Read(full), "a relic from a reward list in Neow's room is another origin");
        Open(new Neow(), "FromDeckForUpgrade", "Pomander", "POMANDER", "RelicConsoleCmd.Process");
        Absent(Read(new NDeckUpgradeSelectScreen(new NCardGrid(new[] { first }))), "a console relic is another origin");
        Open(new Tanx(), transformSelector, "Astrolabe", "ASTROLABE", option);
        Absent(Read(full), "a relic of another Ancient is not matched");
        Open(new Darv(), transformSelector, "Astrolabe", "ASTROLABE", option);
        Absent(Read(new NDeckCardSelectScreen(new NCardGrid(new[] { first }))), "another screen class is not matched");
        run.GameMode = GameMode.Blitz;
        Absent(Read(full), "Blitz is out of scope");
        run.GameMode = GameMode.Standard;
        Open(new AromaOfChaos(), transformSelector, "Astrolabe", "ASTROLABE", option);
        DeckDecision!["opener"] = new Dictionary<string, object?>
        {
            ["kind"] = "event", ["model_type"] = nameof(AromaOfChaos), ["model_id"] = "AROMA_OF_CHAOS", ["method"] = "LetGo"
        };
        state = Read(full);
        Check(Rows(state).All(row => row["deck_index"] is int) && !state.ContainsKey("pickup_transform"),
            "an ordinary event's transform screen keeps its own contract");

        DeckDecision = null;
        LocalContext.NetId = null;
        NOverlayStack.Instance!.Top = null;
        Warnings.Clear();
        Console.WriteLine($"Pickup transform: {Checks - before} checks passed (included in CardSelectContract)");
    }
}
