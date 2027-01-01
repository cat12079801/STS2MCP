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
        // Trial.MerchantInnocent: Shame is last in the deck but cannot be upgraded, so the list keeps the old positions.
        SetDeck([.. modelDeck, new CardModel("SHAME") { Owner = player, IsUpgradable = false }]);
        ShowEvent(new Trial(), "FromDeckForUpgrade", "MerchantInnocent");
        Match(Read(upgrade), 1);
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
        run.GameMode = GameMode.Standard;

        int cageChecks = Checks;
        var sameStrike = new CardModel("STRIKE") { Owner = player };
        var clumsy = new CardModel("CLUMSY") { Owner = player, Type = CardType.Curse };
        CardModel[] cageDeck = [strike, sameStrike, clumsy];
        SetDeck(cageDeck);
        var darv = ShowEvent(new Darv(), "FromDeckForRemoval", "unused");
        var darvRoom = run.CurrentRoom;
        var cage = OpenContext("FromDeckForRemoval", "relic", "EmptyCage", "EMPTY_CAGE", "AfterObtained");
        cage["call_stack"] = new List<string> { "AncientEventModel.<RelicOption" };
        var cageGrid = new NDeckCardSelectScreen(new NCardGrid(new[] { clumsy, strike, sameStrike })) { PreviewAtLimit = true };
        cageGrid.SetPrefs(2, 2);
        state = Read(cageGrid);
        Check(Rows(state).All(row => row.GetValueOrDefault("deck_index") is int),
            "Empty Cage publishes each candidate's deck_index from the DARV blessing");
        Match(state, 2, 0, 1);
        Check(!state.ContainsKey("pickup_transform"), "Empty Cage uses the removal grid");
        Check(Equals(ExecuteSelectGridCard(cageGrid, 2)["status"], "ok") && ReferenceEquals(cageGrid.LastCard, sameStrike),
            "action index identifies the second identical Strike");
        state = Read(cageGrid);
        Match(state, 2, 0, 1);
        Check(Equals(state["selected_count"], 1) && Rows(state)[2]["selected"] is true && state["preview_showing"] is false,
            "partial selection keeps the same deck indices");
        Check(Equals(ExecuteSelectGridCard(cageGrid, 1)["status"], "ok") && ReferenceEquals(cageGrid.LastCard, strike),
            "action index identifies the first identical Strike");
        state = Read(cageGrid);
        Match(state, 2, 0, 1);
        Check(state["preview_showing"] is true && state["can_confirm"] is true && Equals(state["required_count"], 2)
            && ((List<Dictionary<string, object?>>)state["preview_cards"]!).Count == 2, "two selections open the confirmation preview");

        cage["call_stack"] = new List<string> { "AncientEventModel.RelicOption" };
        DeckDecision!["selector"] = "FromDeckGeneric";
        DeckDecision["outer_selectors"] = new List<string> { "FromDeckForRemoval" };
        Match(Read(cageGrid), 2, 0, 1);
        DeckDecision["outer_selectors"] = new List<string>();
        Unconfirmed(cageGrid);
        DeckDecision["selector"] = "FromDeckForRemoval";
        cage["call_stack"] = new List<string> { "RelicReward.OnSelect" };
        Unconfirmed(cageGrid);
        cage["call_stack"] = new List<string> { "RelicConsoleCmd.Process" };
        Unconfirmed(cageGrid);
        cage.Remove("call_stack");
        Unconfirmed(cageGrid);
        cage["call_stack"] = new List<string> { "AncientEventModel.RelicOption" };
        cage["method"] = "Other";
        Unconfirmed(cageGrid);
        cage["method"] = "AfterObtained";
        foreach (string field in new[] { "kind", "model_type", "model_id" })
        {
            var expected = cage[field];
            cage[field] = "other";
            Check(Rows(Read(cageGrid)).All(row => !row.ContainsKey("deck_index")), $"Empty Cage requires the opener's {field}");
            cage[field] = expected;
        }
        DeckDecision["chooser_player_id"] = "2";
        Unconfirmed(cageGrid);
        DeckDecision["chooser_player_id"] = "1";
        DeckDecision["in_combat"] = true;
        Unconfirmed(cageGrid);
        DeckDecision["in_combat"] = false;
        DeckDecision["known"] = false;
        Unconfirmed(cageGrid);
        DeckDecision["known"] = true;
        DeckDecision["screen"] = "other";
        Unconfirmed(cageGrid);
        DeckDecision["screen"] = "deck";
        darv.IsFinished = true;
        Unconfirmed(cageGrid);
        darv.IsFinished = false;
        darv.Owner = run.Players[1];
        Unconfirmed(cageGrid);
        darv.Owner = player;
        var canonicalDarv = darv.CanonicalInstance;
        darv.CanonicalInstance = new Darv();
        Unconfirmed(cageGrid);
        darv.CanonicalInstance = canonicalDarv;
        RunManager.Instance.IsChangingRooms = true;
        Unconfirmed(cageGrid);
        RunManager.Instance.IsChangingRooms = false;
        run.CurrentRoom = new AbstractRoom();
        Check(Rows(Read(cageGrid)).All(row => !row.ContainsKey("deck_index")), "Empty Cage in another room has no positions");
        run.CurrentRoom = darvRoom;
        Check(Rows(Read(upgrade)).All(row => !row.ContainsKey("deck_index")), "Empty Cage requires the removal screen class");
        run.GameMode = GameMode.Blitz;
        Check(Rows(Read(cageGrid)).All(row => !row.ContainsKey("deck_index")), "Empty Cage in Blitz has no positions");
        run.GameMode = GameMode.Standard;

        void UnresolvedRows(CardModel[] candidates, int failedRow, string reason)
        {
            var unresolved = Read(new NDeckCardSelectScreen(new NCardGrid(candidates)));
            var rows = Rows(unresolved);
            Check(rows.All(row => row.GetValueOrDefault("deck_index") == null)
                && unresolved.GetValueOrDefault("unavailable_reasons") is Dictionary<string, string> reasons
                && reasons.ContainsKey("deck_index"), reason);
            Check(rows[failedRow].GetValueOrDefault("unavailable_reasons") is Dictionary<string, string> rowReasons
                && rowReasons.ContainsKey("deck_index"), "failed candidate retains the row-level deck_index reason");
        }

        var copy = new CardModel("STRIKE") { Owner = player, Pile = player.Deck };
        UnresolvedRows([clumsy, strike, copy], 2, "a display-identical copy invalidates the Empty Cage join");
        UnresolvedRows([clumsy, strike, strike], 1, "a duplicate grid reference invalidates the Empty Cage join");
        cageDeck[1] = strike;
        UnresolvedRows([clumsy, strike], 1, "a duplicate deck reference invalidates the Empty Cage join");
        cageDeck[1] = sameStrike;
        sameStrike.Owner = run.Players[1];
        UnresolvedRows([clumsy, strike, sameStrike], 2, "another player's card invalidates the Empty Cage join");
        sameStrike.Owner = player;
        sameStrike.Pile = new(PileType.Deck);
        UnresolvedRows([clumsy, strike, sameStrike], 2, "a card from another pile invalidates the Empty Cage join");
        sameStrike.Pile = player.Deck;
        player.Deck = null;
        UnresolvedRows([clumsy, strike, sameStrike], 0, "an unreadable deck invalidates the Empty Cage join");
        SetDeck(cageDeck);
        var unreadable = Read(new NDeckCardSelectScreen(null));
        Check(unreadable["cards"] == null && unreadable.GetValueOrDefault("unavailable_reasons") is Dictionary<string, string> missing
            && missing.ContainsKey("deck_index"), "an unreadable grid has a screen-level reason");
        Match(Read(cageGrid), 2, 0, 1);

        _headlessRun = new HeadlessRunView();
        try
        {
            var grid = new HeadlessGrid("FromDeckGeneric", [clumsy, strike, sameStrike], [2], 2, 2,
                Cancelable: false, ManualConfirm: false, Preview: false, null, null, null, null);
            DeckDecision["selector"] = grid.Method;
            DeckDecision["outer_selectors"] = new List<string> { "FromDeckForRemoval" };
            var result = new Dictionary<string, object?>();
            AttachHeadlessGrid(result, run, grid);
            state = (Dictionary<string, object?>)result["card_select"]!;
            Match(state, 2, 0, 1);
            Check(Equals(state["selected_count"], 1) && Rows(state)[2]["selected"] is true,
                "headless removal uses the actual GridCards references and selection");
            copy.Pile = player.Deck;
            AttachHeadlessGrid(result, run, grid with { Cards = [clumsy, strike, copy] });
            state = (Dictionary<string, object?>)result["card_select"]!;
            Check(Rows(state).All(row => row.GetValueOrDefault("deck_index") == null)
                && state.GetValueOrDefault("unavailable_reasons") is Dictionary<string, string> reasons
                && reasons.ContainsKey("deck_index"), "headless removal rejects a partial join");
            Check(_headlessRun.GridCards == null, "headless candidate references are cleared after the read");
        }
        finally { _headlessRun = null; }

        Console.WriteLine($"Empty Cage deck selection: {Checks - cageChecks} checks passed (included in CardSelectContract)");

        int cookChecks = Checks;
        var cookRoom = new RestSiteRoom();
        run.CurrentRoom = cookRoom;
        foreach (bool headless in new[] { false, true })
        {
            var cook = OpenContext("FromDeckForRemoval", "rest_site_option", "CookRestSiteOption", null, "OnSelect");
            var decision = DeckDecision!;
            CardModel[] candidates = [clumsy, strike, sameStrike];
            Dictionary<string, object?> ReadCook(params CardModel[] cards)
            {
                if (!headless)
                {
                    var screen = new NDeckCardSelectScreen(new NCardGrid(cards));
                    screen.SetPrefs(2, 2);
                    return Read(screen);
                }

                _headlessRun = new HeadlessRunView();
                try
                {
                    var grid = new HeadlessGrid("FromDeckGeneric", cards, [], 2, 2,
                        Cancelable: true, ManualConfirm: true, Preview: false, null, null, null, null);
                    var result = new Dictionary<string, object?>();
                    AttachHeadlessGrid(result, run, grid);
                    return (Dictionary<string, object?>)result["card_select"]!;
                }
                finally { _headlessRun = null; }
            }

            static bool HasDeckIndexReason(Dictionary<string, object?> row)
                => row.GetValueOrDefault("unavailable_reasons") is Dictionary<string, string> reasons
                    && reasons.ContainsKey("deck_index");

            void UnconfirmedCook(string reason)
            {
                var observed = ReadCook(candidates);
                Check(Rows(observed).All(row => !row.ContainsKey("deck_index")) && HasDeckIndexReason(observed), reason);
            }

            void RejectPartialCook(CardModel[] cards, int failedRow, string reason)
            {
                var observed = ReadCook(cards);
                var rows = Rows(observed);
                Check(rows.All(row => row.ContainsKey("deck_index") && row["deck_index"] == null)
                    && HasDeckIndexReason(observed) && HasDeckIndexReason(rows[failedRow]), reason);
            }

            var opened = ReadCook(candidates);
            Match(opened, 2, 0, 1);
            Check(Equals(opened["required_count"], 2), "Cook exposes the fixed two-card requirement");
            var twoCandidates = ReadCook(strike, sameStrike);
            Match(twoCandidates, 0, 1);
            Check(Equals(twoCandidates["selected_count"], 0) && twoCandidates["can_confirm"] is false,
                "Cook exposes both candidates before either is selected");
            if (headless)
                Check(twoCandidates["can_cancel"] is true, "headless Cook exposes the cancelable grid");
            decision["selector"] = "FromDeckGeneric";
            decision["outer_selectors"] = new List<string> { "FromDeckForRemoval" };
            Match(ReadCook(candidates), 2, 0, 1);
            decision["outer_selectors"] = new List<string>();
            UnconfirmedCook("Cook requires a removal selector, not standalone FromDeckGeneric");
            decision["selector"] = "FromDeckForUpgrade";
            UnconfirmedCook("Cook rejects an unrelated selector");
            decision["selector"] = "FromDeckForRemoval";

            foreach (string field in new[] { "kind", "method" })
            {
                var expected = cook[field];
                cook[field] = "other";
                UnconfirmedCook($"Cook requires the matching opener {field}");
                cook[field] = expected;
            }
            cook["model_type"] = "CloneRestSiteOption";
            var other = ReadCook(candidates);
            Check(Rows(other).All(row => !row.ContainsKey("deck_index")) && !HasDeckIndexReason(other),
                "another known rest site option remains outside the deck-index contract");
            cook["model_type"] = "CookRestSiteOption";
            decision.Remove("opener");
            UnconfirmedCook("an unreadable opener leaves the rest site deck selection unconfirmed");
            decision["opener"] = cook;
            decision["chooser_player_id"] = "2";
            UnconfirmedCook("Cook rejects another chooser");
            decision["chooser_player_id"] = "1";
            decision["known"] = false;
            UnconfirmedCook("Cook requires a known decision context");
            decision["known"] = true;
            decision["screen"] = "other";
            UnconfirmedCook("Cook requires the deck decision context");
            decision["screen"] = "deck";
            decision["in_combat"] = true;
            UnconfirmedCook("Cook requires an out-of-combat decision context");
            decision["in_combat"] = false;
            RunManager.Instance.IsChangingRooms = true;
            UnconfirmedCook("Cook rejects a room transition");
            RunManager.Instance.IsChangingRooms = false;

            RejectPartialCook([clumsy, strike, copy], 2, "a display-identical copy invalidates the Cook join");
            RejectPartialCook([clumsy, strike, strike], 1, "a duplicate grid reference invalidates the Cook join");
            cageDeck[1] = strike;
            RejectPartialCook([clumsy, strike], 1, "a duplicate deck reference invalidates the Cook join");
            cageDeck[1] = sameStrike;
            sameStrike.Owner = run.Players[1];
            RejectPartialCook(candidates, 2, "another owner's card invalidates the Cook join");
            sameStrike.Owner = player;
            sameStrike.Pile = null;
            RejectPartialCook(candidates, 2, "an unverified pile invalidates the Cook join");
            sameStrike.Pile = player.Deck;

            run.CurrentRoom = new AbstractRoom();
            Check(Rows(ReadCook(candidates)).All(row => !row.ContainsKey("deck_index")), "Cook requires a rest site");
            run.CurrentRoom = cookRoom;
            run.GameMode = GameMode.Blitz;
            Check(Rows(ReadCook(candidates)).All(row => !row.ContainsKey("deck_index")), "Cook adds no deck indices in Blitz");
            run.GameMode = GameMode.Standard;
        }
        Console.WriteLine($"Cook deck selection: {Checks - cookChecks} checks passed (included in CardSelectContract)");

        // PreservedFog.AfterObtained: FromDeckForRemoval(3) lists curses first and leaves Eternal cards out.
        int fogChecks = Checks;
        var defend = new CardModel("DEFEND") { Owner = player };
        var eternal = new CardModel("ASCENDERS_BANE") { Owner = player, Type = CardType.Curse };
        SetDeck([strike, eternal, sameStrike, clumsy, defend]);
        var vakuu = ShowEvent(new Vakuu(), "FromDeckForRemoval", "unused");
        var vakuuRoom = run.CurrentRoom;
        var fog = OpenContext("FromDeckForRemoval", "relic", "PreservedFog", "PRESERVED_FOG", "AfterObtained");
        fog["call_stack"] = new List<string> { "AncientEventModel.<RelicOption" };
        var fogGrid = new NDeckCardSelectScreen(new NCardGrid(new[] { clumsy, strike, sameStrike, defend })) { PreviewAtLimit = true };
        fogGrid.SetPrefs(3, 3);
        foreach (int pick in new[] { 2, 0, 1 })
        {
            state = Read(fogGrid);
            Match(state, 3, 0, 2, 4);
            Check(state["preview_showing"] is false && !state.ContainsKey("pickup_transform"), "Preserved Fog waits for the third card");
            Check(Equals(ExecuteSelectGridCard(fogGrid, pick)["status"], "ok"), "Preserved Fog selects by the screen index");
        }
        state = Read(fogGrid);
        Match(state, 3, 0, 2, 4);
        Check(Equals(state["selected_count"], 3) && Equals(state["required_count"], 3) && state["preview_showing"] is true
            && state["can_confirm"] is true && Rows(state).Select(row => (bool)row["selected"]!).SequenceEqual([true, true, true, false])
            && ((List<Dictionary<string, object?>>)state["preview_cards"]!).Count == 3, "three selections open the confirmation preview");
        DeckDecision!["selector"] = "FromDeckGeneric";
        DeckDecision["outer_selectors"] = new List<string> { "FromDeckForRemoval" };
        Match(Read(fogGrid), 3, 0, 2, 4);
        DeckDecision["outer_selectors"] = new List<string>();
        Unconfirmed(fogGrid);
        DeckDecision["selector"] = "FromDeckForRemoval";
        foreach (string source in new[] { "RelicReward.OnSelect", "RelicConsoleCmd.Process" })
        {
            fog["call_stack"] = new List<string> { source };
            Unconfirmed(fogGrid);
        }
        fog["call_stack"] = new List<string> { "AncientEventModel.RelicOption" };
        foreach (string field in new[] { "kind", "model_type", "model_id" })
        {
            var expected = fog[field];
            fog[field] = "other";
            Check(Rows(Read(fogGrid)).All(row => !row.ContainsKey("deck_index")), $"Preserved Fog requires the opener's {field}");
            fog[field] = expected;
        }
        (fog["model_type"], fog["model_id"]) = ("EmptyCage", "EMPTY_CAGE");
        Check(Rows(Read(fogGrid)).All(row => !row.ContainsKey("deck_index")), "Empty Cage has no positions in Vakuu's room");
        (fog["model_type"], fog["model_id"]) = ("PreservedFog", "PRESERVED_FOG");
        run.CurrentRoom = darvRoom;
        Check(Rows(Read(fogGrid)).All(row => !row.ContainsKey("deck_index")), "Preserved Fog has no positions in Darv's room");
        run.CurrentRoom = vakuuRoom;
        vakuu.IsFinished = true;
        Unconfirmed(fogGrid);
        vakuu.IsFinished = false;
        run.GameMode = GameMode.Blitz;
        Check(Rows(Read(fogGrid)).All(row => !row.ContainsKey("deck_index")), "Preserved Fog in Blitz has no positions");
        run.GameMode = GameMode.Standard;
        UnresolvedRows([clumsy, strike, copy, defend], 2, "a display-identical copy invalidates the Preserved Fog join");
        Match(Read(fogGrid), 3, 0, 2, 4);
        _headlessRun = new HeadlessRunView();
        try
        {
            var result = new Dictionary<string, object?>();
            AttachHeadlessGrid(result, run, new HeadlessGrid("FromDeckForRemoval", [clumsy, strike, sameStrike, defend], [2, 0], 3, 3,
                Cancelable: false, ManualConfirm: false, Preview: false, null, null, null, null));
            state = (Dictionary<string, object?>)result["card_select"]!;
            Match(state, 3, 0, 2, 4);
            Check(Equals(state["selected_count"], 2), "headless Preserved Fog keeps the same positions and selection");
        }
        finally { _headlessRun = null; }
        Console.WriteLine($"Preserved Fog deck selection: {Checks - fogChecks} checks passed (included in CardSelectContract)");

        int neowRemovalChecks = Checks;
        ShowEvent(new Neow(), "FromDeckForRemoval", "unused");
        var neowRoom = run.CurrentRoom;
        CardModel[] neowCandidates = [clumsy, strike, sameStrike, defend];
        _headlessRun = new HeadlessRunView();
        try
        {
            foreach (var (type, id, count) in new[]
            {
                ("PreciseScissors", "PRECISE_SCISSORS", 1),
                ("PrecariousShears", "PRECARIOUS_SHEARS", 2)
            })
            {
                var neowOpener = OpenContext("FromDeckGeneric", "relic", type, id, "AfterObtained");
                neowOpener["call_stack"] = new List<string> { "AncientEventModel.<RelicOption" };
                DeckDecision!["outer_selectors"] = new List<string> { "FromDeckForRemoval" };
                var grid = new NDeckCardSelectScreen(new NCardGrid(neowCandidates));
                grid.SetPrefs(count, count);
                state = Read(grid);
                Match(state, 3, 0, 2, 4);
                Check(Equals(state["required_count"], count) && !state.ContainsKey("pickup_transform"),
                    $"{type} publishes positions on Neow's removal screen");

                Dictionary<string, object?> ReadHeadless()
                {
                    DeckDecision!["selector"] = "FromDeckForRemoval";
                    DeckDecision["outer_selectors"] = new List<string>();
                    var result = new Dictionary<string, object?>();
                    AttachHeadlessGrid(result, run, new HeadlessGrid("FromDeckForRemoval", neowCandidates, [], count, count,
                        Cancelable: false, ManualConfirm: false, Preview: false, null, null, null, null));
                    return (Dictionary<string, object?>)result["card_select"]!;
                }

                Match(ReadHeadless(), 3, 0, 2, 4);
                neowOpener["call_stack"] = new List<string> { "RelicReward.OnSelect" };
                Unconfirmed(grid);
                Check(Rows(ReadHeadless()).All(row => !row.ContainsKey("deck_index")), $"reward {type} has no headless positions");

                neowOpener["call_stack"] = new List<string> { "AncientEventModel.RelicOption" };
                run.CurrentRoom = darvRoom;
                Check(Rows(Read(grid)).All(row => !row.ContainsKey("deck_index")), $"{type} has no positions in Darv's room");
                Check(Rows(ReadHeadless()).All(row => !row.ContainsKey("deck_index")), $"{type} has no headless positions in Darv's room");
                run.CurrentRoom = neowRoom;
            }
        }
        finally { _headlessRun = null; }
        Console.WriteLine($"Neow removal deck selection: {Checks - neowRemovalChecks} checks passed (included in CardSelectContract)");

        DeckDecision = null;
        LocalContext.NetId = null;
        NOverlayStack.Instance!.Top = null;
    }
}
