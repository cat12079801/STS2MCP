using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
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
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using LostWispEvent = MegaCrit.Sts2.Core.Models.Events.LostWisp;
using LostWispRelic = MegaCrit.Sts2.Core.Models.Relics.LostWisp;

namespace STS2_MCP;

public static partial class McpMod
{
    private const string DollTakeDescriptionKey = "DOLL_ROOM.pages.TAKE.options.TAKE.description";

    private sealed record EventRelicOffer(Func<RelicModel> Model, bool HasRelicTip = false,
        string? NameVariable = null, string? Effect = null);

    // The type and option key identify the callback on v0.115.0. Page and button
    // identity are checked separately before projecting any candidate.
    private static EventRelicOffer? GetFixedEventRelicOffer(EventModel canonical, string textKey) =>
        (canonical, textKey) switch
        {
            (SunkenStatue, "SUNKEN_STATUE.pages.INITIAL.options.GRAB_SWORD") =>
                new(ModelDb.Relic<SwordOfStone>, true, "Relic"),
            (ColossalFlower, "COLOSSAL_FLOWER.pages.REACH_DEEPER_2.options.POLLINOUS_CORE") =>
                new(ModelDb.Relic<PollinousCore>, true),
            (GraveOfTheForgotten, "GRAVE_OF_THE_FORGOTTEN.pages.INITIAL.options.ACCEPT") =>
                new(ModelDb.Relic<ForgottenSoul>, true),
            (RoomFullOfCheese, "ROOM_FULL_OF_CHEESE.pages.INITIAL.options.SEARCH") =>
                new(ModelDb.Relic<ChosenCheese>, true),
            (DrowningBeacon, "DROWNING_BEACON.pages.INITIAL.options.CLIMB") =>
                new(ModelDb.Relic<FresnelLens>, true),
            (TeaMaster, "TEA_MASTER.pages.INITIAL.options.BONE_TEA") => new(ModelDb.Relic<BoneTea>),
            (TeaMaster, "TEA_MASTER.pages.INITIAL.options.EMBER_TEA") => new(ModelDb.Relic<EmberTea>),
            (TeaMaster, "TEA_MASTER.pages.INITIAL.options.TEA_OF_DISCOURTESY") => new(ModelDb.Relic<TeaOfDiscourtesy>),
            (LostWispEvent, "LOST_WISP.pages.INITIAL.options.CLAIM") =>
                new(ModelDb.Relic<LostWispRelic>, true, Effect: "Adds DECAY before obtaining the relic."),
            (ShrineOfTheWarlord, "SHRINE_OF_THE_WARLORD.pages.INITIAL.options.TAKE_WINGS") =>
                new(ModelDb.Relic<MightyWings>, true, Effect: "Adds CLUMSY before obtaining the relic."),
            (RoundTeaParty, "ROUND_TEA_PARTY.pages.INITIAL.options.ENJOY_TEA") =>
                new(ModelDb.Relic<RoyalPoison>, true, Effect: "Fully heals the player after obtaining the relic."),
            (WuppyInTrouble, "WUPPY_IN_TROUBLE.pages.INITIAL.options.HELP_IMMEDIATELY") =>
                new(ModelDb.Relic<Wuppy>, Effect: "Adds INJURY and sets the pet's HP during acquisition."),
            (WuppyInTrouble, "WUPPY_IN_TROUBLE.pages.INITIAL.options.BE_CAUTIOUS") =>
                new(ModelDb.Relic<Wuppy>, Effect: "Sets the pet's HP during acquisition."),
            (ThermaeNonupeipe, "THERMAE_NONUPEIPE.pages.INITIAL.options.THERMAL_BATHS") => new(ModelDb.Relic<BathTowel>),
            (ThermaeNonupeipe, "THERMAE_NONUPEIPE.pages.INITIAL.options.PRIVATE_OASIS") => new(ModelDb.Relic<BathRobes>),
            (WelcomeToWongos, "WELCOME_TO_WONGOS.pages.INITIAL.options.MYSTERY_BOX") =>
                new(ModelDb.Relic<WongosMysteryTicket>, Effect: "May also grant WONGO_CUSTOMER_APPRECIATION_BADGE."),
            (WarHistorianRepy, "WAR_HISTORIAN_REPY.pages.INITIAL.options.UNLOCK_CAGE") =>
                new(ModelDb.Relic<HistoryCourse>, true, Effect: "Consumes a LANTERN_KEY and completes the quest."),
            _ => null
        };

