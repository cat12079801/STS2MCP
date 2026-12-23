using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Orbs;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.TestSupport;
using Row = System.Collections.Generic.Dictionary<string, object?>;

// sts2#2379: 本物の CombatHistory・NightmarePower・OrbChanneledEntry を、state の行と突き合わせる。
internal static class TurnNightmareOrbChecks
{
    private static bool PlainTitle(CardModel __instance, ref string __result)
    {
        __result = __instance.Id.Entry;
        return false;
    }

    internal static void Run(Type mod, Action<bool, string> check, Player player)
    {
        const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        object? Call(string method, params object?[] args) => mod.GetMethod(method, Static)!.Invoke(null, args);

        var manager = CombatManager.Instance;
        var turnField = AccessTools.Field(typeof(CombatManager), "_turnState");
        var piles = AccessTools.Property(typeof(Player), nameof(Player.PlayerCombatState));
        var (previousTurn, previousPiles, previousCombat) = (turnField.GetValue(manager), player.PlayerCombatState, player.Creature.CombatState);
        bool previousTestMode = TestMode.IsOn;
        // SetSelectedCard は札の表示名を変数に入れる。この検査には翻訳の表が無いので、名前の取得だけを差し替える。
        var titles = new Harmony("test.nightmare_title");
        titles.Patch(AccessTools.PropertyGetter(typeof(CardModel), nameof(CardModel.Title)),
            prefix: new HarmonyMethod(typeof(TurnNightmareOrbChecks), nameof(PlainTitle)));
        try
        {
            TestMode.IsOn = true;
            manager.History.Clear();
            foreach (var type in new[] { typeof(LightningOrb), typeof(FrostOrb), typeof(NightmarePower), typeof(Voltaic), typeof(Dazed),
                typeof(Bash), typeof(StrikeIronclad) }) ModelDb.Inject(type);
            var combat = new CombatState(runState: player.RunState);
            player.Creature.CombatState = combat;
            combat.AddCreature(player.Creature);
            player.ResetCombatState();
            var turn = Activator.CreateInstance(turnField.FieldType, combat)!;
            AccessTools.Property(turnField.FieldType, "IsInProgress").SetValue(turn, true);
            turnField.SetValue(manager, turn);
            Call("RefreshCardUidRegistry", combat);
            CardModel In<T>(PileType type) where T : CardModel
            {
                var card = combat.CreateCard<T>(player);
                type.GetPile(player).AddInternal(card);
                return card;
            }

            // Every step is one of CombatManager.SwitchSides' changes; the last is an extra turn (same round).
            var history = manager.History;
            var dazed = In<Dazed>(PileType.Hand);
            void Draws() { history.CardDrawn(combat, dazed, true); history.CardDrawn(combat, dazed, false); }
            void Verify(string when)
            {
                var state = (Row)Call("BuildCombatHistoryState", player)!;
                var rows = (List<Row>)state["card_resolution_events"]!;
                var entries = history.Entries.ToList();
                bool Now(Row row) => Equals(row["turn_number"], state["turn_number"]) && Equals(row["round"], combat.RoundNumber)
                    && Equals(row["side"], combat.CurrentSide.ToString().ToLower());
                check(rows.Count == entries.Count && rows.Select(Now).SequenceEqual(entries.Select(e => e.HappenedThisTurn(combat))),
                    $"rows of this turn are the game's HappenedThisTurn: {when}");
                check(entries.Count(e => e.HappenedThisTurn(combat)) == 2, $"two draws belong to the turn: {when}");
            }
            Draws(); Verify("first turn");
            combat.CurrentSide = CombatSide.Enemy;
            Draws(); Verify("enemy side of the same round");
            combat.CurrentSide = CombatSide.Player;
            combat.RoundNumber++;
            player.PlayerCombatState!.IncrementTurnNumber();
            Draws(); Verify("next round");
            player.PlayerCombatState!.IncrementTurnNumber();
            Draws(); Verify("extra turn");

            // Voltaic's own multiplier against the counts.
            Dictionary<string, int> Orbs() => (Dictionary<string, int>)((Row)Call("BuildCombatHistoryState", player)!)["orbs_channeled_this_combat"]!;
            var voltaic = In<Voltaic>(PileType.Hand);
            decimal Channels() => ((MegaCrit.Sts2.Core.Localization.DynamicVars.CalculatedVar)voltaic.DynamicVars["CalculatedChannels"]).Calculate(null);
            check(Orbs().Count == 0 && Channels() == 0, "no orb channeled is an empty object");
            void Channel<T>() where T : OrbModel
            {
                var orb = ModelDb.Orb<T>().ToMutable();
                orb.Owner = player;
                history.OrbChanneled(combat, orb);
            }
            Channel<LightningOrb>(); Channel<FrostOrb>(); Channel<LightningOrb>();
            check(Orbs().Count == 2 && Orbs()["LIGHTNING_ORB"] == 2 && Orbs()["FROST_ORB"] == 1 && Channels() == Orbs()["LIGHTNING_ORB"],
                "LIGHTNING_ORB is Voltaic's CalculatedChannels");

            // Two Nightmares keep their own copies, unchanged by what later happens to the hand cards.
            var bash = In<Bash>(PileType.Hand);
            var strike = In<StrikeIronclad>(PileType.Hand);
            foreach (var card in new[] { bash, strike }) Call("GetStableCardUid", card); // the hand rows are built before status
            bash.BaseReplayCount = 1;
            Row Choose(CardModel card, out NightmarePower power)
            {
                power = (NightmarePower)ModelDb.Power<NightmarePower>().ToMutable();
                power.SetSelectedCard(card);
                return Status(power);
            }
            Row Status(NightmarePower power)
            {
                var row = new Row { ["id"] = power.Id.Entry };
                Call("AttachPowerInternalState", row, power, true);
                return row;
            }
            Choose(bash, out var first);
            var secondRow = (Row)Choose(strike, out _)["selected_card"]!;
            bash.BaseReplayCount = 3;
            var status = Status(first);
            var chosen = (Row)status["selected_card"]!;
            var copy = (Row)chosen["copy"]!;
            check(status["selected_card_readable"] is true && Equals(chosen["uid"], Call("GetStableCardUid", bash))
                && Equals(secondRow["uid"], Call("GetStableCardUid", strike)) && Equals(chosen["card_id"], "BASH"), "each Nightmare names its hand card");
            check(Equals(copy["id"], "BASH") && Equals(copy["base_replay_count"], 1) && Equals(copy["type"], "Attack")
                && ((Dictionary<string, string>)copy["unavailable_reasons"]!).Count == 0, "the copy keeps the values at the time of the choice");
            check(Equals(((Row)copy["internal_state"]!)["clone_of_uid"], chosen["uid"]), "the copy's allowlisted state is attached");
            var empty = Status((NightmarePower)ModelDb.Power<NightmarePower>().ToMutable());
            check(empty["selected_card"] == null && empty["selected_card_readable"] is true, "before SetSelectedCard the null is readable");
        }
        finally
        {
            titles.UnpatchAll("test.nightmare_title");
            manager.History.Clear();
            TestMode.IsOn = previousTestMode;
            turnField.SetValue(manager, previousTurn);
            piles.SetValue(player, previousPiles);
            player.Creature.CombatState = previousCombat;
        }
    }
}
