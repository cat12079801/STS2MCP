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
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;

static class DiscoveryObservationChecks
{
    private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Key = "discovery_observation_context";
    private static bool _failStarCost;
    private static int _energyReads;

    internal static void Run(Type mod, Action<bool, string> check, Player player, Player ally,
        CombatState combat, Action<bool> setSettled)
    {
        var attach = mod.GetMethod("AttachCardObservationContexts", PrivateStatic)!;
        var uid = mod.GetMethod("GetStableCardUid", PrivateStatic)!;
        var playerCombat = player.PlayerCombatState!;
        var hand = playerCombat.Hand;
        var definition = ModelDb.Card<Discovery>();
        var first = definition.ToMutable();
        var upgraded = (Discovery)definition.ToMutable();
        upgraded.UpgradeInternal();
        upgraded.FinalizeUpgradeInternal();
        var preview = definition.ToMutable();
        preview.UpgradePreviewType = CardUpgradePreviewType.Combat;
        var battle = CombatManager.Instance;
        mod.GetMethod("RefreshCardUidRegistry", PrivateStatic)!.Invoke(null, [combat]);
        foreach (var card in new[] { first, upgraded, preview }) combat.AddCard(card, player);

        var run = RunManager.Instance;
        var originalSelectors = run.CardSelectorStack;
        var originalService = run.NetService;
        var originalLocalId = LocalContext.NetId;
        var selectorProperty = typeof(RunManager).GetProperty(nameof(RunManager.CardSelectorStack))!;
        var netProperty = typeof(RunManager).GetProperty(nameof(RunManager.NetService))!;
        var selectors = new CardSelectorStack(player.RunState);
        var stacks = (List<Stack<ICardSelector>>)typeof(CardSelectorStack).GetField("_selectorStacks", PrivateInstance)!
            .GetValue(selectors)!;
        var service = RuntimeHelpers.GetUninitializedObject(typeof(NetSingleplayerGameService));
        var overrideField = typeof(TestRngInjector).GetField("_combatCardGenerationOverride", PrivateStatic)!;
        var originalOverride = overrideField.GetValue(null);
        var mockField = typeof(Discovery).GetField("_mockSelectedCard", PrivateInstance)!;
        selectorProperty.SetValue(run, selectors);
        netProperty.SetValue(run, service);
        LocalContext.NetId = player.NetId;

        var harmony = new Harmony("test.discovery-observation");
        harmony.Patch(typeof(CardEnergyCost).GetMethod(nameof(CardEnergyCost.GetAmountToSpend))!,
            prefix: new HarmonyMethod(typeof(DiscoveryObservationChecks), nameof(ReadEnergy)));
        harmony.Patch(typeof(CardModel).GetMethod(nameof(CardModel.GetStarCostWithModifiers))!,
            prefix: new HarmonyMethod(typeof(DiscoveryObservationChecks), nameof(ReadStars)));
        try
        {
            hand.AddInternal(preview, silent: true);
            check(!Read().ContainsKey(Key), "手札に発見のプレビューだけがあっても観測は省略する");
            hand.RemoveInternal(preview, silent: true);
            var rawHand = (List<CardModel>)hand.Cards;
            rawHand.Add(definition);
            try { check(!Read().ContainsKey(Key), "手札に不変の定義だけがあっても観測は省略する"); }
            finally { rawHand.RemoveAt(rawHand.Count - 1); }
            playerCombat.DrawPile.AddInternal(first, silent: true);
            check(!Read().ContainsKey(Key), "手札外の発見は対象外");
            playerCombat.DrawPile.RemoveInternal(first, silent: true);
            hand.AddInternal(first, silent: true);
            hand.AddInternal(upgraded, silent: true);
            check(!Read("card_select").ContainsKey(Key) && !Read("hand_select").ContainsKey(Key),
                "選択画面に発見の使用前の観測を出さない");
            setSettled(false);
            check(!Read().ContainsKey(Key), "安定入力でなければ観測を省略する");
            setSettled(true);
            string firstUid = (string)uid.Invoke(null, [first])!;
            int previousReads = _energyReads;
            Unknown("parent_uid_unavailable");
            check(previousReads == _energyReads, "別の親の UID が未登録なら費用の getter を呼ぶ前に止まる");
            string upgradedUid = (string)uid.Invoke(null, [upgraded])!;
            check(firstUid != upgradedUid && first.Id == upgraded.Id, "同じモデルの基本版と強化版に異なる実 UID がある");

            CheckParent(Row(Read()[Key]), upgradedUid, 1, 0, normal: true);
            upgraded.SetToFreeThisTurn();
            var state = Read();
            var context = Row(state[Key]);
            var jack = Row(state["jack_observation_context"]);
            check(context["known"] is true && Equals(context["version"], 1)
                && ((string[])context["unavailable_reasons"]!).Length == 0
                && context["should_skip_combat_effect"] is false && Equals(context["owner_player_id"], player.NetId.ToString())
                && context["attempt_id"] is string && Equals(context["attempt_id"], jack["attempt_id"])
                && Equals(context["game_assembly_sha256"], jack["game_assembly_sha256"])
                && ReferenceEquals(context["combat"], jack["combat"]) && ReferenceEquals(context["run"], jack["run"]),
                "発見と何でも屋+ が試行・DLL・同じ読取内の通知元の集計を共有する");
            check(Row(context["parents"]).Count == 2, "2 枚の実手札の発見を UID ごとに返す");
            CheckParent(context, firstUid, 1, 0, normal: true);
            CheckParent(context, upgradedUid, 0, 0, normal: true);
            var listeners = (List<Dictionary<string, object?>>)Row(context["combat"])["models"]!;
            check(listeners.Any(row => Equals(row["category"], "card") && Equals(row["id"], first.Id.Entry)
                && Equals(row["concrete_type"], typeof(Discovery).FullName) && Equals(row["count"], 2)),
                "通知元には同型の発見が 2 件入る");

            var sloth = ModelDb.Power<SlothPower>().ToMutable();
            sloth.ApplyInternal(player.Creature, 3, silent: true);
            var playedCount = typeof(SlothPower).GetField("_cardsPlayedThisTurn", PrivateInstance)!;
            playedCount.SetValue(sloth, 2);
            try
            {
                var forcedCard = ModelDb.Card<Stomp>();
                upgraded.MockSelectedCard(forcedCard);
                stacks.Clear();
                context = Row(Read()[Key]);
                CheckParent(context, firstUid, 1, 0, normal: true);
                CheckParent(context, upgradedUid, 0, 0, normal: false);
                string encoded = JsonSerializer.Serialize(context);
                var runRng = player.RunState.Rng.ToSerializable().Rngs.ToArray();
                var playerRng = player.PlayerRng.ToSerializable().Rngs.ToArray();
                var history = battle.History.Entries.ToArray();
                var handOrder = hand.Cards.ToArray();
                var energyModifiers = (IList)typeof(CardEnergyCost).GetField("_localModifiers", PrivateInstance)!
                    .GetValue(upgraded.EnergyCost)!;
                var starModifiers = (IList)typeof(CardModel).GetField("_temporaryStarCosts", PrivateInstance)!
                    .GetValue(upgraded)!;
                var savedEnergyModifiers = energyModifiers.Cast<object>().ToArray();
                var savedStarModifiers = starModifiers.Cast<object>().ToArray();
                int energy = playerCombat.Energy;
                int stars = playerCombat.Stars;
                check(encoded == JsonSerializer.Serialize(Read()[Key]) && encoded == JsonSerializer.Serialize(Read()[Key])
                    && player.RunState.Rng.ToSerializable().Rngs.SequenceEqual(runRng)
                    && player.PlayerRng.ToSerializable().Rngs.SequenceEqual(playerRng)
                    && battle.History.Entries.SequenceEqual(history) && Equals(playedCount.GetValue(sloth), 2)
                    && hand.Cards.SequenceEqual(handOrder) && ReferenceEquals(mockField.GetValue(upgraded), forcedCard)
                    && mockField.GetValue(first) == null && stacks.Count == 0
                    && energyModifiers.Cast<object>().SequenceEqual(savedEnergyModifiers)
                    && starModifiers.Cast<object>().SequenceEqual(savedStarModifiers)
                    && playerCombat.Energy == energy && playerCombat.Stars == stars,
                    "連続読取で RNG・選択・修正列・使用回数・資源を変えず、selector スロットを作らない");

                var forced = new List<CardModel> { forcedCard };
                TestRngInjector.SetCombatCardGenerationOverride(forced);
                CheckBothFalse("生成 override");
                check(ReferenceEquals(overrideField.GetValue(null), forced) && forced.SequenceEqual([forcedCard]),
                    "生成 override のリストと中身は保持される");
                TestRngInjector.SetCombatCardGenerationOverride([]);
                CheckBothFalse("空の生成 override");
                overrideField.SetValue(null, null);

                var selector = new RejectingSelector();
                using (CardSelectorStack.SetTestSelector(selector))
                {
                    CheckBothFalse("test selector");
                    check(stacks.Count == 0, "test selector の確認でもスロットを作らない");
                }
                using (selectors.UseSelector(player, selector)) CheckBothFalse("プレイヤー selector");
                using (selectors.UseSelector(ally, selector))
                    CheckParent(Row(Read()[Key]), firstUid, 1, 0, normal: true);
                using (selectors.UseLocalSelector(selector)) CheckBothFalse("local selector");
                LocalContext.NetId = ally.NetId;
                CheckBothFalse("非ローカル所有者");
                LocalContext.NetId = player.NetId;
                netProperty.SetValue(run, RuntimeHelpers.GetUninitializedObject(typeof(NetReplayGameService)));
                CheckBothFalse("Replay");
                netProperty.SetValue(run, service);

                var subscribers = (IList)typeof(ModHelper).GetField("_combatHookSubscribers", PrivateStatic)!.GetValue(null)!;
                bool invoked = false;
                ModHelper.SubscribeForCombatStateHooks("test.discovery", _ => { invoked = true; return []; });
                try { Unknown("external_hook_subscribers"); }
                finally { subscribers.RemoveAt(subscribers.Count - 1); }
                check(!invoked, "外部購読者は列挙前に拒否し、呼び出さない");

                var unaudited = ModelDb.Power<VeilpiercerPower>().ToMutable();
                unaudited.ApplyInternal(player.Creature, 1, silent: true);
                try { Unknown("unaudited_cost_modifier"); }
                finally { player.Creature.RemovePowerInternal(unaudited); }

                _failStarCost = true;
                try { Unknown("parent_cost_read_failed"); }
                finally { _failStarCost = false; }
                selectorProperty.SetValue(run, null);
                try { Unknown("selection_path_read_failed"); }
                finally { selectorProperty.SetValue(run, selectors); }
            }
            finally { player.Creature.RemovePowerInternal(sloth); }
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
            overrideField.SetValue(null, originalOverride);
            selectorProperty.SetValue(run, originalSelectors);
            netProperty.SetValue(run, originalService);
            LocalContext.NetId = originalLocalId;
            foreach (var card in new[] { first, upgraded, preview })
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

        void CheckParent(Dictionary<string, object?> context, string id, int energy, int stars, bool normal)
        {
            var parent = Row(Row(context["parents"])[id]);
            check(context["known"] is true && parent.Count == 3 && Equals(parent["energy_to_spend"], energy)
                && Equals(parent["stars_to_spend"], stars) && Equals(parent["normal_selection_path"], normal),
                $"親 {id} の費用は {energy}/{stars}、通常経路は {normal}");
        }

        void CheckBothFalse(string condition)
        {
            var context = Row(Read()[Key]);
            var parents = Row(context["parents"]);
            check(context["known"] is true && parents.Count == 2
                && parents.Values.All(parent => Row(parent)["normal_selection_path"] is false),
                $"{condition} があれば各親の通常経路は false");
        }

        void Unknown(string reason)
        {
            var context = Row(Read()[Key]);
            check(context["known"] is false && ((string[])context["unavailable_reasons"]!).SequenceEqual([reason])
                && context["combat"] == null && context["run"] == null && context["parents"] == null,
                $"欠測 {reason} では部分的に読めた費用や通常経路を返さない");
        }
    }

    private static Dictionary<string, object?> Row(object? value) => (Dictionary<string, object?>)value!;
    private static void ReadEnergy() => _energyReads++;
    private static void ReadStars()
    {
        if (_failStarCost) throw new InvalidOperationException("試験用の星費用の読取失敗");
    }

    private sealed class RejectingSelector : ICardSelector
    {
        public Task<IEnumerable<CardModel>> GetSelectedCards(IEnumerable<CardModel> options, int minSelect, int maxSelect)
            => throw new InvalidOperationException("観測から自動選択器を実行した");

        public CardRewardSelection GetSelectedCardReward(IReadOnlyList<CardCreationResult> options,
            IReadOnlyList<CardRewardAlternative> alternatives)
            => throw new InvalidOperationException("観測から自動選択器を実行した");
    }
}
