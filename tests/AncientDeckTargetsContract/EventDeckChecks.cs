using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void CheckEventDeckOptions()
    {
        CardModel[] cards =
        [
            new("STRIKE", CardType.Attack) { IsBasic = true, CanonicalTags = [CardTag.Strike], UpgradeLevel = 1 },
            new("STRIKE", CardType.Attack) { IsBasic = true, CanonicalTags = [CardTag.Strike] },
            new("STRIKE", CardType.Attack) { IsBasic = true, CanonicalTags = [CardTag.Strike] },
            new("DEFEND", CardType.Skill) { IsBasic = true, CanonicalTags = [CardTag.Defend] },
            new("TWIN_STRIKE", CardType.Attack) { CanonicalTags = [CardTag.Defend, CardTag.Strike],
                UpgradeLevel = 1, MaxUpgradeLevel = 3, StarCost = "X", Attached = new EnchantmentModel("APPLIED") },
            new("ASCENDERS_BANE", CardType.Curse) { Eternal = true, MaxUpgradeLevel = 0 },
            new("QUEST", CardType.Quest) { MaxUpgradeLevel = 0 },
            new("DOUBT", CardType.Curse) { MaxUpgradeLevel = 0 },
            new("ETERNAL_BASIC", CardType.Skill) { Eternal = true, IsBasic = true,
                CanonicalTags = [CardTag.Defend], MaxUpgradeLevel = 0 },
            new("DEFEND", CardType.Skill) { IsBasic = true, CanonicalTags = [CardTag.Defend] }
        ];
        int[] upgradable = [1, 2, 3, 4, 9];
        int[] removable = [0, 1, 2, 3, 4, 6, 7, 9];
        int[] transformable = [0, 1, 2, 3, 4, 7, 9];
        int[] basicTransformable = [0, 1, 2, 3, 9];
        var run = new RunState();
        var player = new Player(new CardPile(cards)) { RunState = run };
        foreach (var card in cards)
        {
            card.Owner = player;
            card.Pile = player.Deck;
        }
        var ui = new NEventRoom();
        NEventRoom.Instance = ui;
        var doors = new DoorsOfLightAndDark();
        EventModel local = doors;
        EventRoom room = new(doors, local);

        void Show(EventModel canonical, params string[] optionKeys)
        {
            local = new EventModel(canonical.Id, canonical.Title) { CanonicalInstance = canonical, Owner = player };
            local.SetDynamicVars(new() { ["Cards"] = new(3) });
            room = new EventRoom(canonical, local);
            run.CurrentRoom = room;
            local.CurrentOptions = optionKeys.Select(key => new EventOption(new("同じタイトル"), new("本文"))
            {
                TextKey = $"{canonical.Id.Entry}.pages.{key}",
                IsLocked = key.EndsWith(".LOCKED")
            }).ToArray();
            ui.Buttons = local.CurrentOptions.Select(opt => new NEventOptionButton(opt) { Event = local }).ToArray();
        }

        (JsonElement Options, JsonElement State, string Markdown) Read(
            Action<Dictionary<string, object?>>? alterDeck = null, bool multiplayer = false)
        {
            BeginStateWarnings();
            var playerState = new Dictionary<string, object?>();
            AddDeckState(playerState, player, inCombat: false);
            alterDeck?.Invoke(playerState);
            var evt = multiplayer ? BuildMultiplayerEventState(room, run, player, playerState)
                : BuildEventState(room, run, player, playerState);
            var state = new Dictionary<string, object?> { ["event"] = evt, ["player"] = playerState };
            EndStateWarnings(state);
            var markdown = new StringBuilder();
            FormatEventMarkdown(markdown, evt);
            if (alterDeck == null) FormatMasterDeckMarkdown(markdown, playerState);
            var json = JsonSerializer.SerializeToElement(state, WireOptions);
            return (json.GetProperty("event").GetProperty("options"), json, markdown.ToString());
        }

        void Targets((JsonElement Options, JsonElement State, string Markdown) snapshot, int option, string effect,
            int? count, int[] indices, string? result = null, string? failedPath = null, bool pending = false)
        {
            var effects = snapshot.Options[option].GetProperty("deck_effect_targets");
            Check(effects.GetProperty("effect").GetString() == effect, $"effect {effect}");
            foreach (var field in new[] { "min_select", "max_select", "required_count" })
                Check(count.HasValue ? effects.GetProperty(field).GetInt32() == count
                    : effects.GetProperty(field).ValueKind == JsonValueKind.Null, $"{effect}: {field}");
            var rows = effects.GetProperty("rows").EnumerateArray().ToArray();
            var reasons = effects.GetProperty("unavailable_reasons");
            Check(effects.GetProperty("known").GetBoolean() == (failedPath == null)
                && (failedPath == null ? !reasons.EnumerateObject().Any() : reasons.TryGetProperty(failedPath, out _)),
                $"{effect}: observation status and {failedPath}");
            Check(rows.Select(row => row.GetProperty("deck_index").GetInt32()).SequenceEqual(indices), $"{effect}: deck positions");
            Check(rows.All(row =>
                row.GetProperty("card_id").GetString() == snapshot.State.GetProperty("player").GetProperty("deck")
                    [row.GetProperty("deck_index").GetInt32()].GetProperty("id").GetString()
                && row.EnumerateObject().Count() == 2), $"{effect}: same-response join");
            Check(result == null ? !effects.TryGetProperty("result_card_id", out _)
                : effects.GetProperty("result_card_id").GetString() == result, $"{effect}: fixed result only");
            Check(effects.TryGetProperty("pending_additions", out _) == pending, $"{effect}: pending additions only on the innocent verdicts");
            if (failedPath != null)
                Check(snapshot.State.GetProperty("warnings").EnumerateArray()
                    .Any(warning => warning.GetString()!.Contains($".deck_effect_targets.{failedPath}:")), $"{effect}: failure warning");
        }

        Show(doors, "INITIAL.options.LIGHT", "INITIAL.options.DARK");
        var before = Read();
        Targets(before, 0, "upgrade", 1, upgradable);
        Targets(before, 1, "remove", 1, removable);
        Check(before.Markdown.Contains("[0] `STRIKE`") && before.Markdown.Contains("[2] `STRIKE`")
            && before.Markdown.Contains("Next level 2") && before.Markdown.Contains("Tags: Strike, Defend"),
            "Markdown keeps duplicate positions, tags and preview display");
        var deck = before.State.GetProperty("player").GetProperty("deck");
        Check(!deck[0].TryGetProperty("upgrade_preview", out _) && !deck[5].TryGetProperty("upgrade_preview", out _)
            && deck[5].GetProperty("is_removable").GetBoolean() == false
            && deck[6].GetProperty("is_transformable").GetBoolean(), "cap, Eternal and raw Quest transformability");
        var preview = deck[4].GetProperty("upgrade_preview");
        Check(preview.EnumerateObject().Select(pair => pair.Name).ToHashSet().SetEquals(
            new[] { "name", "cost", "star_cost", "description", "keywords" })
            && preview.GetProperty("description").GetString() == "Next level 2" && preview.GetProperty("star_cost").GetString() == "X"
            && deck[1].GetProperty("upgrade_preview").GetProperty("star_cost").ValueKind == JsonValueKind.Null,
            "preview has the existing wire shape and advances a multilevel card one level");
        Check(cards.All(card => !card.TagsInitialized) && cards[4].Clones[0] == 1, "new displays leave the live tags cache alone and preview each card once");
        var attached = cards[4].Attached;
        var second = Read();
        Check(before.State.GetRawText() == second.State.GetRawText() && cards[4].UpgradeLevel == 1
            && ReferenceEquals(attached, cards[4].Attached) && local.CurrentOptions.All(opt => !opt.WasChosen)
            && local.Rng.Next() == new Random(EventModel.RngSeed).Next(), "stable reread preserves level, enchantment, selection and RNG");
        Targets(Read(multiplayer: true), 0, "upgrade", 1, upgradable);

        // Expected rows come from the decompiled selectors, independent of the registration table.
        (EventModel Event, string Key, string Effect, int Count, int[] Indices, string? Result)[] cases =
        [
            (new AromaOfChaos(), "INITIAL.options.MAINTAIN_CONTROL", "upgrade", 1, upgradable, null),
            (new AromaOfChaos(), "INITIAL.options.LET_GO", "transform", 1, transformable, null),
            (new SpiritGrafter(), "INITIAL.options.REJECTION", "upgrade", 1, upgradable, null),
            (new SapphireSeed(), "INITIAL.options.EAT", "upgrade", 1, upgradable, null),
            (new Wellspring(), "INITIAL.options.BATHE", "remove", 1, removable, null),
            (new LuminousChoir(), "INITIAL.options.REACH_INTO_THE_FLESH", "remove", 2, removable, null),
            (new FieldOfManSizedHoles(), "INITIAL.options.RESIST", "remove", 3, removable, null),
            (new ZenWeaver(), "INITIAL.options.EMOTIONAL_AWARENESS", "remove", 1, removable, null),
            (new ZenWeaver(), "INITIAL.options.ARACHNID_ACUPUNCTURE", "remove", 2, removable, null),
            (new Amalgamator(), "INITIAL.options.COMBINE_STRIKES", "remove", 2, [0, 1, 2], null),
            (new Amalgamator(), "INITIAL.options.COMBINE_DEFENDS", "remove", 2, [3, 9], null),
            (new WhisperingHollow(), "INITIAL.options.HUG", "transform", 1, transformable, null),
            (new MorphicGrove(), "INITIAL.options.GROUP", "transform", 2, transformable, null),
            (new Symbiote(), "INITIAL.options.KILL_WITH_FIRE", "transform", 3, transformable, null),
            (new WoodCarvings(), "INITIAL.options.BIRD", "transform", 1, basicTransformable, "PECK"),
            (new WoodCarvings(), "INITIAL.options.TORUS", "transform", 1, basicTransformable, "TORIC_TOUGHNESS"),
            (new EndlessConveyor(), "ALL.options.JELLY_LIVER", "transform", 1, transformable, null)
        ];
        foreach (var (model, key, effect, count, indices, result) in cases)
        {
            Show(model, key);
            var read = Read();
            Check(read.Options[0].GetProperty("text_key").GetString() == $"{model.Id.Entry}.pages.{key}", "full current option key");
            Targets(read, 0, effect, count, indices, result);
        }

        Show(new FieldOfManSizedHoles(), "INITIAL.options.RESIST", "INITIAL.options.ENTER_YOUR_HOLE");
        var mixed = Read(multiplayer: true);
        Targets(mixed, 0, "remove", 3, removable);
        Check(!mixed.Options[0].TryGetProperty("enchantment_targets", out _)
            && !mixed.Options[1].TryGetProperty("deck_effect_targets", out _)
            && mixed.Options[1].GetProperty("enchantment_targets").GetProperty("enchantment_id").GetString() == "PERFECT_FIT",
            "mixed page preserves enchantment wire");
        local.SetDynamicVars(new());
        Targets(Read(), 0, "remove", null, [], failedPath: "required_count");

        Show(new Trial(), "INITIAL.options.ACCEPT", "INITIAL.options.REJECT");
        Check(Read().Options.EnumerateArray().All(option => !option.TryGetProperty("deck_effect_targets", out _)),
            "Trial ACCEPT exposes no future candidates");
        Show(new Trial(), "MERCHANT.options.GUILTY", "MERCHANT.options.INNOCENT");
        void PendingCard((JsonElement Options, JsonElement State, string Markdown) read, string effect, int[] indices,
            string cardId, bool eligible)
        {
            Targets(read, 1, effect, 2, indices, pending: true);
            var added = read.Options[1].GetProperty("deck_effect_targets").GetProperty("pending_additions");
            Check(added.GetArrayLength() == 1 && added[0].EnumerateObject().Count() == 3
                && added[0].GetProperty("card_id").GetString() == cardId
                && added[0].GetProperty("deck_index").GetInt32() == cards.Length
                && added[0].GetProperty("eligible").GetBoolean() == eligible, $"{cardId} goes after the current deck");
            Check(!read.Options[0].TryGetProperty("deck_effect_targets", out _), "guilty has no deck selector");
        }
        void Merchant((JsonElement Options, JsonElement State, string Markdown) read, bool eligible)
        {
            PendingCard(read, "upgrade", upgradable, "SHAME", eligible);
            Check(!read.Options[1].TryGetProperty("random_effect_inputs", out _), "the merchant's innocent verdict draws nothing");
        }
        void MerchantFailed((JsonElement Options, JsonElement State, string Markdown) read, string path)
        {
            Targets(read, 1, "upgrade", 2, [], failedPath: path, pending: true);
            Check(read.Options[1].GetProperty("deck_effect_targets").GetProperty("pending_additions").ValueKind == JsonValueKind.Null,
                $"{path}: the addition is not known");
        }
        foreach (bool multiplayer in new[] { false, true })
        {
            var verdict = Read(multiplayer: multiplayer);
            Merchant(verdict, eligible: false);
            Check(verdict.Markdown.Contains("Added before selection: [10] `SHAME` (not selectable)")
                && player.Deck!.Cards.Count == cards.Length && local.CurrentOptions.All(opt => !opt.WasChosen),
                "reading the merchant verdict adds no card");
        }
        Check(local.Rng.Next() == new Random(EventModel.RngSeed).Next(), "reading the merchant verdict leaves the event RNG alone");
        // FromDeckForUpgrade filters on IsUpgradable alone, so type and Eternal do not decide.
        foreach (var type in new[] { CardType.Curse, CardType.Quest })
        {
            ModelDb.CardOverride = new("SHAME", type) { Eternal = true };
            var upgradableAddition = Read();
            Merchant(upgradableAddition, eligible: true);
            Check(upgradableAddition.Markdown.Contains("[10] `SHAME` (selectable)"), "an upgradable addition joins the list");
        }
        ModelDb.CardOverride = null;
        ModelDb.FailLookup = true;
        MerchantFailed(Read(), "pending_additions");
        ModelDb.FailLookup = false;
        MerchantFailed(Read(state => state["deck_count"] = 0), "player.deck_count");
        Merchant(Read(), eligible: false);
        bool removalRejected = false;
        try { ReadEventPendingAddition(typeof(MegaCrit.Sts2.Core.Models.Cards.Shame), "remove", player, cards.Length); }
        catch (InvalidOperationException) { removalRejected = true; }
        Check(removalRejected, "no removal row adds a card before its selector");

        Show(new Trial(), "NONDESCRIPT.options.GUILTY", "NONDESCRIPT.options.INNOCENT");
        void Pending((JsonElement Options, JsonElement State, string Markdown) read, bool eligible)
            => PendingCard(read, "transform", transformable, "DOUBT", eligible);
        foreach (bool multiplayer in new[] { false, true })
        {
            var verdict = Read(multiplayer: multiplayer);
            Pending(verdict, eligible: true);
            Check(verdict.Markdown.Contains("Added before selection: [10] `DOUBT` (selectable)")
                && player.Deck!.Cards.Count == cards.Length && local.CurrentOptions.All(opt => !opt.WasChosen),
                "reading the verdict adds no card");
        }
        Check(local.Rng.Next() == new Random(EventModel.RngSeed).Next(), "reading the verdict twice leaves the event RNG alone");
        ModelDb.CardOverride = new("DOUBT", CardType.Curse) { Eternal = true };
        var eternal = Read();
        Pending(eternal, eligible: false);
        Check(eternal.Markdown.Contains("[10] `DOUBT` (not selectable)"), "an Eternal addition stays out of the list");
        ModelDb.CardOverride = new("DOUBT", CardType.Quest);
        Pending(Read(), eligible: false);
        ModelDb.CardOverride = new("DOUBT", CardType.Curse) { FailRemovalRead = true };
        void PendingFailed((JsonElement Options, JsonElement State, string Markdown) read, string path)
        {
            Targets(read, 1, "transform", 2, [], failedPath: path, pending: true);
            Check(read.Options[1].GetProperty("deck_effect_targets").GetProperty("pending_additions").ValueKind == JsonValueKind.Null
                && !read.Options[1].GetProperty("random_effect_inputs").GetProperty("known").GetBoolean(),
                $"{path}: neither the addition nor the transformations are known");
        }
        PendingFailed(Read(), "pending_additions");
        ModelDb.CardOverride = null;
        ModelDb.FailLookup = true;
        PendingFailed(Read(), "pending_additions");
        ModelDb.FailLookup = false;
        PendingFailed(Read(state => state["deck_count"] = 0), "player.deck_count");
        Pending(Read(), eligible: true);
        Show(new EndlessConveyor(), "ALL.options.CAVIAR", "GRAB_SOMETHING_OFF_THE_BELT.options.LEAVE");
        Check(Read().Options.EnumerateArray().All(option => !option.TryGetProperty("deck_effect_targets", out _)),
            "Conveyor publishes no future dish");
        Show(new EndlessConveyor(), "ALL.options.JELLY_LIVER", "GRAB_SOMETHING_OFF_THE_BELT.options.LEAVE");
        Targets(Read(), 0, "transform", 1, transformable);

        Show(new ZenWeaver(), "INITIAL.options.LOCKED", "INITIAL.options.ARACHNID_ACUPUNCTURE");
        var lockRead = Read();
        Check(lockRead.Options[0].GetProperty("text_key").GetString() == "ZEN_WEAVER.pages.INITIAL.options.LOCKED"
            && !lockRead.Options[0].TryGetProperty("deck_effect_targets", out _), "visible locked button has a key only");
        Targets(lockRead, 1, "remove", 2, removable);

        Show(doors, "INITIAL.options.LIGHT", "INITIAL.options.DARK");
        Targets(Read(state => { state["deck"] = new List<Dictionary<string, object?>>(); state["deck_count"] = 0; }),
            0, "upgrade", 1, [], failedPath: "player.deck");
        Targets(Read(state => state["deck_count"] = 0), 0, "upgrade", 1, [], failedPath: "player.deck_count");
        Targets(Read(state => ((List<Dictionary<string, object?>>)state["deck"]!)[3]["id"] = "OTHER"),
            0, "upgrade", 1, [], failedPath: "player.deck[3].id");
        Targets(Read(state => ((List<Dictionary<string, object?>>)state["deck"]!)[3].Remove("index")),
            0, "upgrade", 1, [], failedPath: "player.deck[3].index");

        var strike = cards[2];
        cards[2] = cards[1];
        Targets(Read(), 1, "remove", 1, [], failedPath: "player.deck[2].index");
        cards[2] = strike;
        strike.Pile = new CardPile(cards);
        Targets(Read(), 1, "remove", 1, [], failedPath: "player.deck[2].pile");
        strike.Pile = player.Deck;
        strike.Owner = new Player(player.Deck);
        Targets(Read(), 1, "remove", 1, [], failedPath: "player.deck[2].owner");
        strike.Owner = player;
        cards[7].FailRemovalRead = true;
        var partial = Read();
        Targets(partial, 1, "remove", 1, [], failedPath: "player.deck[7].is_removable");
        Targets(partial, 0, "upgrade", 1, upgradable);
        cards[7].FailRemovalRead = false;

        foreach (var (path, fail) in new (string, Action<bool>)[]
        {
            ("upgrade_preview", value => cards[4].FailClone = value),
            ("upgrade_preview.description", value => cards[4].FailUpgradedDescription = value),
            ("upgrade_preview.cost", value => cards[4].FailUpgradedCost = value)
        })
        {
            fail(true);
            var read = Read();
            Targets(read, 0, "upgrade", 1, upgradable);
            var row = read.State.GetProperty("player").GetProperty("deck")[4];
            Check(row.GetProperty("upgrade_preview").ValueKind == JsonValueKind.Null
                && row.GetProperty("unavailable_reasons").TryGetProperty(path, out _), $"failed display has null and {path}");
            fail(false);
        }

        void Unconfirmed(string reason)
        {
            var read = Read();
            Targets(read, 0, "upgrade", 1, [], failedPath: reason);
            Check(!read.Options[0].TryGetProperty("text_key", out _), "unconfirmed button has no trusted key");
        }
        local.Owner = new Player(player.Deck) { RunState = run };
        Unconfirmed("owner");
        local.Owner = player;
        run.CurrentRoom = new EventRoom(doors, local);
        Unconfirmed("event_room");
        run.CurrentRoom = room;
        room.LocalEvent = new EventModel(doors.Id, doors.Title) { CanonicalInstance = new DoorsOfLightAndDark() };
        Unconfirmed("local_event");
        room.LocalEvent = local;
        ui.Buttons[0].Event = new EventModel(doors.Id, doors.Title) { CanonicalInstance = doors, Owner = player };
        Unconfirmed("button.event");
        ui.Buttons[0].Event = local;
        var initial = local.CurrentOptions;
        local.CurrentOptions = [initial[0] with { }, initial[1]];
        Unconfirmed("current_options");
        local.CurrentOptions = initial;

        void Excluded(int index) => Check(!Read().Options[index].TryGetProperty("deck_effect_targets", out _),
            "excluded option has no deck block");
        ui.Buttons[0].Visible = false;
        Excluded(0);
        ui.Buttons[0].Visible = true;
        ui.Buttons[0].IsEnabled = false;
        Excluded(0);
        ui.Buttons[0].IsEnabled = true;
        local.CurrentOptions[1].WasChosen = true;
        Excluded(0);
        local.CurrentOptions[1].WasChosen = false;
        local.IsFinished = true;
        Excluded(0);
        local.IsFinished = false;
        RunManager.Instance.IsChangingRooms = true;
        Excluded(0);
        RunManager.Instance.IsChangingRooms = false;
        run.GameMode = GameMode.Blitz;
        Excluded(0);
        run.GameMode = GameMode.Standard;

        var originals = cards.ToArray();
        for (int i = 0; i < cards.Length; i++)
        {
            cards[i] = new($"CAPPED_{i}", CardType.Skill) { MaxUpgradeLevel = 0, Owner = player, Pile = player.Deck };
        }
        var zero = Read();
        Targets(zero, 0, "upgrade", 1, []);
        Check(zero.Markdown.Contains("0 eligible cards"), "known empty set appears distinctly in Markdown");
        cards[4] = originals[4];
        Targets(Read(), 0, "upgrade", 1, [4]);
        Array.Copy(originals, cards, cards.Length);

        Show(new Amalgamator(), "INITIAL.options.COMBINE_STRIKES", "INITIAL.options.COMBINE_DEFENDS");
        cards[2].FailTagsRead = true;
        Targets(Read(), 0, "remove", 2, [], failedPath: "player.deck[2].tags");
        cards[2].FailTagsRead = false;

        var beforeSmith = new Dictionary<string, object?>();
        AddDeckState(beforeSmith, player, inCombat: false);
        var rest = new Dictionary<string, object?>
        {
            ["state_type"] = "rest_site",
            ["player"] = beforeSmith,
            ["rest_site"] = new Dictionary<string, object?>
            {
                ["options"] = new List<Dictionary<string, object?>>
                { new() { ["id"] = "SMITH", ["has_button"] = true, ["is_enabled"] = true } }
            }
        };
        AttachRestOrShopDeckFields(rest, run, player);
        var smith = JsonSerializer.SerializeToElement(beforeSmith, WireOptions).GetProperty("deck");
        Check(smith[4].GetProperty("upgrade_preview").GetProperty("description").GetString() == "Next level 2"
            && smith[4].GetProperty("tags").GetArrayLength() == 2 && smith[4].GetProperty("is_upgradable").GetBoolean()
            && !smith[0].TryGetProperty("upgrade_preview", out _), "Smith shares next-step deck display");

        var cook = new Dictionary<string, object?> { ["id"] = "COOK", ["has_button"] = false, ["is_enabled"] = false };
        var restOptions = new List<Dictionary<string, object?>>
        {
            new() { ["id"] = "HEAL", ["has_button"] = true }
        };
        ((Dictionary<string, object?>)rest["rest_site"]!)["options"] = restOptions;
        var beforeCook = new Dictionary<string, object?>();
        rest["player"] = beforeCook;
        AddDeckState(beforeCook, player, inCombat: false);
        var cookDeck = (List<Dictionary<string, object?>>)beforeCook["deck"]!;
        AttachRestOrShopDeckFields(rest, run, player);
        Check(!cookDeck[0].ContainsKey("tags"), "Heal alone adds no deck fields");
        restOptions.Add(cook);
        AttachRestOrShopDeckFields(rest, run, player);
        Check(!cookDeck[0].ContainsKey("is_removable"), "Cook requires a button");
        cook["has_button"] = true;
        cards[4].FailTagsRead = true;
        cards[4].FailRemovalRead = true;
        AttachRestOrShopDeckFields(rest, run, player);
        Check(cookDeck[0]["is_removable"] is true && cookDeck[5]["is_removable"] is false
            && (cookDeck[0]["tags"] as string[])!.SequenceEqual(["Strike"])
            && cookDeck.All(row => !row.ContainsKey("upgrade_preview") && !row.ContainsKey("is_transformable")),
            "a Cook button without Smith exposes only the removal fields, even if disabled");
        Check(cookDeck[4].ContainsKey("tags") && cookDeck[4]["tags"] == null
            && cookDeck[4].ContainsKey("is_removable") && cookDeck[4]["is_removable"] == null
            && cookDeck[4]["unavailable_reasons"] is Dictionary<string, string> cookReasons
            && cookReasons.ContainsKey("tags") && cookReasons.ContainsKey("is_removable"),
            "unreadable Cook inputs have a reason for each field");
        cards[4].FailTagsRead = false;
        cards[4].FailRemovalRead = false;
        AddDeckState(beforeCook, player, inCombat: false);
        cookDeck = (List<Dictionary<string, object?>>)beforeCook["deck"]!;
        cards[4].Owner = null;
        AttachRestOrShopDeckFields(rest, run, player);
        Check(cookDeck.All(row => !row.ContainsKey("is_removable"))
            && rest["unavailable_reasons"] is Dictionary<string, string> restReasons
            && restReasons.ContainsKey("player.deck[4].owner"), "an unverified deck owner blocks all Cook fields");
        cards[4].Owner = player;

        var beforeShop = new Dictionary<string, object?>();
        AddDeckState(beforeShop, player, inCombat: false);
        var removal = new Dictionary<string, object?> { ["category"] = "card_removal", ["is_stocked"] = false, ["price"] = 75 };
        var shop = new Dictionary<string, object?>
        {
            ["state_type"] = "shop",
            ["player"] = beforeShop,
            ["shop"] = new Dictionary<string, object?> { ["items"] = new List<Dictionary<string, object?>> { removal } }
        };
        AttachRestOrShopDeckFields(shop, run, player);
        var shopDeck = (List<Dictionary<string, object?>>)beforeShop["deck"]!;
        Check(!shopDeck[0].ContainsKey("tags"), "abandoned removal offer does not trigger deck fields");
        removal["is_stocked"] = true;
        AttachRestOrShopDeckFields(shop, run, player);
        Check(shopDeck[0]["is_removable"] is true && shopDeck[5]["is_removable"] is false
            && (shopDeck[0]["tags"] as string[])!.SequenceEqual(["Strike"])
            && !shopDeck[0].ContainsKey("upgrade_preview"), "shop removal shares the deck fields");
        NEventRoom.Instance = null;
    }
}
