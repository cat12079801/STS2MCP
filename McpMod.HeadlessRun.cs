using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Rewards;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

/// <summary>What the host knows about the screen a full game would show. The host owns the input loop;
/// nothing here is read from the draw order, the RNG or the host's own observation encoder.</summary>
public sealed class HeadlessRunView
{
    internal readonly NEventRoom EventUi = (NEventRoom)RuntimeHelpers.GetUninitializedObject(typeof(NEventRoom));
    /// <summary>Points the map screen would offer (RunSessionMap.Travelable).</summary>
    public IReadOnlyList<MapPoint> Travelable = [];
    public bool RestCanProceed;
    /// <summary>The open selection's own prompt, with its variables.</summary>
    public LocString? Prompt;
    public IReadOnlyList<CardModel>? GridCards;
    /// <summary>The reward list that takes input now, or null when none is open or something covers it. IsTerminal is
    /// the list of a finished fight, IsSphere a list opened by the Crystal Sphere.</summary>
    public Func<(RewardsSet Set, bool IsTerminal, bool IsSphere)?>? RewardInput { get; init; }

    public HeadlessRunView() => GC.SuppressFinalize(EventUi);
}

public sealed record HeadlessGrid(string Method, IReadOnlyList<CardModel> Cards, IReadOnlyList<int> Selected, int Min, int Max,
    bool Cancelable, bool ManualConfirm, bool Preview, string? PromptTable, string? PromptKey, EnchantmentModel? Enchantment, int? EnchantmentAmount);

public static partial class McpMod
{
    private static readonly ConditionalWeakTable<object, string> HeadlessIds = new();
    private static readonly ConditionalWeakTable<EventModel, EventOption> HeadlessProceedOptions = new();
    private static readonly ConditionalWeakTable<EventOption, NEventOptionButton> HeadlessButtons = new();
    private static readonly Dictionary<Type, NCardGridSelectionScreen> HeadlessGridScreens = new();

    private static string HeadlessId(object key) => HeadlessIds.GetValue(key, static _ => Guid.NewGuid().ToString("N"));

    public static void InitializeHeadlessRun(Action<Action> dispatch, HeadlessRunView view)
    {
        InitializeHeadlessCombat(dispatch);
        _headlessRun = view;
        _rewardTrackingAvailable = true; // The host reports every stage below instead of the UI patches.
        InstallRewardPotionTracking();
    }

    private static T HeadlessNode<T>() where T : class
    {
        var node = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(node);
        return node;
    }

    private static void SetHeadlessField(object node, Type type, string name, object? value)
        => (type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new MissingFieldException(type.FullName, name)).SetValue(node, value);

    // ------------------------------------------------------------------ state

    /// <summary>Builds the non-combat state of one screen. <paramref name="attach"/> fills the screen's own section.</summary>
    public static Dictionary<string, object?> ReadHeadlessScreen(RunState run, string version, string commit, string screen,
        Action<Dictionary<string, object?>>? attach = null)
    {
        BeginStateWarnings();
        _headlessSelecting = false;
        var player = run.Players[0];
        var state = NewStateResult(screen);
        state["game_version"] = version;
        state["game_commit"] = commit;
        List<ShopPickupRelic>? pickups = null;
        switch (screen)
        {
            case "map": state["map"] = BuildMapState(run); break;
            case "rest_site": state["rest_site"] = BuildRestSiteState((RestSiteRoom)run.CurrentRoom!, run); break;
            case "shop": state["shop"] = BuildShopState((MerchantRoom)run.CurrentRoom!, run, out pickups); break;
            case "game_over":
                state["game_over"] = new Dictionary<string, object?>
                {
                    ["message"] = "Run ended.",
                    ["options"] = new List<string> { "main_menu" }
                };
                break;
        }
        attach?.Invoke(state);
        // A selection or reward opened during a fight keeps the fight in view, as the live state does.
        if (run.CurrentRoom is CombatRoom room && CombatManager.Instance.IsInProgress && !state.ContainsKey("battle"))
        {
            try { state["battle"] = BuildBattleState(run, room, player); }
            catch (Exception ex) { Warn("battle.selection", ex); }
        }
        state["run"] = BuildRunState(run);
        AttachLocalPlayerState(state, run, player);
        var playerState = state.GetValueOrDefault("player") as Dictionary<string, object?>;
        if (screen == "event")
            state["event"] = BuildEventState((EventRoom)run.CurrentRoom!, run, player, playerState);
        if (screen == "shop")
            AttachShopPickupDeck((Dictionary<string, object?>)state["shop"]!, pickups, player, playerState);
        // The host only reads a settled game. A potion preparation can still be pending there, with the live reason.
        bool preparing = screen == "rewards" && HeadlessRewardPotionPending;
        state["is_resolving"] = preparing;
        if (preparing) state["resolving_reasons"] = new List<string> { "reward_potion_preparation_pending" };
        AttachMapEventContext(state, run, player);
        EndStateWarnings(state);
        return state;
    }

