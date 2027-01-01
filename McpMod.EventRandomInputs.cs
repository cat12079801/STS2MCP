using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Events;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void AttachEventRandomInputs(Dictionary<string, object?> option, int index,
        EventRandomOption definition, EventModel localEvent, PublishedDeck? deck, string deckPath, Exception? deckError,
        Dictionary<string, object?>? playerState, EventOption shownOption)
    {
        var reasons = new Dictionary<string, string>();
        var inputs = new Dictionary<string, object?>
        {
            ["source"] = definition.Source,
            ["unavailable_reasons"] = reasons
        };
        var hookIssues = definition.Kind == EventRandomKind.CardRewards
            ? new List<Dictionary<string, object?>>() : null;
        var entryHooks = definition.Kind is EventRandomKind.Transform or EventRandomKind.Curse or EventRandomKind.TrashCards
            ? new EventDeckEntryHookCheck() : null;
        bool addsDoubt = definition.Source == "Trial.NondescriptInnocent";
        void Fail(string field, Exception error)
        {
            reasons[field] = Flatten($"{error.GetType().Name}: {error.Message}");
            Warn($"event.options[{index}].random_effect_inputs.{field}", error);
        }

        string path = "candidates";
        try
        {
            path = "owner";
            var owner = localEvent.Owner ?? throw new InvalidOperationException("Local event owner is unavailable.");
            if (entryHooks != null)
            {
                path = "run_context";
                entryHooks.InspectRoster(localEvent, owner, canReject: definition.Kind != EventRandomKind.Transform || addsDoubt);
            }
            path = "candidates";
            if (definition.Reason != null)
                reasons["effect"] = definition.Reason;
            else switch (definition.Kind)
            {
                case EventRandomKind.Tablet:
                    path = "decipher_count";
                    if (GetInstanceFieldValue(localEvent, "_decipherCount") is not int count || count < 0 || count > 4 ||
                        EventRandomOptions[typeof(TabletOfTruth)][count].Key != definition.Key)
                        throw new InvalidOperationException("Local decipher count does not match the current option.");
                    inputs[EventDecipherCountKey] = count;
                    path = "max_hp_loss";
                    decimal hp = ReadInitializedEventVars(localEvent)["DecipherMaxHpLoss"].BaseValue;
                    if (hp < 0) throw new InvalidOperationException("Max HP loss is negative.");
                    inputs["max_hp_loss"] = hp;
                    inputs["upgrade_count"] = count == 4 ? "all" : 1;
                    if (hp >= owner.Creature.MaxHp)
                    {
                        inputs["upgrade_deck_indices"] = Array.Empty<int>();
                        break;
                    }
                    goto case EventRandomKind.Upgrade;
                case EventRandomKind.Upgrade:
                case EventRandomKind.Downgrade:
                case EventRandomKind.Mirror:
                    if (definition.Kind != EventRandomKind.Downgrade)
                        inputs.TryAdd("upgrade_count", definition.Kind == EventRandomKind.Mirror ? 4 : 1);
                    if (definition.Kind != EventRandomKind.Upgrade && definition.Kind != EventRandomKind.Tablet)
                        inputs["downgrade_count"] = definition.Kind == EventRandomKind.Mirror ? 2 : 1;
                    if (deck == null) Fail(deckPath, deckError ?? new InvalidOperationException("Deck is unavailable."));
                    else ReadEventDeckStages(inputs, definition.Kind, deck, Fail);
                    break;
                case EventRandomKind.Transform:
                    path = "transformations";
                    if (deck == null)
                    {
                        entryHooks!.Fail(deckPath);
                        Fail(deckPath, deckError ?? new InvalidOperationException("Deck is unavailable."));
                    }
                    else AttachEventTransformations(option, inputs, deck, owner, entryHooks!, addsDoubt, Fail);
                    break;
                case EventRandomKind.Potion:
                case EventRandomKind.UncommonPotion:
                case EventRandomKind.PotionRewards:
                case EventRandomKind.ChestRewards:
                    path = "potion_candidates";
                    AttachEventPotionCandidates(inputs, definition.Kind, owner, playerState);
                    break;
                case EventRandomKind.Curse:
                    path = "card_candidates";
                    try { entryHooks!.InspectMuseumOffer(localEvent, shownOption, owner); }
                    catch (Exception ex)
                    {
                        entryHooks!.Fail("relic_offer");
                        Warn($"event.options[{index}].random_effect_inputs.relic_offer", ex);
                    }
                    inputs["card_candidates"] = BuildEventCardCandidates(entryHooks!.ReadCandidates(ModelDb.CardPool<CurseCardPool>()
                        .GetUnlockedCards(owner.UnlockState, owner.RunState.CardMultiplayerConstraint)
                        .Where(card => card.CanBeGeneratedByModifiers), owner), owner);
                    break;
                case EventRandomKind.TrashCards:
                    path = "card_candidates";
                    inputs["card_candidates"] = BuildEventCardCandidates(entryHooks!.ReadCandidates(ReadTrashHeapPool<CardModel>("Cards"), owner), owner);
                    break;
                case EventRandomKind.TrashRelics:
                    path = "relic_candidates";
                    inputs["relic_candidates"] = EventIdCounts(ReadTrashHeapPool<RelicModel>("Relics").Select(relic => relic.Id.Entry));
                    break;
                case EventRandomKind.Dolls:
                    path = "relic_candidates";
                    inputs["relic_candidates"] = EventIdCounts(ReadDollRoomRelicIds());
                    inputs["draw_count"] = definition.Key switch
                    {
                        "INITIAL.options.TAKE_SOME_TIME" => 2,
                        "INITIAL.options.EXAMINE" => 3,
                        _ => 1
                    };
                    inputs["choose_from_draw"] = definition.Key != "INITIAL.options.RANDOM";
                    break;
                case EventRandomKind.CardRewards:
                    path = "card_rewards";
                    AttachEventCardRewards(inputs, index, definition, localEvent, shownOption, owner, hookIssues!, reasons, Fail);
                    break;
                case EventRandomKind.ShownRemoval:
                    path = EventRemovalDeckIndexKey;
                    ReadEventShownRemoval(inputs, localEvent, shownOption, deck, deckPath, deckError, Fail);
                    break;
            }
        }
        catch (Exception ex)
        {
            if (hookIssues != null) AddEventCardHookIssue(hookIssues, "inspection_failed", path);
            entryHooks?.Fail(path);
            Fail(path, ex);
        }
        if (hookIssues != null) FinishEventCardRewardHookCheck(inputs, hookIssues, reasons);
        entryHooks?.Finish(inputs, reasons, definition.Kind == EventRandomKind.Transform ? "transformations.hooks" : "card_candidates.hooks");
        if (definition.Kind == EventRandomKind.ChestRewards) reasons["relic_candidates"] = RelicBagUnavailable;
        inputs["known"] = reasons.Count == 0;
        option["random_effect_inputs"] = inputs;
    }

    private static void ReadEventDeckStages(Dictionary<string, object?> inputs, EventRandomKind kind, PublishedDeck deck,
        Action<string, Exception> fail)
    {
        bool upgrade = kind != EventRandomKind.Downgrade;
        bool downgrade = kind is EventRandomKind.Downgrade or EventRandomKind.Mirror;
        var upIndices = new List<int>();
        var downIndices = new List<int>();
        bool complete = true;
        for (int i = 0; i < deck.Cards.Count; i++)
        {
            var card = deck.Cards[i];
            var row = deck.Rows[i];
            string context = $"player.deck[{i}]";
            string path = context + ".upgrade_level";
            try
            {
                int level = card.CurrentUpgradeLevel;
                int max = card.MaxUpgradeLevel;
                bool canUpgrade = card.IsUpgradable;
                bool isUpgraded = card.IsUpgraded;
                if (level < 0 || level > max || canUpgrade != (level < max) || isUpgraded != (level > 0) ||
                    !Equals(row.GetValueOrDefault("upgrade_level"), level) ||
                    !Equals(row.GetValueOrDefault("max_upgrade_level"), max) ||
                    !Equals(row.GetValueOrDefault("is_upgradable"), canUpgrade) ||
                    !Equals(row.GetValueOrDefault("is_upgraded"), isUpgraded))
                    throw new InvalidOperationException("Upgrade level or eligibility differs from the published deck.");
                bool up = upgrade && canUpgrade;
                bool down = downgrade && isUpgraded;
                if (!up && !down) continue;

                path = context + ".display";
                var copy = CreateIsolatedMutableClone(card);
                var before = ReadDeckDecisionDisplay(copy, PileType.Deck, (key, error) => fail($"{path}.{key}", error));
                if (before == null || before.Any(pair => !row.TryGetValue(pair.Key, out var value) || !SameDisplayValue(value, pair.Value)))
                    throw new InvalidOperationException("Current card display could not be verified.");

                if (up)
                {
                    upIndices.Add(i);
                    path = context + ".upgrade_after";
                    // Preserve the existing Hand/pre-finalize preview even when the stable
                    // Deck display after FinalizeUpgradeInternal has different values.
                    var after = ReadEventUpgradeStage(down ? CreateIsolatedMutableClone(card) : copy, level,
                        (key, error) => fail($"{context}.{key}", error), out var preview);
                    if (!row.ContainsKey("upgrade_preview")) row["upgrade_preview"] = preview;
                    row["upgrade_after"] = after;
                }
                if (down)
                {
                    downIndices.Add(i);
                    path = context + ".downgrade_preview";
                    copy.DowngradeInternal(1);
                    if (copy.CurrentUpgradeLevel != level - 1)
                        throw new InvalidOperationException("Downgrade did not decrease the level by one.");
                    var after = ReadEventDeckStage(copy, (key, error) => fail($"{path}.{key}", error));
                    row["downgrade_preview"] = after;
                    if (after != null && kind == EventRandomKind.Mirror && copy.IsUpgradable)
                    {
                        path += ".reupgrade_after";
                        after["reupgrade_after"] = ReadEventUpgradeStage(copy, level - 1,
                            (key, error) => fail($"{path}.{key}", error), out _, includePreview: false);
                    }
                }
            }
            catch (Exception ex)
            {
                complete = false;
                fail(path, ex);
            }
        }
        if (upgrade) inputs["upgrade_deck_indices"] = complete ? upIndices : null;
        if (downgrade) inputs["downgrade_deck_indices"] = complete ? downIndices : null;
    }

    // SlipperyBridge.GetNewRandomCard stores the card in _randomCardToLose, names it in the
    // RandomCard variable and the shown OVERCOME option previews that instance. Publish its
    // deck position only when all three agree; the next draw and its exclusions stay hidden.
    private static void ReadEventShownRemoval(Dictionary<string, object?> inputs, EventModel localEvent,
        EventOption shownOption, PublishedDeck? deck, string deckPath, Exception? deckError, Action<string, Exception> fail)
    {
        inputs[EventRemovalDeckIndexKey] = null;
        inputs["removal_card_id"] = null;
        if (deck == null)
        {
            fail(deckPath, deckError ?? new InvalidOperationException("Deck is unavailable."));
            return;
        }

        string path = EventRemovalDeckIndexKey;
        try
        {
            if (GetInstanceFieldValue(localEvent, "_randomCardToLose") is not CardModel card)
                throw new InvalidOperationException("The shown card to lose is unavailable.");
            int index = -1;
            for (int i = 0; i < deck.Cards.Count; i++)
            {
                if (ReferenceEquals(deck.Cards[i], card))
                {
                    index = i;
                    break;
                }
            }
            if (index < 0)
                throw new InvalidOperationException("The shown card to lose is not in the local deck.");
            path = $"player.deck[{index}].is_removable";
            if (!card.IsRemovable)
                throw new InvalidOperationException("The shown card to lose is not removable.");

            path = "removal_card.hover_tip";
            var tips = shownOption.HoverTips.OfType<CardHoverTip>().ToList();
            if (tips.Count != 1 || !ReferenceEquals(tips[0].Card, card))
                throw new InvalidOperationException("The option previews a different card.");
            path = "removal_card.title";
            if (ReadInitializedEventVars(localEvent)["RandomCard"] is not StringVar title || title.StringValue != card.Title)
                throw new InvalidOperationException("The option title names a different card.");

            inputs[EventRemovalDeckIndexKey] = index;
            inputs["removal_card_id"] = deck.Rows[index]["id"];
        }
        catch (Exception ex) { fail(path, ex); }
    }

    private static bool SameDisplayValue(object? left, object? right)
        => left is List<Dictionary<string, object?>> && right is List<Dictionary<string, object?>>
            ? JsonSerializer.Serialize(left) == JsonSerializer.Serialize(right)
            : Equals(left, right);

    private static Dictionary<string, object?>? ReadEventUpgradeStage(CardModel copy, int previousLevel,
        Action<string, Exception> fail, out Dictionary<string, object?>? preview, bool includePreview = true,
        Action<string>? readField = null)
    {
        readField?.Invoke("upgrade");
        copy.UpgradeInternal(silent: true);
        if (copy.CurrentUpgradeLevel != previousLevel + 1)
            throw new InvalidOperationException("Upgrade did not increase the level by one.");
        preview = includePreview
            ? ReadDeckDecisionDisplay(copy, PileType.Hand, (key, error) => fail($"upgrade_preview.{key}", error))
            : null;
        readField?.Invoke("finalize");
        copy.FinalizeUpgradeInternal();
        return ReadEventDeckStage(copy, (key, error) => fail(includePreview ? $"upgrade_after.{key}" : key, error), readField);
    }

    private static Dictionary<string, object?>? ReadEventDeckStage(CardModel copy, Action<string, Exception> fail,
        Action<string>? readField = null)
    {
        var row = ReadDeckDecisionDisplay(copy, PileType.Deck, fail);
        if (row == null) return null;
        readField?.Invoke("upgrade_level");
        row["upgrade_level"] = copy.CurrentUpgradeLevel;
        readField?.Invoke("max_upgrade_level");
        row["max_upgrade_level"] = copy.MaxUpgradeLevel;
        readField?.Invoke("is_upgradable");
        row["is_upgradable"] = copy.IsUpgradable;
        return row;
    }

    private static void AttachEventTransformations(Dictionary<string, object?> option, Dictionary<string, object?> inputs,
        PublishedDeck deck, Player player, EventDeckEntryHookCheck hooks, bool addsDoubt, Action<string, Exception> fail)
    {
        if (option.GetValueOrDefault("deck_effect_targets") is not Dictionary<string, object?> targets ||
            targets.GetValueOrDefault("known") is not true ||
            targets.GetValueOrDefault("rows") is not List<Dictionary<string, object?>> origins)
        {
            hooks.Fail("deck_effect_targets");
            fail("deck_effect_targets", new InvalidOperationException("Transformation selector targets are unavailable."));
            return;
        }

        if (addsDoubt)
        {
            try { hooks.InspectTrialAddition(targets, player); }
            catch (Exception ex)
            {
                hooks.Fail(EventPendingAdditionsKey);
                fail(EventPendingAdditionsKey, ex);
            }
        }
        bool sequential = targets.GetValueOrDefault("required_count") is int count && count > 1;
        var rows = new List<Dictionary<string, object?>>();
        foreach (var origin in origins)
        {
            int i = (int)origin["deck_index"]!;
            var row = new Dictionary<string, object?>
            {
                ["deck_index"] = i,
                ["card_id"] = origin["card_id"],
                ["candidates"] = null
            };
            rows.Add(row);
            string path = $"transformations[{i}].candidates";
            try
            {
                var originCopy = (CardModel)ShallowCloneMethod.Invoke(deck.Cards[i], null)!;
                var candidates = hooks.ReadCandidates(CardFactory.GetDefaultTransformationOptions(originCopy, isInCombat: false),
                    player, mayAlreadyBeInDeck: sequential);
                row["candidates"] = BuildEventCardCandidates(candidates, player);
            }
            catch (Exception ex)
            {
                hooks.Fail(path);
                fail(path, ex);
            }
        }
        inputs["transformations"] = rows;
    }

    private static List<Dictionary<string, object?>> BuildEventCardCandidates(IEnumerable<CardModel> cards, Player owner,
        bool includeUpgrade = false, IReadOnlySet<CardType>? eggTypes = null)
        => cards.GroupBy(card => eggTypes == null ? card.Id.Entry : ReadEventCardRewardField(card, "id", () =>
                card?.Id?.Entry is { } id && !string.IsNullOrWhiteSpace(id)
                    ? id : throw new InvalidOperationException("Candidate ID is unavailable.")), StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group =>
            {
                string field = "copy", stage = "";
                try
                {
                    var canonical = group.First();
                    var copy = canonical.ToMutable();
                    field = "owner";
                    copy.Owner = owner;
                    var row = ReadEventDeckStage(copy, Fail, ReadField)!;
                    row["id"] = group.Key;
                    field = "type";
                    var type = canonical.Type;
                    row["type"] = type.ToString();
                    field = "rarity";
                    row["rarity"] = canonical.Rarity.ToString();
                    row["multiplicity"] = group.Count();
                    if ((includeUpgrade || eggTypes?.Contains(type) == true) && row["is_upgradable"] is true)
                    {
                        stage = "upgrade_after.";
                        row["upgrade_after"] = ReadEventUpgradeStage(copy, (int)row["upgrade_level"]!,
                            Fail, out _, includePreview: false, readField: ReadField);
                    }
                    return row;
                }
                catch (Exception ex) when (eggTypes != null)
                {
                    throw new InvalidOperationException($"candidate {group.Key}.{stage}{field}: {ex.Message}", ex);
                }

                void ReadField(string key) => field = key;

                void Fail(string key, Exception error)
                {
                    field = key;
                    throw error;
                }
            }).ToList();

    private static IEnumerable<T> ReadTrashHeapPool<T>(string property) =>
        typeof(TrashHeap).GetProperty(property, BindingFlags.Static | BindingFlags.NonPublic)
            ?.GetValue(null) as T[] ?? throw new InvalidOperationException($"TrashHeap.{property} is unavailable.");

    private static IEnumerable<string> ReadDollRoomRelicIds() => ReadDollRoomRelics().Select(relic => relic.Id.Entry);

    private static IEnumerable<RelicModel> ReadDollRoomRelics()
    {
        var field = typeof(DollRoom).GetField("_dolls", BindingFlags.Static | BindingFlags.NonPublic);
        if (field?.GetValue(null) is not Array dolls)
            throw new InvalidOperationException("DollRoom._dolls is unavailable.");
        var relicField = field.FieldType.GetElementType()?.GetField("relic", BindingFlags.Instance | BindingFlags.Public);
        if (relicField == null)
            throw new InvalidOperationException("DollRoom.DollChoice.relic is unavailable.");
        foreach (var doll in dolls)
        {
            if (relicField.GetValue(doll) is not RelicModel relic || string.IsNullOrWhiteSpace(relic.Id.Entry))
                throw new InvalidOperationException("A DollRoom choice has no readable relic ID.");
            yield return relic;
        }
    }

    private static List<Dictionary<string, object?>> EventIdCounts(IEnumerable<string> ids)
        => ids.GroupBy(id => id, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new Dictionary<string, object?> { ["id"] = group.Key, ["multiplicity"] = group.Count() }).ToList();

    private static void AttachEventPotionCandidates(Dictionary<string, object?> inputs, EventRandomKind kind,
        Player owner, Dictionary<string, object?>? playerState)
    {
        if (playerState?.GetValueOrDefault("potion_generation_pool") is not Dictionary<string, object?> pool ||
            pool.GetValueOrDefault("known") is not true || !Equals(pool.GetValueOrDefault("player_id"), owner.NetId.ToString()) ||
            pool.GetValueOrDefault("potions") is not List<Dictionary<string, object?>> potions)
            throw new InvalidOperationException("The local player's potion generation pool is unavailable.");

        bool byRarity = kind is EventRandomKind.PotionRewards or EventRandomKind.ChestRewards;
        inputs["potion_draw_count"] = byRarity ? 2 : 1;
        inputs["potion_draw_rule"] = byRarity ? "independent_reward_rarity_rolls" : "uniform";
        if (byRarity)
            inputs["potion_rarity_thresholds"] = new Dictionary<string, float>
            {
                ["rare_at_most"] = 0.1f,
                ["uncommon_at_most"] = 0.35f
            };
        inputs["potion_candidates"] = potions
            .Select(p => p.GetValueOrDefault("id") is string { Length: > 0 } id &&
                         p.GetValueOrDefault("rarity") is string { Length: > 0 } rarity
                ? (Id: id, Rarity: rarity)
                : throw new InvalidOperationException("A potion option is missing its ID or rarity."))
            .Where(p => kind != EventRandomKind.UncommonPotion || p.Rarity == "Uncommon")
            .GroupBy(p => p)
            .Select(group => new Dictionary<string, object?>
            {
                ["id"] = group.Key.Id, ["rarity"] = group.Key.Rarity, ["multiplicity"] = group.Count()
            }).ToList();
    }

    private static void FormatEventRandomOptionMarkdown(StringBuilder sb, Dictionary<string, object?> option)
    {
        if (option.GetValueOrDefault("random_effect_inputs") is not Dictionary<string, object?> inputs) return;
        sb.AppendLine($"  - Random effect inputs: {(inputs["known"] is true ? "known" : "unavailable")} | {inputs["source"]}");
        foreach (string key in new[] { "decipher_count", "max_hp_loss", "upgrade_count", "upgrade_deck_indices",
            "downgrade_count", "downgrade_deck_indices", "removal_deck_index", "removal_card_id", "draw_count", "potion_draw_count" })
        {
            if (!inputs.TryGetValue(key, out var value)) continue;
            sb.AppendLine($"    - {key}: {(value is IEnumerable<int> indices ? $"[{string.Join(", ", indices)}]" : value ?? "unavailable")}");
        }
        foreach (string key in new[] { "transformations", "card_candidates", "relic_candidates", "potion_candidates", "card_rewards" })
            if (inputs.GetValueOrDefault(key) is List<Dictionary<string, object?>> rows)
                sb.AppendLine($"    - {key}: {rows.Count}");
        FormatEventCardRewardHooksMarkdown(sb, inputs);
        if (inputs["unavailable_reasons"] is Dictionary<string, string> reasons)
            foreach (var (key, reason) in reasons) sb.AppendLine($"    - {key}: {reason}");
    }

    private static void FormatRandomDeckStagesMarkdown(StringBuilder sb, Dictionary<string, object?> card)
    {
        Append("Finalized upgrade", card, "upgrade_after");
        Append("Downgrade", card, "downgrade_preview");
        if (card.GetValueOrDefault("downgrade_preview") is Dictionary<string, object?> downgraded)
            Append("Upgrade after downgrade", downgraded, "reupgrade_after");

        void Append(string label, Dictionary<string, object?> parent, string key)
        {
            if (!parent.TryGetValue(key, out var value)) return;
            if (value is Dictionary<string, object?> stage)
            {
                string star = stage["star_cost"] is string cost ? $" + {cost} star" : "";
                sb.AppendLine($"  - {label} (level {stage["upgrade_level"]}): {stage["name"]} ({stage["cost"]} energy{star}) - {stage["description"]}");
            }
            else sb.AppendLine($"  - {label}: unavailable");
        }
    }
}
