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
    private static void CheckDeckEffectSelections()
    {
        var run = new RunState();
        var player = new Player { NetId = 1, RunState = run };
        run.Players = [player, new Player { NetId = 2, RunState = run }];
        LocalContext.NetId = player.NetId;
        var upgraded = new CardModel("STRIKE") { CurrentUpgradeLevel = 1, IsUpgradable = false };
        var strike = new CardModel("STRIKE");
        var curse = new CardModel("DOUBT");
        CardModel[] modelDeck = [upgraded, strike, curse];
        player.Deck = new(PileType.Deck) { Cards = modelDeck };
        foreach (var card in modelDeck)
        {
            card.Owner = player;
            card.Pile = player.Deck;
        }

        Dictionary<string, object?> OpenContext(string selector, string kind, string type, string? id, string method)
        {
            var opener = new Dictionary<string, object?>
            {
                ["kind"] = kind, ["model_type"] = type, ["model_id"] = id, ["method"] = method
            };
            DeckDecision = new()
            {
                ["known"] = true, ["screen"] = "deck", ["selector"] = selector, ["in_combat"] = false,
                ["chooser_player_id"] = player.NetId.ToString(), ["opener"] = opener, ["outer_selectors"] = new List<string>()
            };
            return opener;
        }

        EventModel ShowEvent(EventModel canonical, string selector, string method)
        {
            var local = new EventModel(canonical.Id, canonical.Title) { CanonicalInstance = canonical, Owner = player };
            run.CurrentRoom = new EventRoom(canonical, local);
            OpenContext(selector, "event", canonical.GetType().Name, canonical.Id.Entry, method);
            return local;
        }

        Dictionary<string, object?> Read(NCardGridSelectionScreen screen)
        {
            NOverlayStack.Instance!.Top = screen;
            return BuildCardSelectState(screen, run, LocalContext.GetMe(run));
        }

        static List<Dictionary<string, object?>> Rows(Dictionary<string, object?> state)
            => (List<Dictionary<string, object?>>)state["cards"]!;

        void Match(Dictionary<string, object?> state, params int[] deckPositions)
        {
            var rows = Rows(state);
            Check(rows.Select(row => (int)row["deck_index"]!).SequenceEqual(deckPositions), "selection joins only original deck references");
            Check(rows.Select(row => (int)row["index"]!).SequenceEqual(Enumerable.Range(0, rows.Count)),
                "indices for operations remain in display order");
            Check(rows.All(row => !row.ContainsKey("uid")), "permanent deck rows have no combat UID");
        }

        void Unconfirmed(NCardGridSelectionScreen screen)
        {
            var state = Read(screen);
            Check(Rows(state).All(row => !row.ContainsKey("deck_index"))
                && state.GetValueOrDefault("unavailable_reasons") is Dictionary<string, string> reasons
                && reasons.ContainsKey("deck_index"), "unconfirmed deck context has only a screen-level reason");
        }

        ShowEvent(new DoorsOfLightAndDark(), "FromDeckForUpgrade", "Light");
        var upgrade = new NDeckUpgradeSelectScreen(new NCardGrid(new CardModel[] { strike }));
        Match(Read(upgrade), 1);
        var wrongClass = new NDeckCardSelectScreen(new NCardGrid(new CardModel[] { strike }));
        Unconfirmed(wrongClass);

        var local = ShowEvent(new DoorsOfLightAndDark(), "FromDeckGeneric", "Dark");
        DeckDecision!["outer_selectors"] = new List<string> { "FromDeckForRemoval" };
        var removal = new NDeckCardSelectScreen(new NCardGrid(new CardModel[] { curse, upgraded, strike })) { PreviewAtLimit = true };
        removal.SetPrefs(1, 1);
        var state = Read(removal);
        Match(state, 2, 0, 1); // curse-first display order
        Check(Equals(ExecuteSelectGridCard(removal, 1)["status"], "ok") && ReferenceEquals(removal.LastCard, upgraded),
            "action index picks the upgraded Strike from the displayed row");
        state = Read(removal);
        Match(state, 2, 0, 1);
        Check(state["preview_showing"] is true && state["can_confirm"] is true
            && Equals(state["selected_count"], 1) && Equals(state["required_count"], 1)
            && Rows(state).Select(row => (bool)row["selected"]!).SequenceEqual([false, true, false]),
            "selection and confirmation describe the same original card");
        var previewCards = (List<Dictionary<string, object?>>)state["preview_cards"]!;
        Check(previewCards.Count == 1 && !previewCards[0].ContainsKey("deck_index"), "display copy is not a new target");
        var markdown = new StringBuilder();
        FormatCardSelectMarkdown(markdown, state);
        Check(markdown.ToString().Contains("Deck index: 0") && markdown.ToString().Contains("[x] [1]"), "Markdown shows both indices");

        DeckDecision["chooser_player_id"] = "2";
        Unconfirmed(removal);
        DeckDecision["chooser_player_id"] = "1";
        DeckDecision["in_combat"] = true;
        Unconfirmed(removal);
        DeckDecision["in_combat"] = false;
        DeckDecision["known"] = false;
        Unconfirmed(removal);
        DeckDecision["known"] = true;
        local.Owner = run.Players[1];
        Unconfirmed(removal);
        local.Owner = player;
        var canonical = local.CanonicalInstance;
        local.CanonicalInstance = new DoorsOfLightAndDark();
        Unconfirmed(removal);
        local.CanonicalInstance = canonical;

        DeckDecision["outer_selectors"] = new List<string>();
        Unconfirmed(removal);
        DeckDecision["selector"] = "FromDeckForRemoval";
        Match(Read(removal), 2, 0, 1);
        var opener = (Dictionary<string, object?>)DeckDecision["opener"]!;
        opener["method"] = "Light";
        Unconfirmed(removal);
        opener["method"] = "Dark";
        opener["model_id"] = "DIFFERENT_EVENT";
        Unconfirmed(removal);
        opener["model_id"] = "DOORS_OF_LIGHT_AND_DARK";

        var detached = new CardModel("STRIKE") { Owner = player, Pile = player.Deck };
        var clone = Read(new NDeckCardSelectScreen(new NCardGrid(new CardModel[] { detached })));
        var row = Rows(clone).Single();
        Check(row["deck_index"] == null && ((Dictionary<string, string>)row["unavailable_reasons"]!).ContainsKey("deck_index"),
            "ID and appearance cannot match a detached card");
        modelDeck[1] = upgraded;
        var duplicateDeck = Read(new NDeckCardSelectScreen(new NCardGrid(new CardModel[] { upgraded })));
        Check(Rows(duplicateDeck)[0]["deck_index"] == null, "duplicate deck references have no unique index");
        modelDeck[1] = strike;
        var duplicateGrid = Read(new NDeckCardSelectScreen(new NCardGrid(new CardModel[] { upgraded, upgraded })));
        Check(Rows(duplicateGrid).All(row => row["deck_index"] == null), "duplicate candidate references are unconfirmed");
        strike.Pile = new(PileType.Deck);
        Check(Rows(Read(new NDeckCardSelectScreen(new NCardGrid(new CardModel[] { strike }))))[0]["deck_index"] == null, "wrong pile is unconfirmed");
        strike.Pile = player.Deck;

        ShowEvent(new AromaOfChaos(), "FromDeckForTransformation", "LetGo");
        var transform = new NDeckTransformSelectScreen(new NCardGrid(new CardModel[] { curse, strike }));
        Match(Read(transform), 2, 1);
        ShowEvent(new Trial(), "FromDeckForTransformation", "NondescriptInnocent");
        Match(Read(transform), 2, 1); // Doubt is already in the deck when the list opens.
        // The option published deck_index = old deck size for this Doubt (pending_additions). The old one keeps its own index.
        var addedDoubt = new CardModel("DOUBT") { Owner = player };
        void SetDeck(IReadOnlyList<CardModel> cards)
        {
            player.Deck = new(PileType.Deck) { Cards = cards };
            foreach (var card in cards) card.Pile = player.Deck;
        }
        SetDeck([.. modelDeck, addedDoubt]);
        var trialList = new NDeckTransformSelectScreen(new NCardGrid(new CardModel[] { curse, addedDoubt, upgraded, strike }));
        Match(Read(trialList), 2, modelDeck.Length, 0, 1);
        SetDeck(modelDeck);
        ShowEvent(new EndlessConveyor(), "FromDeckForTransformation", "JellyLiver");
        Match(Read(transform), 2, 1);
        ShowEvent(new WoodCarvings(), "FromDeckGeneric", "Bird");
        Match(Read(wrongClass), 1);
        run.CurrentRoom = new AbstractRoom();
        Check(!Rows(Read(wrongClass))[0].ContainsKey("deck_index"), "another room does not inherit the event join");

        run.CurrentRoom = new MerchantRoom();
        OpenContext("FromDeckForRemoval", "other", "MerchantCardRemovalEntry", null, "DoCardRemoval");
        Match(Read(removal), 2, 0, 1);

        int pickupChecks = Checks;
        var mirror = OpenContext("FromDeckGeneric", "relic", "DollysMirror", "DOLLYS_MIRROR", "AfterObtained");
        Match(Read(removal), 2, 0, 1);
        mirror["model_id"] = "ANOTHER_RELIC";
        Unconfirmed(removal);
        mirror["model_id"] = "DOLLYS_MIRROR";
        DeckDecision!["outer_selectors"] = new List<string> { "FromDeckForRemoval" };
        Unconfirmed(removal);
        DeckDecision["outer_selectors"] = new List<string>();
        var mirrorClone = new CardModel("STRIKE") { Owner = player, Pile = player.Deck };
        Check(Rows(Read(new NDeckCardSelectScreen(new NCardGrid(new[] { mirrorClone }))))[0]["deck_index"] == null,
            "mirror candidate with the same ID and no matching reference has no position");

        var pael = ShowEvent(new Pael(), "FromDeckForRemoval", "unused");
        OpenContext("FromDeckForRemoval", "relic", "PaelsTooth", "PAELS_TOOTH", "AfterObtained");
        Match(Read(removal), 2, 0, 1);
        DeckDecision!["selector"] = "FromDeckGeneric";
        Unconfirmed(removal);
        DeckDecision["outer_selectors"] = new List<string> { "FromDeckForRemoval" };
        Match(Read(removal), 2, 0, 1);
        DeckDecision["chooser_player_id"] = "2";
        Unconfirmed(removal);
        DeckDecision["chooser_player_id"] = "1";
        pael.IsFinished = true;
        Unconfirmed(removal);
        pael.IsFinished = false;
        Check(Rows(Read(upgrade)).All(row => !row.ContainsKey("deck_index")),
            "tooth cannot join an upgrade screen");

        ShowEvent(new Tezcatara(), "FromDeckForUpgrade", "unused");
        var cookie = OpenContext("FromDeckForUpgrade", "relic", "YummyCookie", "YUMMY_COOKIE", "AfterObtained");
        Match(Read(upgrade), 1);
        cookie["method"] = "Other";
        Unconfirmed(upgrade);
        cookie["method"] = "AfterObtained";
        run.CurrentRoom = new EventRoom(pael.CanonicalInstance, pael);
        var outOfScope = Read(upgrade);
        Check(Rows(outOfScope).All(row => !row.ContainsKey("deck_index")) && !outOfScope.ContainsKey("unavailable_reasons"),
            "cookie outside Tezcatara keeps the original upgrade state");
        OpenContext("FromDeckGeneric", "relic", "OtherRelic", "OTHER", "AfterObtained");
        var unrelated = new NDeckCardSelectScreen(new NCardGrid(new[] { strike, upgraded }));
        outOfScope = Read(unrelated);
        Check(Rows(outOfScope).All(row => !row.ContainsKey("deck_index")) && !outOfScope.ContainsKey("unavailable_reasons")
            && Equals(ExecuteSelectGridCard(unrelated, 1)["status"], "ok") && ReferenceEquals(unrelated.LastCard, upgraded),
            "another relic in Pael retains the original state and grid action");
        Console.WriteLine($"Pickup deck selection: {Checks - pickupChecks} checks passed (included in CardSelectContract)");

        run.CurrentRoom = new RestSiteRoom();
        OpenContext("FromDeckForUpgrade", "rest_site_option", "SmithRestSiteOption", null, "OnSelect");
        Match(Read(upgrade), 1);
        run.GameMode = GameMode.Blitz;
        Check(!Rows(Read(upgrade))[0].ContainsKey("deck_index"), "Blitz adds no deck indices");

        DeckDecision = null;
        LocalContext.NetId = null;
        NOverlayStack.Instance!.Top = null;
    }
}