    private static void AttachHeadlessRoomInput(Dictionary<string, object?> state, AbstractRoom room,
        List<Dictionary<string, object?>> options)
    {
        if (room is not (EventRoom { CanonicalEvent: Darv } or RestSiteRoom)) return;
        bool rest = room is RestSiteRoom;
        state["room_input"] = new Dictionary<string, object?>
        {
            ["room_id"] = HeadlessId(room),
            ["foreground"] = true,
            ["reason"] = null,
            ["option_indices"] = options.Where(row => rest ? row["is_enabled"] is true
                : row["is_locked"] is false && row["was_chosen"] is false).Select(row => (int)row["index"]!).ToArray(),
            ["can_advance_dialogue"] = false,
            ["can_proceed"] = rest && _headlessRun!.RestCanProceed
        };
    }

    // Reflection would run the node types' static constructors, which need the native engine.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Event>k__BackingField")]
    private static extern ref EventModel HeadlessButtonEvent(NEventOptionButton button);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Option>k__BackingField")]
    private static extern ref EventOption HeadlessButtonOption(NEventOptionButton button);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Index>k__BackingField")]
    private static extern ref int HeadlessButtonIndex(NEventOptionButton button);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_isEnabled")]
    private static extern ref bool HeadlessButtonEnabled(NClickableControl control);

    private static List<NEventOptionButton> HeadlessEventButtons(EventRoom room)
    {
        var local = RunManager.Instance.EventSynchronizer.GetLocalEvent();
        var options = local.IsFinished
            ? [HeadlessProceedOption(local)]
            : local.CurrentOptions;
        var buttons = new List<NEventOptionButton>();
        // NEventRoom.SetDescription and NEventOptionButton._Ready fill in the page's variables.
        if (local.Description is { } page && page.Exists())
        {
            local.Owner!.Character.AddDetailsTo(page, local.FoolPronounGuess);
            page.Add("IsMultiplayer", false);
            local.DynamicVars.AddTo(page);
        }
        for (int i = 0; i < options.Count; i++)
        {
            var button = HeadlessButtons.GetValue(options[i], static _ => HeadlessNode<NEventOptionButton>());
            local.DynamicVars.AddTo(options[i].Description);
            local.DynamicVars.AddTo(options[i].Title);
            HeadlessButtonEvent(button) = local;
            HeadlessButtonOption(button) = options[i];
            HeadlessButtonIndex(button) = i;
            HeadlessButtonEnabled(button) = !options[i].IsLocked;
            buttons.Add(button);
        }
        return buttons;
    }

    // NEventRoom.SetOptions adds this row to a finished event.
    private static EventOption HeadlessProceedOption(EventModel local) =>
        HeadlessProceedOptions.GetValue(local, static model => new EventOption(model, NEventRoom.Proceed, "PROCEED", false, true));

    public static IReadOnlyList<EventOption> HeadlessEventOptions(EventModel local) =>
        local.IsFinished ? [HeadlessProceedOption(local)] : local.CurrentOptions;