    private static void AttachEventRelicOffers(List<Dictionary<string, object?>> options,
        IReadOnlyList<NEventOptionButton> buttons, EventRoom room, RunState run, Player? player)
    {
        if (run.GameMode != GameMode.Standard || run.IsCustomGame || run.Players.Count != 1 ||
            RunManager.Instance.NetService?.Type != NetGameType.Singleplayer)
            return;

        var canonical = room.CanonicalEvent;
        if (canonical is DollRoom)
        {
            AttachDollRelicOffers(options, buttons, room, run, player);
            return;
        }

        for (int index = 0; index < buttons.Count; index++)
        {
            var button = buttons[index];
            var option = button.Option;
            var fixedOffer = GetFixedEventRelicOffer(canonical, option.TextKey);
            var (tradeIndex, prefix) = (canonical, option.TextKey) switch
            {
                (RelicTrader, "RELIC_TRADER.pages.INITIAL.options.TOP") => (0, "Top"),
                (RelicTrader, "RELIC_TRADER.pages.INITIAL.options.MIDDLE") => (1, "Middle"),
                (RelicTrader, "RELIC_TRADER.pages.INITIAL.options.BOTTOM") => (2, "Bottom"),
                _ => (-1, "")
            };
            var (field, variable, effect) = (canonical, option.TextKey) switch
            {
                (MuseumOfTorture, "MUSEUM_OF_TORTURE.pages.DISPLAY.options.TAKE") =>
                    ("_offeredRelic", "Relic", "Adds a random curse after obtaining the relic."),
                (WelcomeToWongos, "WELCOME_TO_WONGOS.pages.INITIAL.options.FEATURED_ITEM") =>
                    ("_featuredItem", "RandomRelic", "May also grant WONGO_CUSTOMER_APPRECIATION_BADGE."),
                (ThermaeNonupeipe, "THERMAE_NONUPEIPE.pages.INITIAL.options.DRINK_WATERS") =>
                    ("_drinkRelic", "DrinkRelicName", "Adds GUILTY before obtaining the relic."),
                _ => (null, null, null)
            };
            Type? optionRelicType = (canonical, option.TextKey) switch
            {
                (HungryForMushrooms, "HUNGRY_FOR_MUSHROOMS.pages.INITIAL.options.BIG_MUSHROOM") => typeof(BigMushroom),
                (HungryForMushrooms, "HUNGRY_FOR_MUSHROOMS.pages.INITIAL.options.FRAGRANT_MUSHROOM") => typeof(FragrantMushroom),
                _ => null
            };
            if (fixedOffer == null && tradeIndex < 0 && field == null && optionRelicType == null) continue;
            if (!IsEventRelicButtonReady(button)) continue;

            string path = "event_room";
            try
            {
                var local = ReadEventRelicOption(index, button, room, run, player, ref path);
                if (local == null) continue;

                path = "page";
                string page = option.TextKey[..option.TextKey.IndexOf(".options.", StringComparison.Ordinal)] + ".description";
                // Repy reuses the initial option key after the chest has been unlocked.
                if (!HasEventRelicLocKey(local.Description, "events", page) &&
                    !(local is WarHistorianRepy && HasEventRelicLocKey(local.Description, "events",
                        "WAR_HISTORIAN_REPY.pages.UNLOCK_CHEST.description")))
                    throw new InvalidOperationException("The event body does not match the registered page.");

                path = "option.localization";
                if (!HasEventRelicLocKey(option.Title, "events", option.TextKey + ".title") ||
                    !(HasEventRelicLocKey(option.Description, "events", option.TextKey + ".description") ||
                      (optionRelicType != null && HasRelicOptionDescription(option))))
                    throw new InvalidOperationException("The title or description key does not match the registered option.");
                if (optionRelicType == null && option.Relic != null)
                    throw new InvalidOperationException("The option carries an unexpected relic model.");

                RelicModel relic;
                Dictionary<string, object?>? give = null;
                string? displayedDescription = null;
                if (tradeIndex >= 0)
                {
                    path = "trade.position";
                    if (index != tradeIndex) throw new InvalidOperationException("The trade key does not match the button index.");
                    (relic, give) = ReadEventRelicTrade(local, option, tradeIndex, prefix, ref path);
                }
                else if (field != null)
                {
                    path = $"gain.{field}";
                    relic = ReadDeclaredStateField<RelicModel>(local, canonical.GetType(), field);
                    path = "gain.display";
                    RequireDisplayedRelicName(option.Description, variable!, relic);
                    RequireRelicTips(option, relic);
                }
                else if (optionRelicType != null)
                {
                    path = "gain.option_relic";
                    if (option.Relic is not { } shown || shown.GetType() != optionRelicType ||
                        !shown.IsMutable || !ReferenceEquals(shown.Owner, player))
                        throw new InvalidOperationException("The option relic does not match the registered acquisition.");
                    relic = shown;
                    if (shown is FragrantMushroom) effect = "The acquisition hook damages the player and upgrades random cards.";
                    if (shown is BigMushroom) effect = "The acquisition hook increases max HP and updates the mushroom.";
                }
                else
                {
                    path = "gain.model";
                    relic = fixedOffer!.Model();
                    effect = fixedOffer.Effect;
                    path = "gain.display";
                    if (fixedOffer.NameVariable is { } name) RequireDisplayedRelicName(option.Description, name, relic);
                    if (fixedOffer.HasRelicTip) RequireRelicTips(option, relic);
                    if (relic is Wuppy)
                    {
                        // The game creates the pet later. Its event tip carries the effect text without placeholder HP.
                        if (option.HoverTips.SingleOrDefault(tip => tip.Id ==
                                "LocString with Title=relics.WUPPY.title and Description=relics.WUPPY.eventDescription")
                            is not HoverTip { Description.Length: > 0 } tip)
                            throw new InvalidOperationException("The displayed Wuppy tip is missing.");
                        displayedDescription = StripRichTextTags(tip.Description);
                    }
                }

                path = "gain";
                options[index]["relic_offer"] = EventRelicOfferValue(
                    ReadEventRelicCandidate(relic, index, ref path, displayedDescription), give, effect);
            }
            catch (Exception ex) { RecordEventRelicOfferFailure(options[index], index, path, ex); }
        }
    }

