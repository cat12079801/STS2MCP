using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Badges;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Dread.Dominions;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;

static class AbundanceObservationChecks
{
    private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Key = "abundance_observation_context";
    private const string JackKey = "jack_observation_context";
    private static bool _attemptMissing;
    private static bool _failStarCost;
    private static int _costReads;

    internal static void Run(Type mod, Action<bool, string> check, Player player, Player ally,
        CombatState combat, Action<bool> setSettled)
    {
        var attach = mod.GetMethod("AttachCardObservationContexts", PrivateStatic)!;
        var uid = mod.GetMethod("GetStableCardUid", PrivateStatic)!;
        mod.GetMethod("RefreshCardUidRegistry", PrivateStatic)!.Invoke(null, [combat]);
        var hand = player.PlayerCombatState!.Hand;
        var draw = player.PlayerCombatState.DrawPile;
        var definition = ModelDb.Card<Abundance>();
        var first = definition.ToMutable();
        var second = definition.ToMutable();
        combat.AddCard(first, player);
        combat.AddCard(second, player);

        var manager = RunManager.Instance;
        var originalSelectors = manager.CardSelectorStack;
        var originalNetService = manager.NetService;
        var originalNetId = LocalContext.NetId;
        var selectorProperty = typeof(RunManager).GetProperty(nameof(RunManager.CardSelectorStack))!;
        var netProperty = typeof(RunManager).GetProperty(nameof(RunManager.NetService))!;
        var overrideField = typeof(TestRngInjector).GetField("_combatCardGenerationOverride", PrivateStatic)!;
        var selectors = new CardSelectorStack(player.RunState);
        var gameService = RuntimeHelpers.GetUninitializedObject(typeof(NetSingleplayerGameService));
        selectorProperty.SetValue(manager, selectors);
        netProperty.SetValue(manager, gameService);
        LocalContext.NetId = player.NetId;

        var harmony = new Harmony("test.abundance-observation");
        harmony.Patch(mod.GetMethod("CaptureCombatAttempt", PrivateStatic)!,
            prefix: new HarmonyMethod(typeof(AbundanceObservationChecks), nameof(CaptureAttempt)));
        harmony.Patch(typeof(CardEnergyCost).GetMethod(nameof(CardEnergyCost.GetAmountToSpend))!,
            prefix: new HarmonyMethod(typeof(AbundanceObservationChecks), nameof(ReadEnergy)));
        harmony.Patch(typeof(CardModel).GetMethod(nameof(CardModel.GetStarCostWithModifiers))!,
            prefix: new HarmonyMethod(typeof(AbundanceObservationChecks), nameof(ReadStars)));
        try
        {
            hand.AddInternal(first, silent: true);
            check(!Read().ContainsKey(Key), "未強化の豊穣だけなら観測キーを省く");
            Upgrade(first);
            Upgrade(second);
            hand.RemoveInternal(first, silent: true);
            draw.AddInternal(first, silent: true);
            check(!Read().ContainsKey(Key), "手札外の豊穣+ は対象外");
            draw.RemoveInternal(first, silent: true);
            hand.AddInternal(first, silent: true);
            check(!Read("card_select").ContainsKey(Key) && !Read("map").ContainsKey(Key),
                "選択画面と戦闘外では観測キーを省く");
            setSettled(false);
            check(!Read().ContainsKey(Key), "入力待ちの条件を満たさないときは観測キーを省く");
            setSettled(true);
            Unknown("parent_uid_unavailable");
            string firstUid = (string)uid.Invoke(null, [first])!;

            var rng = player.RunState.Rng.ToSerializable().Rngs.ToArray();
            var playerRng = player.PlayerRng.ToSerializable().Rngs.ToArray();
            var playerCombat = player.PlayerCombatState;
            int energy = playerCombat.Energy;
            int stars = playerCombat.Stars;
            var history = CombatManager.Instance.History.Entries.ToArray();
            var combatCards = (ICollection)typeof(CombatState).GetField("_allCards", PrivateInstance)!.GetValue(combat)!;
            int cardCount = combatCards.Count;
            var state = Read();
            var abundance = Row(state[Key]);
            var jack = Row(state[JackKey]);
            check(abundance["known"] is true && Equals(abundance["version"], 1)
                && !((string[])abundance["unavailable_reasons"]!).Any()
                && abundance["normal_selection_path"] is true && abundance["should_skip_combat_effect"] is false
                && Equals(abundance["owner_player_id"], player.NetId.ToString())
                && abundance["attempt_id"] is string && Equals(abundance["attempt_id"], jack["attempt_id"])
                && Equals(abundance["game_assembly_sha256"], jack["game_assembly_sha256"]),
                "通常経路の観測に本人・同じ試行・監査済み DLL の識別子が付く");
            CheckCosts(abundance, firstUid, 0, 0);
            check(ReferenceEquals(abundance["combat"], jack["combat"]) && ReferenceEquals(abundance["run"], jack["run"])
                && !jack.ContainsKey("parent_costs") && !jack.ContainsKey("normal_selection_path"),
                "両札があるときは集計を共用し、何でも屋+ の項目は追加されない");
            string encoded = JsonSerializer.Serialize(abundance);
            ((List<CardModel>)draw.Cards).Reverse();
            check(encoded == JsonSerializer.Serialize(Read()[Key])
                && player.RunState.Rng.ToSerializable().Rngs.SequenceEqual(rng)
                && player.PlayerRng.ToSerializable().Rngs.SequenceEqual(playerRng)
                && CombatManager.Instance.History.Entries.SequenceEqual(history) && combatCards.Count == cardCount
                && playerCombat.Energy == energy && playerCombat.Stars == stars,
                "山札の順を変えても観測値は同一で、読取は資源・履歴・カード個体数・乱数を変えない");

            CheckModeModels();

            hand.AddInternal(second, silent: true);
            string secondUid = (string)uid.Invoke(null, [second])!;
            second.EnergyCost.SetUntilPlayed(2);
            second.SetStarCostThisTurn(3);
            var borrowed = ModelDb.Power<BorrowedTimePower>().ToMutable();
            borrowed.ApplyInternal(player.Creature, 1, silent: true);
            try
            {
                abundance = Row(Read()[Key]);
                check(firstUid != secondUid && Row(abundance["parent_costs"]).Count == 2, "複数の豊穣+ を別々の UID で返す");
                CheckCosts(abundance, firstUid, 1, 0);
                CheckCosts(abundance, secondUid, 3, 3);
                var freeSkill = ModelDb.Power<FreeSkillPower>().ToMutable();
                freeSkill.ApplyInternal(player.Creature, 1, silent: true);
                try { CheckCosts(Row(Read()[Key]), secondUid, 0, 3); }
                finally { player.Creature.RemovePowerInternal(freeSkill); }
            }
            finally { player.Creature.RemovePowerInternal(borrowed); }

            var selector = new RejectingSelector();
            using (selectors.UseSelector(player, selector)) CheckSelectionFalse("所有者の自動選択器");
            using (selectors.UseLocalSelector(selector)) CheckSelectionFalse("ローカル自動選択器");
            using (CardSelectorStack.SetTestSelector(selector)) CheckSelectionFalse("全プレイヤー用の自動選択器");
            LocalContext.NetId = ally.NetId;
            CheckSelectionFalse("非ローカル所有者");
            LocalContext.NetId = player.NetId;
            netProperty.SetValue(manager, RuntimeHelpers.GetUninitializedObject(typeof(NetReplayGameService)));
            CheckSelectionFalse("Replay");
            netProperty.SetValue(manager, gameService);
            var generationOverride = new List<CardModel> { ModelDb.Card<Stomp>() };
            TestRngInjector.SetCombatCardGenerationOverride(generationOverride);
            string overrideResult = CheckSelectionFalse("生成 override");
            check(ReferenceEquals(overrideField.GetValue(null), generationOverride) && generationOverride.Count == 1,
                "override の有無だけを出し、元のリストや中身を消費しない");
            TestRngInjector.SetCombatCardGenerationOverride([]);
            check(overrideResult == CheckSelectionFalse("空の生成 override"), "override の中身が違っても出力は同じ");
            overrideField.SetValue(null, null);

            var rawHand = (List<CardModel>)hand.Cards;
            rawHand.Add(first);
            try { Unknown("owner_or_hand_mismatch"); }
            finally { rawHand.RemoveAt(rawHand.Count - 1); }
            second.HasBeenRemovedFromState = true;
            try { Unknown("owner_or_hand_mismatch"); }
            finally { second.HasBeenRemovedFromState = false; }
            _attemptMissing = true;
            try { Unknown("combat_attempt_unavailable"); }
            finally { _attemptMissing = false; }

            var energyCost = typeof(CardModel).GetField("_energyCost", PrivateInstance)!;
            var originalCost = second.EnergyCost;
            energyCost.SetValue(second, new CardEnergyCost(second, 0, costsX: true));
            try { Unknown("x_cost_unsupported"); }
            finally { energyCost.SetValue(second, originalCost); }

            bool subscriberCalled = false;
            var subscribers = (IList)typeof(ModHelper).GetField("_combatHookSubscribers", PrivateStatic)!.GetValue(null)!;
            ModHelper.SubscribeForCombatStateHooks("test.abundance", _ => { subscriberCalled = true; return []; });
            try { UnknownBeforeCosts("external_hook_subscribers"); }
            finally { subscribers.RemoveAt(subscribers.Count - 1); }
            check(!subscriberCalled, "外部購読者がいるときはコールバックを呼ばない");

            var unaudited = ModelDb.Power<VeilpiercerPower>().ToMutable();
            unaudited.ApplyInternal(player.Creature, 1, silent: true);
            try
            {
                UnknownBeforeCosts("unaudited_cost_modifier");
                check(Row(Read()[JackKey])["known"] is true, "豊穣+ の費用を監査できなくても何でも屋+ の集計は既知");
            }
            finally { player.Creature.RemovePowerInternal(unaudited); }

            _failStarCost = true;
            try { Unknown("parent_cost_read_failed"); }
            finally { _failStarCost = false; }
            selectorProperty.SetValue(manager, null);
            try { Unknown("selection_path_read_failed"); }
            finally { selectorProperty.SetValue(manager, selectors); }

            var jackCard = hand.Cards.OfType<JackOfAllTrades>().Single();
            hand.RemoveInternal(jackCard, silent: true);
            try
            {
                state = Read();
                check(!state.ContainsKey(JackKey) && Row(state[Key])["known"] is true,
                    "豊穣+ の観測は何でも屋+ が手札になくても出る");
            }
            finally { hand.AddInternal(jackCard, silent: true); }
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
            overrideField.SetValue(null, null);
            selectorProperty.SetValue(manager, originalSelectors);
            netProperty.SetValue(manager, originalNetService);
            LocalContext.NetId = originalNetId;
            foreach (var card in new[] { first, second })
            {
                card.Pile?.RemoveInternal(card, silent: true);
                combat.RemoveCard(card);
            }
            setSettled(true);
        }

        Dictionary<string, object?> Read(string screen = "monster")
        {
            var state = new Dictionary<string, object?>();
            attach.Invoke(null, [state, player, screen]);
            return state;
        }

        void CheckCosts(Dictionary<string, object?> context, string id, int energy, int stars)
        {
            var row = Row(Row(context["parent_costs"])[id]);
            check(row.Count == 2 && Equals(row["energy_to_spend"], energy) && Equals(row["stars_to_spend"], stars),
                $"親 UID {id} の実効費用はエナジー {energy}・星 {stars}");
        }

        string CheckSelectionFalse(string condition)
        {
            var context = Row(Read()[Key]);
            check(context["known"] is true && context["normal_selection_path"] is false, $"{condition} があると通常選択経路は false");
            return JsonSerializer.Serialize(context);
        }

        void Unknown(string reason)
        {
            var context = Row(Read()[Key]);
            check(context["known"] is false && ((string[])context["unavailable_reasons"]!).SequenceEqual([reason])
                && context["combat"] == null && context["run"] == null
                && context["parent_costs"] == null && context["normal_selection_path"] == null,
                $"豊穣+ の欠測は理由 {reason} と null の観測値を返す");
        }

        void UnknownBeforeCosts(string reason)
        {
            int previousReads = _costReads;
            Unknown(reason);
            check(_costReads == previousReads, $"{reason} を検出したら費用 getter を呼ばない");
        }

        void CheckModeModels()
        {
            var modifier = ModelDb.Modifier<Flight>();
            var badge = ModelDb.Badge<DebufferModel>();
            var runModel = ModelDb.RunModel<MultiplayerScalingModel>();
            var dominion = ModelDb.Dominion<KinDominion>();
            (string Property, string Category, AbstractModel Model, object Value)[] additions =
            [
                (nameof(CombatState.Modifiers), "modifier", modifier, new ModifierModel[] { modifier }),
                (nameof(CombatState.BadgeModels), "badge", badge, new BadgeModel[] { badge }),
                (nameof(CombatState.RunModels), "run_model", runModel, new RunModel[] { runModel }),
                (nameof(CombatState.Dominion), "dominion", dominion, dominion)
            ];
            var fields = additions.Select(row => typeof(CombatState).GetField($"<{row.Property}>k__BackingField", PrivateInstance)!).ToArray();
            var originals = fields.Select(field => field.GetValue(combat)).ToArray();
            try
            {
                for (int i = 0; i < fields.Length; i++) fields[i].SetValue(combat, additions[i].Value);
                var context = Row(Read()[Key]);
                foreach (string scope in new[] { "combat", "run" })
                {
                    var rows = (List<Dictionary<string, object?>>)Row(context[scope])["models"]!;
                    check(additions.All(item => rows.Any(row => Equals(row["category"], item.Category)
                        && Equals(row["concrete_type"], item.Model.GetType().FullName)
                        && Equals(row["id"], item.Model.Id.Entry) && Equals(row["count"], 1))),
                        $"{scope} に修飾子・バッジ・ランモデル・支配の型と件数が入る");
                    check(rows.Any(row => Equals(row["id"], "SHARP")) == (scope == "run"),
                        "恒久デッキにだけあるエンチャントは run に入る");
                }
            }
            finally
            {
                for (int i = 0; i < fields.Length; i++) fields[i].SetValue(combat, originals[i]);
            }
        }
    }

    private static Dictionary<string, object?> Row(object? value) => (Dictionary<string, object?>)value!;

    private static void Upgrade(CardModel card)
    {
        card.UpgradeInternal();
        card.FinalizeUpgradeInternal();
    }

    private static bool CaptureAttempt() => !_attemptMissing;
    private static void ReadEnergy() => _costReads++;
    private static void ReadStars()
    {
        _costReads++;
        if (_failStarCost) throw new InvalidOperationException("試験用の星費用の読取失敗");
    }

    private sealed class RejectingSelector : ICardSelector
    {
        public Task<IEnumerable<CardModel>> GetSelectedCards(IEnumerable<CardModel> options, int minSelect, int maxSelect)
            => throw new InvalidOperationException("観測から自動選択器を呼び出した");

        public CardRewardSelection GetSelectedCardReward(IReadOnlyList<CardCreationResult> options, IReadOnlyList<CardRewardAlternative> alternatives)
            => throw new InvalidOperationException("観測から自動選択器を呼び出した");
    }
}