    private static void AddHeadlessMapOptions(Dictionary<string, object?> state, List<Dictionary<string, object?>> nextOptions,
        RunState run, Dictionary<(int, int), List<string>> marks)
    {
        foreach (var point in _headlessRun!.Travelable.OrderBy(point => point.coord.col))
        {
            var option = new Dictionary<string, object?>
            {
                ["index"] = nextOptions.Count,
                ["col"] = point.coord.col,
                ["row"] = point.coord.row,
                ["type"] = point.PointType.ToString()
            };
            AddMapNodeMarks(option, point, marks);
            var children = point.Children.OrderBy(child => child.coord.col).Select(child => new Dictionary<string, object?>
            {
                ["col"] = child.coord.col, ["row"] = child.coord.row, ["type"] = child.PointType.ToString()
            }).ToList();
            if (children.Count > 0) option["leads_to"] = children;
            nextOptions.Add(option);
        }
        state["travel_enabled"] = true;
    }

    // ------------------------------------------------------------------ rewards

    public static void HeadlessRewardsOpen(RewardsSet set)
    {
        if (!_rewardSession.IsScreen(set)) ClearRewardPotionState();
        _rewardSession.Open(set, RunManager.Instance.DebugOnlyGetState());
        foreach (var reward in set.Rewards) _rewardSession.Register(reward, fresh: true);
        _rewardSession.Sync(set.Rewards.Where(reward => !reward.SuccessfullySelected));
    }

    public static void HeadlessRewardBegin(Reward reward)
    {
        if (_rewardSession.Find(reward) is not { } entry) return;
        ClearRewardPotionState(); // As RewardStarted does.
        _rewardSession.Begin(entry);
    }
    public static void HeadlessRewardAwait(Reward reward) { if (_rewardSession.Find(reward) is { } entry) _rewardSession.AwaitChoice(entry); }
    public static void HeadlessRewardChoice(Reward reward, string kind, string? option)
    { if (_rewardSession.Find(reward) is { } entry) _rewardSession.Choice(entry, kind, option); }
    public static void HeadlessRewardComplete(Reward reward, bool consumed)
    { if (_rewardSession.Find(reward) is { } entry) _rewardSession.Complete(entry, consumed); }

    /// <summary>Fills the rewards section. <paramref name="sphere"/> puts the sphere's session into the potion input,
    /// so that its operations require expected_reward_session_id.</summary>
    public static void AttachHeadlessRewards(Dictionary<string, object?> state, RewardsSet set, RunState run,
        bool terminal, bool sphere = false)
    {
        var section = BuildHeadlessRewardListState(set, run, terminal, sphere, out var rewards);
        AttachRewardPotionState(section, set, run, rewards.Any(reward => reward is PotionReward),
            () => ReadHeadlessRewardPotionInput(set, run, section, rewards));
        state["rewards"] = section;
    }

    private static Dictionary<string, object?> BuildHeadlessRewardListState(RewardsSet set, RunState run,
        bool terminal, bool sphere, out List<Reward> rewards)
    {
        BindHeadlessRoomRewards(set, run, terminal);
        HeadlessRewardsOpen(set);
        var section = new Dictionary<string, object?> { ["screen_revision"] = _rewardSession.Revision };
        AttachRoomRewardReturn(section, set, run);
        var items = new List<Dictionary<string, object?>>();
        rewards = [];
        foreach (var reward in set.Rewards.Where(reward => !reward.SuccessfullySelected))
        {
            var entry = _rewardSession.Find(reward)!;
            if (entry.SelectionState == "claimed") continue;
            rewards.Add(reward);
            var item = entry.Describe(claimable: true);
            item["index"] = items.Count;
            item["type"] = GetRewardTypeName(reward);
            item["description"] = SafeGetText(() => reward.Description);
            if (reward is GoldReward gold) item["gold_amount"] = gold.Amount;
            else if (reward is PotionReward { Potion: { } potion })
            {
                item["potion_id"] = potion.Id.Entry;
                item["potion_name"] = SafeGetText(() => potion.Title);
                item["potion_description"] = SafeGetText(() => potion.DynamicDescription);
            }
            items.Add(item);
        }
        section["items"] = items;
        section["selection_history"] = _rewardSession.Entries.Select(entry =>
            entry.Describe(_rewardSession.Claimable.Contains(entry))).ToList();
        section["can_proceed"] = !set.DisallowSkipping || items.Count == 0;
        if (run.CurrentRoom is CombatRoom { RoomType: RoomType.Boss })
            section["boss_exit"] = HeadlessBossExit(run, terminal);
        if (sphere) section["reward_session_id"] = _rewardSession.SessionId;
        return section;
    }