    private static bool IsEventRelicButtonReady(NEventOptionButton button) =>
        IsNodeVisible(button) && button.IsEnabled &&
        (_headlessRun != null || button.MouseFilter == Control.MouseFilterEnum.Stop) &&
        button.Option is { IsLocked: false, IsProceed: false, WasChosen: false };

    private static EventModel? ReadEventRelicOption(int index, NEventOptionButton button,
        EventRoom room, RunState run, Player? player, ref string path)
    {
        var local = ReadCurrentEventOption(index, button, room, run, player, ref path, skipChosenPage: true);
        if (local == null) return null;

        path = "local_event";
        if (local.GetType() != room.CanonicalEvent.GetType())
            throw new InvalidOperationException("The local event type does not match the registered event.");
        path = "owner";
        if (!ReferenceEquals(run.Players[0], player))
            throw new InvalidOperationException("The owner does not match the only player in the run.");
        path = "button.index";
        if (ReadDeclaredStateProperty<int>(button, typeof(NEventOptionButton), "Index") != index)
            throw new InvalidOperationException("The button's internal index does not match its position.");
        return local;
    }

    private static bool HasEventRelicLocKey(LocString? text, string table, string key) =>
        text?.LocTable == table && text.LocEntryKey == key;

    private static bool HasRelicOptionDescription(EventOption option) =>
        option.Relic is { } model && option.Description.LocTable == "relics" &&
        (option.Description.LocEntryKey == model.Id.Entry + ".eventDescription" ||
         option.Description.LocEntryKey == model.Id.Entry + ".description");

    private static void RequireDisplayedRelicName(LocString description, string variable, RelicModel model)
    {
        string title = model.Title.GetFormattedText();
        if (string.IsNullOrWhiteSpace(title) || !description.GetRawText().Contains("{" + variable + "}", StringComparison.Ordinal) ||
            !description.Variables.TryGetValue(variable, out var value) ||
            (value is StringVar text ? text.StringValue : value as string) != title)
            throw new InvalidOperationException($"The displayed {variable} does not match the relic title.");
    }

