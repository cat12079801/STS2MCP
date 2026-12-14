using System.Text;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void CheckEventRelicOffers()
    {
        int initialChecks = _checks;
        using var fixture = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "event-relic-offers.json")));
        var expected = fixture.RootElement;
        var player = new Player(new CardPile([]));
        var run = new RunState { Players = [player] };
        player.RunState = run;

        EventRoom Open(EventModel canonical, EventModel local, string page, params EventOption[] opts)
        {
            local.Owner = player;
            local.Description = new("events", canonical.Id.Entry + ".pages." + page + ".description");
            local.CurrentOptions = opts;
            var room = new EventRoom(canonical, local);
            run.CurrentRoom = room;
            var buttons = opts.Select((option, index) =>
            {
                var button = new NEventOptionButton(option) { Event = local };
                button.SetIndex(index);
                return button;
            }).ToArray();
            NEventRoom.Instance = new NEventRoom { Buttons = buttons };
            return room;
        }

        JsonElement Snapshot(EventRoom room, bool multiplayer = false)
        {
            BeginStateWarnings();
            var output = multiplayer ? BuildMultiplayerEventState(room, run, player, null) : BuildEventState(room, run, player, null);
            EndStateWarnings(output);
            return JsonSerializer.SerializeToElement(output, WireOptions);
        }

        static JsonElement Row(JsonElement state, int index) => state.GetProperty("options")[index];
        static JsonElement Offer(JsonElement state, int index) => Row(state, index).GetProperty("relic_offer");
        static HoverTip Tip(RelicModel relic) =>
            new(relic.Id.Entry, relic.Title.GetFormattedText(), relic.Id.Entry + " tip", relic.CanonicalInstance);
        static LocString Desc(string key, params (string Variable, object Value)[] vars)
        {
            var loc = new LocString("選択肢の説明")
            {
                LocEntryKey = key,
                RawText = string.Join("／", vars.Select(entry => "{" + entry.Variable + "}"))
            };
            foreach (var (variable, value) in vars) loc.Variables.Add(variable, value);
            return loc;
        }

        static EventOption Option(string key, LocString? desc = null, params IHoverTip[] tips) =>
            new(new LocString("events", key + ".title"), desc ?? Desc(key + ".description"))
            { TextKey = key, HoverTips = tips };

        void Unknown(JsonElement offer, string reason)
        {
            Check(!offer.GetProperty("known").GetBoolean(), $"offer with {reason} fails closed");
            Check(offer.GetProperty("gain").ValueKind == JsonValueKind.Null &&
                offer.GetProperty("give").ValueKind == JsonValueKind.Null, $"offer with {reason} never publishes a partial exchange");
            Check(offer.GetProperty("unavailable_reasons").TryGetProperty(reason, out _), $"offer reports {reason}");
        }

        var statue = new SunkenStatue();
        var statueLocal = new SunkenStatue { CanonicalInstance = statue };
        var sword = ModelDb.Relic<SwordOfStone>();
        const string grab = "SUNKEN_STATUE.pages.INITIAL.options.GRAB_SWORD";
        var swordOption = Option(grab, Desc(grab + ".description", ("Relic", new StringVar(sword.Title.GetFormattedText()))), Tip(sword));
        var water = Option("SUNKEN_STATUE.pages.INITIAL.options.DIVE_INTO_WATER") with { WillKillPlayer = _ => true };
        var statueRoom = Open(statue, statueLocal, "INITIAL", swordOption, water);
        var statueState = Snapshot(statueRoom);
        Check(JsonElement.DeepEquals(Offer(statueState, 0), expected.GetProperty("sword")),
            "fixed sword matches the synthetic wire fixture");
        Check(!Row(statueState, 1).TryGetProperty("relic_offer", out _) &&
            Row(statueState, 1).GetProperty("will_kill_player").GetBoolean(), "water keeps its existing lethal verdict");
        Check(JsonElement.DeepEquals(statueState, Snapshot(statueRoom)), "the sword state repeats byte-for-byte");
        Check(statueLocal.Rng.Next() == new Random(EventModel.RngSeed).Next() && player.Relics.Count == 0,
            "repeated sword reads preserve event RNG and inventory");
        JsonElement actionIndex = JsonSerializer.SerializeToElement(1);
        Check(ExecuteChooseEventOption(new() { ["index"] = actionIndex })["status"] is "ok" &&
            NEventRoom.Instance!.Buttons[1].Clicks == 1 && NEventRoom.Instance.Buttons[0].Clicks == 0,
            "choosing the water still clicks physical index 1");
        var foreign = new BattlewornDummy();
        var foreignRoom = Open(foreign, new BattlewornDummy { CanonicalInstance = foreign }, "INITIAL",
            swordOption, Option("BATTLEWORN_DUMMY.pages.INITIAL.options.SETTING_3"));
        var foreignState = Snapshot(foreignRoom);
        Check(foreignState.GetProperty("options").EnumerateArray().All(o => !o.TryGetProperty("relic_offer", out _)),
            "a foreign type with a sword key or later relic reward gains no offer");
        var failedRoom = Open(statue, statueLocal, "AFTER", swordOption, water);
        Unknown(Offer(Snapshot(failedRoom), 0), "page");
        failedRoom = Open(statue, new BattlewornDummy { CanonicalInstance = statue }, "INITIAL", swordOption, water);
        Unknown(Offer(Snapshot(failedRoom), 0), "local_event");
        failedRoom = Open(statue, statueLocal, "INITIAL", swordOption, water);
        NEventRoom.Instance!.Buttons[0].SetIndex(1);
        Unknown(Offer(Snapshot(failedRoom), 0), "button.index");
        failedRoom = Open(statue, statueLocal, "INITIAL", swordOption, water);
        statueLocal.CurrentOptions = [swordOption with { }, water];
        Unknown(Offer(Snapshot(failedRoom), 0), "current_options");
        failedRoom = Open(statue, statueLocal, "INITIAL", swordOption, water);
        statueLocal.Owner = new Player(new CardPile([])) { RunState = run };
        Unknown(Offer(Snapshot(failedRoom), 0), "owner");
        foreach (var state in new[] { "locked", "hidden", "disabled", "animating", "chosen", "finished", "multiplayer", "custom" })
        {
            var current = Open(statue, statueLocal, "INITIAL",
                swordOption with { IsLocked = state == "locked", WasChosen = state == "chosen" }, water);
            var button = NEventRoom.Instance!.Buttons[0];
            button.Visible = state != "hidden";
            button.IsEnabled = state != "disabled";
            if (state == "animating") button.MouseFilter = Control.MouseFilterEnum.Ignore;
            statueLocal.IsFinished = state == "finished";
            run.IsCustomGame = state == "custom";
            bool mp = state == "multiplayer";
            RunManager.Instance.NetService.Type = mp ? NetGameType.Host : NetGameType.Singleplayer;
            Check(!Row(Snapshot(current, mp), 0).TryGetProperty("relic_offer", out _), $"{state} sword row has no publication");
        }
        statueLocal.IsFinished = false;
        run.IsCustomGame = false;

        const string deepest = "COLOSSAL_FLOWER.pages.REACH_DEEPER_2.options.";
        const string coreTipId = "LocString with Title=relics.POLLINOUS_CORE.title and Description=relics.POLLINOUS_CORE.description";
        const string coreDescription = "4ターンごとに、追加でカードを2枚引く。";
        var colossalFlower = new ColossalFlower();
        var colossalFlowerLocal = new ColossalFlower { CanonicalInstance = colossalFlower };
        var core = ModelDb.Relic<PollinousCore>();
        var coreOption = Option(deepest + "POLLINOUS_CORE", null,
            new HoverTip(coreTipId, core.Title.GetFormattedText(), coreDescription, core.CanonicalInstance)) with
        {
            Title = new LocString("中心へ") { LocEntryKey = deepest + "POLLINOUS_CORE.title" },
            WillKillPlayer = _ => false
        };
        var deepestRoom = Open(colossalFlower, colossalFlowerLocal, "REACH_DEEPER_2",
            Option(deepest + "EXTRACT_INSTEAD"), coreOption);
        var deepestState = Snapshot(deepestRoom);
        var coreRow = Row(deepestState, 1);
        var coreTips = coreRow.GetProperty("keywords");
        Check(coreTips.GetArrayLength() == 1 && JsonElement.DeepEquals(coreTips[0],
            JsonSerializer.SerializeToElement(new { id = coreTipId, relic_id = "POLLINOUS_CORE", name = "花粉の核", description = coreDescription })),
            "flower's second row keeps the original tip ID and display and adds the canonical relic ID");
        var coreOffer = Offer(deepestState, 1);
        Check(coreOffer.GetProperty("known").GetBoolean() &&
            JsonElement.DeepEquals(coreOffer.GetProperty("gain").GetProperty("id"), coreTips[0].GetProperty("relic_id")),
            "the flower row's tip and existing relic offer agree on the gained relic");
        Check(coreRow.GetProperty("index").GetInt32() == 1 && !coreRow.GetProperty("will_kill_player").GetBoolean() &&
            !coreRow.TryGetProperty("relic_name", out _) && !coreRow.TryGetProperty("relic_description", out _),
            "the flower row keeps its index, lethal flag and hover-only relic display");
        var nectarRow = Row(deepestState, 0);
        Check(nectarRow.GetProperty("text_key").GetString() == deepest + "EXTRACT_INSTEAD" &&
            nectarRow.GetProperty("keywords").GetArrayLength() == 0 && !nectarRow.TryGetProperty("relic_offer", out _),
            "the nectar row keeps its existing state");
        Check(ExecuteChooseEventOption(new() { ["index"] = nectarRow.GetProperty("index") })["status"] is "ok" &&
            NEventRoom.Instance!.Buttons.Select(button => button.Clicks).SequenceEqual(new[] { 1, 0 }),
            "reading a relic tip leaves the nectar action mapped to the same button");

        foreach (var (canonical, local, page, key, relic, hasTip) in new (EventModel, EventModel, string, string, RelicModel, bool)[]
        {
            (new GraveOfTheForgotten(), new GraveOfTheForgotten(), "INITIAL", "ACCEPT", ModelDb.Relic<ForgottenSoul>(), true),
            (new RoomFullOfCheese(), new RoomFullOfCheese(), "INITIAL", "SEARCH", ModelDb.Relic<ChosenCheese>(), true),
            (new DrowningBeacon(), new DrowningBeacon(), "INITIAL", "CLIMB", ModelDb.Relic<FresnelLens>(), true),
            (new TeaMaster(), new TeaMaster(), "INITIAL", "BONE_TEA", ModelDb.Relic<BoneTea>(), false),
            (new TeaMaster(), new TeaMaster(), "INITIAL", "EMBER_TEA", ModelDb.Relic<EmberTea>(), false),
            (new TeaMaster(), new TeaMaster(), "INITIAL", "TEA_OF_DISCOURTESY", ModelDb.Relic<TeaOfDiscourtesy>(), false),
            (new MegaCrit.Sts2.Core.Models.Events.LostWisp(), new MegaCrit.Sts2.Core.Models.Events.LostWisp(), "INITIAL",
                "CLAIM", ModelDb.Relic<MegaCrit.Sts2.Core.Models.Relics.LostWisp>(), true),
            (new ShrineOfTheWarlord(), new ShrineOfTheWarlord(), "INITIAL", "TAKE_WINGS", ModelDb.Relic<MightyWings>(), true),
            (new RoundTeaParty(), new RoundTeaParty(), "INITIAL", "ENJOY_TEA", ModelDb.Relic<RoyalPoison>(), true),
            (new ThermaeNonupeipe(), new ThermaeNonupeipe(), "INITIAL", "THERMAL_BATHS", ModelDb.Relic<BathTowel>(), false),
            (new ThermaeNonupeipe(), new ThermaeNonupeipe(), "INITIAL", "PRIVATE_OASIS", ModelDb.Relic<BathRobes>(), false),
            (new WelcomeToWongos(), new WelcomeToWongos(), "INITIAL", "MYSTERY_BOX", ModelDb.Relic<WongosMysteryTicket>(), false),
            (new WarHistorianRepy(), new WarHistorianRepy(), "UNLOCK_CHEST", "UNLOCK_CAGE", ModelDb.Relic<HistoryCourse>(), true)
        })
        {
            var eventRoom = Open(canonical, local, page, Option(
                canonical.Id.Entry + ".pages." + (canonical is WarHistorianRepy ? "INITIAL" : page) + ".options." + key,
                null, hasTip ? [Tip(relic)] : []));
            local.CanonicalInstance = canonical;
            var offer = Offer(Snapshot(eventRoom), 0);
            Check(offer.GetProperty("known").GetBoolean() && offer.GetProperty("gain").GetProperty("id").GetString() == relic.Id.Entry,
                $"{canonical.Id.Entry}/{page}/{key}: fixed candidate follows the registered page");
        }

        var dollRoom = new DollRoom();
        var dollLocal = new DollRoom { CanonicalInstance = dollRoom };
        var dolls = ReadDollRoomRelics().ToDictionary(relic => relic.Id.Entry);
        const string dollDescription = "DOLL_ROOM.pages.TAKE.options.TAKE.description";
        EventOption Doll(RelicModel model) => new(model.Title,
            Desc(dollDescription, ("RelicName", model.Title.GetFormattedText())))
        {
            TextKey = model.Title.GetRawText(),
            HoverTips = [Tip(model)]
        };

        var initial = Open(dollRoom, dollLocal, "INITIAL",
            Option("DOLL_ROOM.pages.INITIAL.options.RANDOM"), Option("DOLL_ROOM.pages.INITIAL.options.TAKE_SOME_TIME"),
            Option("DOLL_ROOM.pages.INITIAL.options.EXAMINE"));
        var initialState = Snapshot(initial);
        Check(initialState.GetProperty("options").EnumerateArray().All(row => !row.TryGetProperty("relic_offer", out _)),
            "initial Doll Room keeps random and continuation rows");
        Check(Row(initialState, 0).GetProperty("random_effect_inputs").GetProperty("relic_candidates").GetArrayLength() == 3,
            "the existing initial random population remains available");

        foreach (var page in new[] { ("TAKE_SOME_TIME", "2"), ("EXAMINE", "3") })
        {
            string[] ids = expected.GetProperty("dolls").GetProperty(page.Item2).EnumerateArray().Select(item => item.GetString()!).ToArray();
            var options = ids.Select(id => Doll(dolls[id])).ToArray();
            var room = Open(dollRoom, dollLocal, page.Item1, options);
            var state = Snapshot(room);
            Check(state.GetProperty("options").GetArrayLength() == ids.Length, $"{page.Item1}: no extra doll");
            for (int i = 0; i < ids.Length; i++)
            {
                var row = Row(state, i);
                var offer = Offer(state, i);
                Check(offer.GetProperty("known").GetBoolean() && offer.GetProperty("give").ValueKind == JsonValueKind.Null &&
                    offer.GetProperty("gain").GetProperty("id").GetString() == ids[i] &&
                    offer.GetProperty("gain").GetProperty("index").GetInt32() == i &&
                    row.GetProperty("index").GetInt32() == i, $"{page.Item1}: actual candidate at index {i}");
                Check(!row.TryGetProperty("text_key", out _) && !row.TryGetProperty("random_effect_inputs", out _),
                    $"{page.Item1}: keeps the non-event TextKey and does not copy the initial random effect");
            }
            Check(JsonElement.DeepEquals(state, Snapshot(room)) && dollLocal.CurrentOptions.SequenceEqual(options),
                $"{page.Item1}: repeated reads preserve the displayed subset and its order");
            NEventRoom.Instance!.Buttons = NEventRoom.Instance.Buttons[..^1];
            Unknown(Offer(Snapshot(room), 0), "current_options");
            room = Open(dollRoom, dollLocal, page.Item1, options);
            NEventRoom.Instance!.Buttons[1].IsEnabled = false;
            Unknown(Offer(Snapshot(room), 0), "current_options");
        }
        var first = Doll(dolls["BING_BONG"]);
        var second = Doll(dolls["MR_STRUGGLES"]);
        Unknown(Offer(Snapshot(Open(dollRoom, dollLocal, "TAKE_SOME_TIME", first, first with { })), 0), "dolls[1].localization");
        Unknown(Offer(Snapshot(Open(dollRoom, dollLocal, "TAKE_SOME_TIME", first,
            second with { HoverTips = [Tip(dolls["BING_BONG"])] })), 1), "dolls[1].display");
        Unknown(Offer(Snapshot(Open(dollRoom, dollLocal, "TAKE_SOME_TIME", first,
            second with { Description = Desc("DOLL_ROOM.pages.FAKE.description") })), 1), "dolls[1].localization");
        Check(dollLocal.Rng.Next() == new Random(EventModel.RngSeed).Next() && player.Relics.Count == 0,
            "doll observation consumes no RNG and acquires no relic");

        var merchant = new RelicTrader();
        var merchantLocal = new RelicTrader { CanonicalInstance = merchant };
        var flower = new HappyFlower { Template = ModelDb.Relic<HappyFlower>(), Owner = player };
        var anchor = new Anchor { Template = ModelDb.Relic<Anchor>(), Owner = player };
        var otherFlower = new HappyFlower { Template = ModelDb.Relic<HappyFlower>(), Owner = player };
        var cheese = new ChosenCheese { Template = ModelDb.Relic<ChosenCheese>(), Owner = player };
        RelicModel[] owned = [otherFlower, anchor, flower, cheese];
        player.Relics = owned;
        var fruit = ModelDb.Relic<Strawberry>();
        RelicModel[] give = [flower, cheese, anchor];
        RelicModel[] receive = [fruit, ModelDb.Relic<BoneTea>(), ModelDb.Relic<EmberTea>()];
        var inventoryBefore = owned.ToArray();
        var givesBefore = give.ToArray();
        var gainsBefore = receive.ToArray();
        string[] spots = ["Top", "Middle", "Bottom"];
        EventOption Trade(int index)
        {
            string position = spots[index];
            string key = "RELIC_TRADER.pages.INITIAL.options." + position.ToUpperInvariant();
            return Option(key, Desc(key + ".description",
                (position + "RelicOwned", new StringVar(give[index].Title.GetFormattedText())),
                (position + "RelicNew", new StringVar(receive[index].Title.GetFormattedText()))),
                Tip(give[index]), new HoverTip("energy", "Energy", "An extra keyword"), Tip(receive[index]));
        }

        merchantLocal.SetPairs(give, receive);
        var trades = Enumerable.Range(0, spots.Length).Select(Trade).ToArray();
        var merchantRoom = Open(merchant, merchantLocal, "INITIAL", trades);
        var merchantState = Snapshot(merchantRoom);
        Check(JsonElement.DeepEquals(Offer(merchantState, 0), expected.GetProperty("trade")),
            "trade fixture has the specific, duplicate-ID owned instance's index and the shown MaxHpVar");
        Check(JsonElement.DeepEquals(Offer(merchantState, 0).GetProperty("gain"),
            JsonSerializer.SerializeToElement(BuildRelicCandidate(fruit, 0, "treasure"), WireOptions)),
            "an identical fruit has the same candidate shape and values as treasure");
        Check(Offer(merchantState, 1).GetProperty("give").GetProperty("owned_index").GetInt32() == 3 &&
            Offer(merchantState, 2).GetProperty("give").GetProperty("owned_index").GetInt32() == 1,
            "the middle and bottom map to their physical positions independently");
        Check(JsonElement.DeepEquals(merchantState, Snapshot(merchantRoom)) &&
            ReferenceEquals(player.Relics, owned) && player.Relics.SequenceEqual(inventoryBefore) &&
            merchantLocal.PeekPairs() == (give, receive) && player.RelicBag.SequenceEqual(["sentinel", "second"]) &&
            give.SequenceEqual(givesBefore) && receive.SequenceEqual(gainsBefore) &&
            merchantLocal.Rng.Next() == new Random(EventModel.RngSeed).Next(),
            "repeated trade reads preserve RNG, the relic bag, the inventory and the candidate arrays");
        var markdown = new StringBuilder();
        FormatEventMarkdown(markdown, BuildEventState(merchantRoom, run, player, null));
        Check(markdown.ToString().Contains("Gain relic: `STRAWBERRY` STRAWBERRY.title (Max HP +7)") &&
            markdown.ToString().Contains("Give relic: `HAPPY_FLOWER` (owned index 2)"), "Markdown distinguishes gain and give");

        merchantLocal.SetPairs(null, receive);
        Unknown(Offer(Snapshot(merchantRoom), 0), "give._ownedRelics");
        merchantLocal.SetPairs(give, null);
        Unknown(Offer(Snapshot(merchantRoom), 0), "gain._newRelics");
        Check(merchantLocal.PeekPairs().Item2 == null, "reading an uninitialized stock does not fill it");
        merchantLocal.SetPairs(give, receive);
        player.Relics = [otherFlower, anchor, cheese];
        Unknown(Offer(Snapshot(merchantRoom), 0), "give.owned_index");
        player.Relics = [flower, anchor, flower, cheese];
        Unknown(Offer(Snapshot(merchantRoom), 0), "give.owned_index");
        player.Relics = owned;
        flower.IsTradable = false;
        Unknown(Offer(Snapshot(merchantRoom), 0), "give.owned_index");
        flower.IsTradable = true;
        Open(merchant, merchantLocal, "INITIAL", trades[0] with
        {
            Description = Desc(trades[0].TextKey + ".description",
                ("TopRelicOwned", new StringVar(fruit.Title.GetFormattedText())),
                ("TopRelicNew", new StringVar(flower.Title.GetFormattedText())))
        }, trades[1], trades[2]);
        Unknown(Offer(Snapshot(run.CurrentRoom!), 0), "give.display");
        Open(merchant, merchantLocal, "INITIAL",
            trades[0] with { HoverTips = [Tip(fruit), Tip(flower)] }, trades[1], trades[2]);
        Unknown(Offer(Snapshot(run.CurrentRoom!), 0), "trade.tips");
        Open(merchant, merchantLocal, "INITIAL", trades[1], trades[2]);
        Unknown(Offer(Snapshot(run.CurrentRoom!), 0), "trade.position");

        foreach (DynamicVar value in new DynamicVar[] { new(7), new MaxHpVar(0) })
        {
            receive[0] = new CandidateVarRelic("STRAWBERRY", new() { ["MaxHp"] = value }) { Template = fruit };
            Open(merchant, merchantLocal, "INITIAL", Trade(0), trades[1], trades[2]);
            Unknown(Offer(Snapshot(run.CurrentRoom!), 0), "gain.vars.MaxHp");
        }

        var museum = new MuseumOfTorture();
        var museumLocal = new MuseumOfTorture { CanonicalInstance = museum, Shown = ModelDb.Relic<ObsidianVice>() };
        var wongos = new WelcomeToWongos();
        var wongosLocal = new WelcomeToWongos { CanonicalInstance = wongos, Shown = fruit };
        var baths = new ThermaeNonupeipe();
        var bathLocal = new ThermaeNonupeipe { CanonicalInstance = baths, Shown = ModelDb.Relic<EmberTea>() };
        foreach (var (canonical, local, page, key, variable, offered) in new[]
        {
            ((EventModel)museum, (EventModel)museumLocal, "DISPLAY", "TAKE", "Relic", museumLocal.Shown!),
            (wongos, wongosLocal, "INITIAL", "FEATURED_ITEM", "RandomRelic", wongosLocal.Shown!),
            (baths, bathLocal, "INITIAL", "DRINK_WATERS", "DrinkRelicName", bathLocal.Shown!)
        })
        {
            string keyPrefix = canonical.Id.Entry + ".pages." + page + ".options." + key;
            var option = Option(keyPrefix, Desc(keyPrefix + ".description", (variable, offered.Title.GetFormattedText())), Tip(offered));
            var room = Open(canonical, local, page, option);
            var offer = Offer(Snapshot(room), 0);
            Check(offer.GetProperty("known").GetBoolean() && offer.GetProperty("gain").GetProperty("id").GetString() == offered.Id.Entry &&
                offer.GetProperty("unavailable_reasons").TryGetProperty("effects", out _),
                $"{canonical.Id.Entry}: candidate and separately unassessed effect");
            room = Open(canonical, local, page, option with { HoverTips = [] });
            Unknown(Offer(Snapshot(room), 0), "gain.display");
        }

        var mushroom = new HungryForMushrooms();
        var mushroomLocal = new HungryForMushrooms { CanonicalInstance = mushroom };
        var shownMushroom = new FragrantMushroom { Template = ModelDb.Relic<FragrantMushroom>(), Owner = player };
        const string eat = "HUNGRY_FOR_MUSHROOMS.pages.INITIAL.options.FRAGRANT_MUSHROOM";
        var eatOption = Option(eat, Desc("FRAGRANT_MUSHROOM.eventDescription") with { LocTable = "relics" })
            with { Relic = shownMushroom, WillKillPlayer = _ => true };
        var eatState = Snapshot(Open(mushroom, mushroomLocal, "INITIAL", eatOption));
        Check(Offer(eatState, 0).GetProperty("known").GetBoolean() && Row(eatState, 0).GetProperty("will_kill_player").GetBoolean(),
            "mushroom uses the option's actual relic and keeps the lethal flag");
        var wrong = new BigMushroom { Template = ModelDb.Relic<BigMushroom>(), Owner = player };
        var wrongOption = Option(eat) with { Relic = wrong };
        Unknown(Offer(Snapshot(Open(mushroom, mushroomLocal, "INITIAL", wrongOption)), 0), "gain.option_relic");

        var wuppy = new WuppyInTrouble();
        var wuppyLocal = new WuppyInTrouble { CanonicalInstance = wuppy };
        const string petTip = "LocString with Title=relics.WUPPY.title and Description=relics.WUPPY.eventDescription";
        var help = Option("WUPPY_IN_TROUBLE.pages.INITIAL.options.HELP_IMMEDIATELY", null,
            new HoverTip(petTip, "Wuppy", "Absorbs damage."));
        var petGain = Offer(Snapshot(Open(wuppy, wuppyLocal, "INITIAL", help)), 0).GetProperty("gain");
        Check(petGain.GetProperty("description").GetString() == "Absorbs damage." && !petGain.TryGetProperty("vars", out _),
            "Wuppy uses its displayed tip and does not invent acquired pet HP");

        NEventRoom.Instance = null;
        Console.WriteLine($"Event relic offers: {_checks - initialChecks} checks passed.");
    }
}