    /// <summary>Rebuilds the list the way the next state read would, so that both compare the same input.</summary>
    private static RewardPotionInput? ReadCurrentHeadlessRewardPotionInput(RunState run,
        RewardPotionPreparation? executing, GameAction? finishing)
    {
        if (_headlessRun?.RewardInput?.Invoke() is not { } input) return null;
        var section = BuildHeadlessRewardListState(input.Set, run, input.IsTerminal, input.IsSphere, out var rewards);
        return ReadHeadlessRewardPotionInput(input.Set, run, section, rewards, executing, finishing);
    }

    private static RewardPotionInput? ReadHeadlessRewardPotionInput(RewardsSet set, RunState run,
        Dictionary<string, object?> section, List<Reward> rewards, RewardPotionPreparation? executing = null,
        GameAction? finishing = null) =>
        ReadRewardPotionInput(set, run, section, rewards,
            rewards.OfType<PotionReward>().Select(reward => (reward, (NRewardButton?)null)),
            proceed: null, section["can_proceed"] is true, executing, finishing);

    /// <summary>A submitted preparation has not finished; the host accepts no other action until it has.</summary>
    public static bool HeadlessRewardPotionPending => _rewardPotionPreparation is { Stage: "pending" };

    public static Dictionary<string, object?> HeadlessPrepareRewardPotion(RunState run, Dictionary<string, JsonElement> data) =>
        ExecutePrepareRewardPotion(run.Players[0], data);

    /// <summary>The error of a claim_reward with expected_input_id, or null when the host may claim.</summary>
    public static Dictionary<string, object?>? HeadlessCheckPreparedPotionClaim(Dictionary<string, JsonElement> data, Reward reward) =>
        _rewardSession.Find(reward) is { } entry ? CheckPreparedPotionClaim(data, entry) : RewardPotionInputError(null);

    /// <summary>The error of a proceed with expected_input_id, or null when the host may leave the list.</summary>
    public static Dictionary<string, object?>? HeadlessCheckRewardPotionProceed(Dictionary<string, JsonElement> data,
        out string? expected) => CheckRewardPotionProceed(data, out _, out expected);

    // The routes of AttachBossRewardExit, without the screen checks.
    private static Dictionary<string, object?> HeadlessBossExit(RunState run, bool terminal)
    {
        var first = run.Map.BossMapPoint;
        var second = run.Map.SecondBossMapPoint;
        if (terminal && second != null && ReferenceEquals(run.CurrentMapPoint, first))
            return new()
            {
                ["route"] = "second_boss_map",
                ["next_boss"] = new Dictionary<string, object?> { ["col"] = second.coord.col, ["row"] = second.coord.row }
            };
        bool last = terminal && ReferenceEquals(run.CurrentMapPoint, second ?? first);
        return new() { ["route"] = !last ? "other" : run.CurrentActIndex == run.Acts.Count - 1 ? "architect" : "next_act_map" };
    }

    public static string? HeadlessRewardError(string? id, int? index, string? revision, out Reward? reward)
    {
        var error = _rewardSession.Resolve(id, index, revision, out var entry);
        reward = entry?.Key as Reward;
        return error;
    }

    public static string? HeadlessRewardId(Reward? reward) => reward == null ? null : _rewardSession.Find(reward)?.Id;
    public static string HeadlessRewardRevision => _rewardSession.Revision;
    public static void AppendHeadlessRewardOutcome(Dictionary<string, object?> result)
    {
        var id = (result.GetValueOrDefault("parent_reward_id") ?? result.GetValueOrDefault("reward_id")) as string;
        var entry = id == null ? null : _rewardSession.Entries.FirstOrDefault(row => row.Id == id);
        if (id == null) return;
        bool observed = entry is { Resolving: false, SelectionState: "claimed" or "skipped" };
        result["outcome_observed"] = observed;
        result["selection_state"] = entry?.SelectionState ?? "unknown";
        result["reward_consumed"] = observed ? entry!.SelectionState == "claimed" : null;
        if (!observed) return;
        result["action_stage"] = "resolved";
        result["claimable"] = _rewardSession.Claimable.Contains(entry!);
        result["selection_closed"] = true;
    }