    private static void RequireRelicTips(EventOption option, params RelicModel[] relics)
    {
        // Relic tips point at the canonical model. Card, power and static keyword tips
        // can be interleaved (e.g. Happy Flower's energy tip in a trader option).
        var tips = option.HoverTips.Where(tip => tip.CanonicalModel is RelicModel).ToArray();
        if (tips.Length != relics.Length)
            throw new InvalidOperationException("The number of relic tips does not match the option.");
        for (int i = 0; i < tips.Length; i++)
        {
            if (tips[i] is not HoverTip { Title.Length: > 0, Description.Length: > 0 } shown ||
                !ReferenceEquals(shown.CanonicalModel, relics[i].CanonicalInstance) ||
                shown.Title != relics[i].Title.GetFormattedText())
                throw new InvalidOperationException($"Relic tip {i} does not match the displayed relic.");
        }
    }

    private static (RelicModel, Dictionary<string, object?>) ReadEventRelicTrade(EventModel local, EventOption option,
        int tradeIndex, string prefix, ref string path)
    {
        path = "give._ownedRelics";
        var owned = ReadDeclaredStateField<IReadOnlyList<RelicModel>>(local, typeof(RelicTrader), "_ownedRelics")[tradeIndex];
        path = "gain._newRelics";
        var gain = ReadDeclaredStateField<IReadOnlyList<RelicModel>>(local, typeof(RelicTrader), "_newRelics")[tradeIndex];

        path = "give.owned_index";
        var relics = local.Owner!.Relics;
        int ownedIndex = -1;
        for (int i = 0; i < relics.Count; i++)
        {
            if (!ReferenceEquals(relics[i], owned)) continue;
            if (ownedIndex >= 0) throw new InvalidOperationException("The offered relic reference occupies more than one owned position.");
            ownedIndex = i;
        }
        if (ownedIndex < 0 || !owned.IsTradable)
            throw new InvalidOperationException("The offered relic is not a tradable relic in the owner's inventory.");

        path = "give.display";
        RequireDisplayedRelicName(option.Description, prefix + "RelicOwned", owned);
        path = "gain.display";
        RequireDisplayedRelicName(option.Description, prefix + "RelicNew", gain);
        path = "trade.tips";
        RequireRelicTips(option, owned, gain);
        return (gain, new Dictionary<string, object?> { ["id"] = owned.Id.Entry, ["owned_index"] = ownedIndex });
    }

    private static void AttachDollRelicOffers(List<Dictionary<string, object?>> options,
        IReadOnlyList<NEventOptionButton> buttons, EventRoom room, RunState run, Player? player)
    {
        var readyRows = Enumerable.Range(0, buttons.Count).Where(i => IsEventRelicButtonReady(buttons[i])).ToArray();
        if (readyRows.Length == 0 ||
            !readyRows.Any(i => buttons[i].Option.Title.LocTable == "relics" ||
                HasEventRelicLocKey(buttons[i].Option.Description, "events", DollTakeDescriptionKey)))
            return;

        string path = "event_room";
        try
        {
            var local = ReadEventRelicOption(readyRows[0], buttons[readyRows[0]], room, run, player, ref path);
            if (local == null) return;

            path = "page";
            int count = local.Description?.LocTable == "events" ? local.Description.LocEntryKey switch
            {
                "DOLL_ROOM.pages.TAKE_SOME_TIME.description" => 2,
                "DOLL_ROOM.pages.EXAMINE.description" => 3,
                _ => 0
            } : 0;
            if (count == 0) throw new InvalidOperationException("This is not a Doll Room selection page.");

            path = "current_options";
            if (GetInstanceFieldValue(local, "_currentOptions") is not IReadOnlyList<EventOption> current ||
                current.Count != count || buttons.Count != count || readyRows.Length != count)
                throw new InvalidOperationException($"Expected {count} displayed, selectable doll options.");

            path = "gain._dolls";
            var models = new Dictionary<string, RelicModel>();
            foreach (var model in ReadDollRoomRelics())
            {
                if (model.Title is not { LocTable: "relics" } title || !models.TryAdd(title.LocEntryKey, model))
                    throw new InvalidOperationException("A doll model or its title key is invalid or duplicated.");
            }
            if (models.Count != 3) throw new InvalidOperationException("Expected three registered doll models.");

            var seen = new HashSet<string>();
            var gains = new List<Dictionary<string, object?>>();
            for (int index = 0; index < count; index++)
            {
                var button = buttons[index];
                path = $"dolls[{index}]";
                string buttonPath = path;
                if (!ReferenceEquals(ReadEventRelicOption(index, button, room, run, player, ref path), local))
                    throw new InvalidOperationException("The doll button belongs to a different page.");

                path = buttonPath + ".localization";
                if (button.Option.Relic != null || button.Option.Title is not { LocTable: "relics" } title ||
                    !models.TryGetValue(title.LocEntryKey, out var model) || !seen.Add(model.Id.Entry) ||
                    !HasEventRelicLocKey(button.Option.Description, "events", DollTakeDescriptionKey))
                    throw new InvalidOperationException("The doll title or option description is missing, foreign or duplicated.");

                path = buttonPath + ".display";
                RequireDisplayedRelicName(button.Option.Description, "RelicName", model);
                RequireRelicTips(button.Option, model);
                path = buttonPath + ".gain";
                gains.Add(ReadEventRelicCandidate(model, index, ref path));
            }
            for (int index = 0; index < count; index++)
                options[index]["relic_offer"] = EventRelicOfferValue(gains[index], null, null);
        }
        catch (Exception ex)
        {
            foreach (int index in readyRows)
                RecordEventRelicOfferFailure(options[index], index, path, ex);
        }
    }