    public static string HeadlessRewardLabel(Reward reward) => reward switch
    {
        GoldReward gold => $"gold ({gold.Amount})",
        PotionReward potion => $"potion ({SafeGetText(() => potion.Potion?.Title)})",
        CardReward => "card (opens card selection)",
        _ => GetRewardTypeName(reward)
    };

    public static void AttachHeadlessCardReward(Dictionary<string, object?> state, Reward? parent, IReadOnlyList<CardModel> cards,
        IReadOnlyList<CardRewardAlternative> alternatives)
    {
        var entry = parent == null ? null : _rewardSession.Find(parent);
        var combat = GetLiveCombatStateForSelection();
        if (combat != null) RefreshCardUidRegistry(combat);
        var rows = cards.Select((card, index) =>
        {
            var row = BuildCardInfo(card);
            row["index"] = index;
            AttachUpgradePreview(row, card);
            if (combat != null) row["combat_instance"] = BuildSelectionCandidateInstance(card);
            return row;
        }).ToList();
        var options = alternatives.Select((option, index) => new Dictionary<string, object?>
        {
            ["index"] = index,
            ["option_id"] = option.OptionId,
            ["title"] = SafeGetText(() => option.Title),
            ["enabled"] = true
        }).ToList();
        var section = new Dictionary<string, object?>
        {
            ["parent_reward_id"] = entry?.Id,
            ["selection_state"] = entry?.SelectionState ?? "unknown",
            ["cards"] = rows,
            ["alternatives"] = options,
            ["can_skip"] = alternatives.Any(option => option.OptionId.Equals("Skip", StringComparison.OrdinalIgnoreCase))
        };
        if (entry != null) AttachRoomRewardReturn(section, _rewardSession.Screen, RunManager.Instance.DebugOnlyGetState());
        state["card_reward"] = section;
    }

    // ------------------------------------------------------------------ treasure

    // The network type is left out: the host only creates single-player runs.
    private static bool IsHeadlessStandardSolo(RunState run) =>
        run.GameMode == GameMode.Standard && !run.IsCustomGame && run.Players.Count == 1;

    /// <summary>BuildFakeMerchantState without its node: the shelf and the input come from the event model.</summary>
    public static void AttachHeadlessFakeMerchant(Dictionary<string, object?> state, RunState run)
    {
        var room = (EventRoom)run.CurrentRoom!;
        var merchant = (FakeMerchant)(room.LocalMutableEvent ?? room.CanonicalEvent);
        var shop = merchant.StartedFight
            ? new Dictionary<string, object?> { ["items"] = new List<Dictionary<string, object?>>() }
            : BuildFakeMerchantShopItems(merchant.Inventory);
        shop["can_proceed"] = true;
        foreach (var (key, value) in ObserveHeadlessFakeMerchant(room, run, HeadlessId(room), IsHeadlessStandardSolo(run)).State)
            shop[key] = value;
        state["fake_merchant"] = new Dictionary<string, object?>
        {
            ["event_id"] = merchant.Id.Entry,
            ["event_name"] = SafeGetText(() => merchant.Title),
            ["started_fight"] = merchant.StartedFight,
            ["shop"] = shop
        };
        if (merchant.StartedFight)
            ((Dictionary<string, object?>)state["fake_merchant"]!)["message"] = "The fake merchant has been defeated. Proceed to map.";
    }

    /// <summary>The stages of ObserveTreasure. <paramref name="phase"/> is closed, offered or finished.</summary>
    public static void AttachHeadlessTreasure(Dictionary<string, object?> state, RunState run, string phase, bool empty)
    {
        var room = run.CurrentRoom!;
        var view = new TreasureObservation();
        var section = view.State;
        bool closed = phase == "closed", offered = phase == "offered";
        section["room_id"] = HeadlessId(room);
        section["game_mode"] = run.GameMode.ToString();
        section["chest_visible"] = true;
        section["chest_enabled"] = closed;
        section["can_open"] = closed;
        section["can_proceed"] = !closed;
        section["proceed_is_skip"] = offered;
        section["candidates_complete"] = offered;
        section[TreasureEmptyChestKey] = closed ? null : empty;
        if (offered)
        {
            var relics = RunManager.Instance.TreasureRoomRelicSynchronizer.CurrentRelics!;
            section["relics"] = relics.Select((relic, index) => BuildRelicCandidate(relic, index, "treasure")).ToList();
            view.Offers = relics.Select((relic, index) => new TreasureOffer(index, relic, null!)).ToList();
            section[TreasurePickRoundKey] = 0;
        }
        view.Ready(phase, run.Players[0].NetId);
        state["treasure"] = section;
    }

    // ------------------------------------------------------------------ deck and card selection

    private static NCardGridSelectionScreen HeadlessGridScreen(HeadlessGrid grid)
    {
        Type type = grid.Method switch
        {
            "FromDeckForUpgrade" => typeof(NDeckUpgradeSelectScreen),
            "FromDeckForTransformation" => typeof(NDeckTransformSelectScreen),
            "FromDeckForEnchantment" => typeof(NDeckEnchantSelectScreen),
            "FromDeckForRemoval" or "FromDeckGeneric" => typeof(NDeckCardSelectScreen),
            "FromSimpleGrid" or "FromSimpleGridForRewards" => typeof(NSimpleCardSelectScreen),
            _ => throw new NotSupportedException($"headless grid selection unavailable: {grid.Method}")
        };
        if (!HeadlessGridScreens.TryGetValue(type, out var screen))
        {
            screen = (NCardGridSelectionScreen)RuntimeHelpers.GetUninitializedObject(type);
            GC.SuppressFinalize(screen);
            HeadlessGridScreens.Add(type, screen);
        }
        return screen;
    }

    public static string HeadlessGridType(string method) => method switch
    {
        "FromDeckForUpgrade" => "upgrade",
        "FromDeckForTransformation" => "transform",
        "FromDeckForEnchantment" => "enchant",
        "FromDeckForRemoval" or "FromDeckGeneric" => "select",
        "FromSimpleGrid" or "FromSimpleGridForRewards" => "simple_select",
        _ => throw new NotSupportedException($"headless grid selection unavailable: {method}")
    };

    public static void AttachHeadlessGrid(Dictionary<string, object?> result, RunState run, HeadlessGrid grid)
    {
        var screen = HeadlessGridScreen(grid);
        var player = run.Players[0];
        var state = new Dictionary<string, object?> { ["screen_type"] = HeadlessGridType(grid.Method) };
        AddCardSelectVisibilityFields(state, new CardSelectVisibility(true, null, false, null));
        AttachHeadlessPrompt(state, grid.PromptTable, grid.PromptKey);
        bool simple = screen is NSimpleCardSelectScreen;
        if (simple && GetLiveCombatStateForSelection() != null)
            state["choice_source"] = BuildChoiceSource("simple_grid", null, run);
        var decision = BuildDecisionContext(simple ? "simple_grid" : "deck", null, run,
            state.GetValueOrDefault("choice_source") as Dictionary<string, object?>);
        state["decision_context"] = decision;
        var deckPlayer = ReadDeckEffectSelectionPlayer(screen, run, player, decision, out var unavailable, out bool completeDeckJoin);
        bool deckEffect = deckPlayer != null;
        bool enchant = screen is NDeckEnchantSelectScreen;
        if (enchant)
        {
            SetHeadlessField(screen, typeof(NDeckEnchantSelectScreen), "_enchantment", grid.Enchantment);
            SetHeadlessField(screen, typeof(NDeckEnchantSelectScreen), "_enchantmentAmount", grid.EnchantmentAmount ?? 0);
            AttachCardSelectEnchantment(state, (NDeckEnchantSelectScreen)screen);
            deckPlayer = player;
        }
        if (unavailable != null)
            RecordInternalStateFailure(state, "deck_index", new InvalidOperationException(unavailable), "card_select");
        var chosen = new HashSet<CardModel>(grid.Selected.Select(index => grid.Cards[index]), ReferenceEqualityComparer.Instance);
        _headlessRun!.GridCards = grid.Cards;
        try
        {
            state["cards"] = BuildCardSelectCardRows(screen, chosen, deckPlayer, enchant, deckEffect,
                completeDeckJoinState: completeDeckJoin ? state : null);
            AttachPickupTransform(state, screen, MatchAncientPickup(screen, run, decision), deckPlayer, unavailable,
                grid.Selected.Select(index => grid.Cards[index]).ToList());
        }
        finally { _headlessRun.GridCards = null; }
        state["selected_count"] = chosen.Count;
        state["min_select"] = grid.Min;
        state["max_select"] = grid.Max;
        state["required_count"] = grid.Min == grid.Max ? grid.Min : null;
        state["preview_showing"] = grid.Preview;
        if (grid.Preview) state["preview_cards"] = HeadlessPreviewCards(grid);
        state["can_cancel"] = grid.Preview || grid.Cancelable;
        state["can_confirm"] = grid.Preview || HeadlessGridConfirmable(grid);
        result["card_select"] = state;
    }