    private static Dictionary<string, object?> ReadEventRelicCandidate(RelicModel relic, int index,
        ref string path, string? displayedDescription = null)
    {
        var gain = BuildRelicCandidate(relic, index, "event");
        if (displayedDescription != null) gain["description"] = displayedDescription;
        if (gain.TryGetValue("vars", out var vars) &&
            (vars is not Dictionary<string, object?> values ||
             values.GetValueOrDefault(RelicCandidateMaxHpKey) is not decimal maxHp || maxHp <= 0))
        {
            path += ".vars." + RelicCandidateMaxHpKey;
            throw new InvalidOperationException("The candidate's MaxHpVar is unavailable or invalid.");
        }
        if (gain["id"] is not string { Length: > 0 } || gain["name"] is not string { Length: > 0 } ||
            gain["description"] is not string { Length: > 0 })
            throw new InvalidOperationException("The relic ID, title or description is missing.");
        return gain;
    }

    private static Dictionary<string, object?> EventRelicOfferValue(Dictionary<string, object?>? gain,
        Dictionary<string, object?>? give, string? effect, string? failedPath = null, string? failure = null)
    {
        var reasons = new Dictionary<string, string>();
        if (effect != null) reasons["effects"] = effect;
        if (failedPath != null) reasons[failedPath] = failure!;
        return new Dictionary<string, object?>
        {
            ["known"] = gain != null,
            ["gain"] = gain,
            ["give"] = give,
            ["unavailable_reasons"] = reasons
        };
    }

    private static void RecordEventRelicOfferFailure(Dictionary<string, object?> option, int index, string path, Exception ex)
    {
        option["relic_offer"] = EventRelicOfferValue(null, null, null, path, Flatten($"{ex.GetType().Name}: {ex.Message}"));
        Warn($"event.options[{index}].relic_offer.{path}", ex);
    }

    private static void FormatEventRelicOfferMarkdown(StringBuilder sb, Dictionary<string, object?> option)
    {
        if (option.GetValueOrDefault("relic_offer") is not Dictionary<string, object?> offer ||
            offer.GetValueOrDefault("unavailable_reasons") is not Dictionary<string, string> reasons)
            return;
        if (offer["known"] is true && offer["gain"] is Dictionary<string, object?> gain)
        {
            string vars = gain.GetValueOrDefault("vars") is Dictionary<string, object?> values
                ? $" (Max HP +{values[RelicCandidateMaxHpKey]})" : "";
            sb.AppendLine($"  - Gain relic: `{gain["id"]}` {gain["name"]}{vars}");
            if (offer["give"] is Dictionary<string, object?> give)
                sb.AppendLine($"  - Give relic: `{give["id"]}` (owned index {give["owned_index"]})");
            if (reasons.TryGetValue("effects", out string? effect))
                sb.AppendLine($"  - {effect}");
        }
        else
            sb.AppendLine($"  - Relic offer unavailable ({string.Join(", ", reasons.Keys)})");
    }
}