    /// <summary>The grid's own confirm button: enabled only on a ranged (or manually confirmed simple) selection.</summary>
    public static bool HeadlessGridConfirmable(HeadlessGrid grid) => HeadlessGridType(grid.Method) switch
    {
        "simple_select" => grid.ManualConfirm && grid.Selected.Count >= grid.Min,
        "upgrade" => false,
        _ => grid.Min != grid.Max && grid.Selected.Count >= grid.Min
    };

    private static List<Dictionary<string, object?>> HeadlessPreviewCards(HeadlessGrid grid)
    {
        var rows = new List<Dictionary<string, object?>>();
        void Add(CardModel card, string? description = null)
        {
            var row = BuildCardInfo(card);
            if (description != null) row["description"] = description;
            row["index"] = rows.Count;
            rows.Add(row);
        }
        var type = HeadlessGridType(grid.Method);
        var cards = grid.Selected.Select(index => grid.Cards[index]).ToList();
        if (type == "upgrade")
        {
            if (grid.Max == 1) Add(cards[0]);
            foreach (var card in cards)
            {
                var preview = BuildUpgradedCardPreview(card);
                Add(preview, SafeGetCardDescription(preview));
            }
        }
        else if (type == "enchant" && grid.Max == 1)
        {
            Add(cards[0]);
            var card = cards[0].CardScope!.CloneCard(cards[0]);
            var enchantment = grid.Enchantment!.ToMutable();
            card.EnchantInternal(enchantment, grid.EnchantmentAmount ?? 1);
            card.IsEnchantmentPreview = true;
            enchantment.ModifyCard();
            HeadlessRefreshCardPreview(card); // NEnchantPreview.Init draws the clone; the original keeps its values.
            Add(card);
        }
        else
            // The transform preview also cycles through random results; those are not listed.
            foreach (var card in cards) Add(card);
        return rows;
    }

    public static string HeadlessCardName(CardModel card) => SafeGetText(() => card.Title) ?? "unknown";
    public static string HeadlessText(LocString text) => SafeGetText(() => text) ?? "option";

    /// <summary>A choose-a-card screen outside combat (pickup relics, some events).</summary>
    public static void AttachHeadlessChoose(Dictionary<string, object?> result, RunState run, object pending,
        IReadOnlyList<CardModel> cards, bool skippable)
    {
        var shown = cards.Cast<CardModel?>().ToList();
        var state = new Dictionary<string, object?> { ["screen_type"] = "choose" };
        AddCardSelectVisibilityFields(state, new CardSelectVisibility(true, null, false, null));
        state["prompt"] = "Choose a card.";
        var record = HeadlessPickupRecord(cards, run.Players[0]);
        state["decision_context"] = BuildDecisionContext("choose", shown, run, null, record);
        if (record != null)
            state["pickup_choice"] = new Dictionary<string, object?> { ["input_id"] = "pickup/" + HeadlessId(pending), ["phase"] = "ready" };
        state["cards"] = BuildChooseCardRows(shown, null);
        state["can_skip"] = skippable;
        state["preview_showing"] = false;
        state["can_confirm"] = false;
        state["can_cancel"] = skippable;
        result["card_select"] = state;
    }

    private static OpenCardSelection? HeadlessPickupRecord(IReadOnlyList<CardModel> cards, Player player)
    {
        var record = OpenCardSelections.MatchPickupChoose(cards);
        return record?.Opener is Dictionary<string, object?> opener && opener.GetValueOrDefault("kind") is "relic"
            && opener.GetValueOrDefault("method") is nameof(RelicModel.AfterObtained)
            && opener.GetValueOrDefault("model_type") is nameof(LeadPaperweight) or nameof(HeftyTablet)
            && ReferenceEquals(record.Player, player) ? record : null;
    }

    public static string HeadlessPickupId(object pending) => "pickup/" + HeadlessId(pending);

    public static void AttachHeadlessBundles(Dictionary<string, object?> result, RunState run,
        IReadOnlyList<IReadOnlyList<CardModel>> bundles, int? selected)
    {
        List<Dictionary<string, object?>> Rows(IReadOnlyList<CardModel> cards) => cards.Select((card, index) =>
        {
            var row = BuildCardInfo(card);
            row["index"] = index;
            return row;
        }).ToList();
        bool preview = selected != null;
        result["bundle_select"] = new Dictionary<string, object?>
        {
            ["screen_type"] = "bundle",
            ["prompt"] = "Choose a bundle.",
            ["screen_visible"] = true,
            ["hidden_by"] = null,
            ["reveal_on_action"] = false,
            ["selectable_indices"] = preview ? Array.Empty<int>() : Enumerable.Range(0, bundles.Count).ToArray(),
            ["selected_bundle_index"] = selected,
            ["standard_solo"] = IsHeadlessStandardSolo(run),
            ["bundles"] = bundles.Select((bundle, index) => new Dictionary<string, object?>
            {
                ["index"] = index,
                ["card_count"] = bundle.Count,
                ["cards"] = Rows(bundle)
            }).ToList(),
            ["preview_showing"] = preview,
            ["preview_cards"] = preview ? Rows(bundles[selected!.Value]) : new List<Dictionary<string, object?>>(),
            ["can_cancel"] = preview,
            ["can_confirm"] = preview,
            ["decision_context"] = BuildDecisionContext("bundle", null, run, null)
        };
    }

    // ------------------------------------------------------------------ shop

    public static Dictionary<string, object?>? HeadlessPurchaseEntry(RunState run, int index, out MerchantEntry? entry, out int cost)
    {
        entry = null;
        cost = 0;
        var entries = RunManager.Instance.MerchantSynchronizer.GetLocalInventory().AllEntries.ToList();
        if (index < 0 || index >= entries.Count)
            return Error($"Shop item index {index} out of range ({entries.Count} items)");
        if (!entries[index].IsStocked) return Error("Item is sold out");
        if (!entries[index].EnoughGold)
            return Error($"Not enough gold (need {entries[index].Cost}, have {run.Players[0].Gold})");
        entry = entries[index];
        cost = entry.Cost;
        return null;
    }

    public static Dictionary<string, object?> HeadlessPurchaseResult(Task<bool> purchase, int cost) => BuildShopPurchaseResult(purchase, cost);

    public static Dictionary<string, object?> HeadlessPotionAction(RunState run, string action, Dictionary<string, JsonElement> data) =>
        action switch
        {
            "sell_potion" => ExecuteSellPotion(run.Players[0], data),
            "use_potion" => ExecuteUsePotion(run.Players[0], data),
            "discard_potion" => ExecuteDiscardPotion(run.Players[0], data),
            _ => Error($"unsupported potion action: {action}")
        };

    public static Dictionary<string, object?> HeadlessError(string message) => Error(message);
}
