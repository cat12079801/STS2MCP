using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Audio.Debug;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.TestSupport;
using Row = System.Collections.Generic.Dictionary<string, object?>;

// 本物の CardPile・CardPileCmd を MOD のパッチの下で動かし、known_draw_top_uids に出る札と消える場面を確かめる。
internal static class KnownDrawTopChecks
{
    private static bool NoAudio(ref NDebugAudioManager? __result)
    {
        __result = null;
        return false;
    }

    internal static void Run(Type mod, Action<bool, string> check, Player player)
    {
        const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        object? Call(string method, params object?[] args) => mod.GetMethod(method, Static)!.Invoke(null, args);

        var manager = CombatManager.Instance;
        var turnField = AccessTools.Field(typeof(CombatManager), "_turnState");
        var combatStateProperty = AccessTools.Property(typeof(Player), nameof(Player.PlayerCombatState));
        var previousTurn = turnField.GetValue(manager);
        var previousPiles = player.PlayerCombatState;
        var previousCombat = player.Creature.CombatState;
        bool previousTestMode = TestMode.IsOn;
        // ドローの効果音は Godot の本体を呼ぶ（この検査だけの差し替え）。
        var silent = new Harmony("test.known_draw_top");
        silent.Patch(AccessTools.PropertyGetter(typeof(NDebugAudioManager), nameof(NDebugAudioManager.Instance)),
            prefix: new HarmonyMethod(typeof(KnownDrawTopChecks), nameof(NoAudio)));
        try
        {
            TestMode.IsOn = true;
            CombatState combat = null!;
            void Fresh()
            {
                combat = new CombatState(runState: player.RunState);
                player.Creature.CombatState = combat;
                combat.AddCreature(player.Creature);
                // 生きた敵がいないと CombatManager.IsEnding になり、CardPileCmd.Add が何もしない。
                var enemy = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
                var monster = ModelDb.Monster<Nibbit>().ToMutable();
                monster.Creature = enemy;
                AccessTools.Field(typeof(Creature), "<Monster>k__BackingField").SetValue(enemy, monster);
                AccessTools.Field(typeof(Creature), "<Side>k__BackingField").SetValue(enemy, CombatSide.Enemy);
                AccessTools.Field(typeof(Creature), "_currentHp").SetValue(enemy, 10);
                AccessTools.Field(typeof(Creature), "_powers").SetValue(enemy, new List<PowerModel>());
                enemy.CombatState = combat;
                enemy.CombatId = 4;
                combat.AddCreature(enemy);
                player.ResetCombatState();
                var turn = Activator.CreateInstance(turnField.FieldType, combat)!;
                AccessTools.Property(turnField.FieldType, "IsInProgress").SetValue(turn, true);
                turnField.SetValue(manager, turn);
            }
            CardPile Pile(PileType type) => type.GetPile(player);
            CardModel In<T>(PileType type) where T : CardModel
            {
                var card = combat.CreateCard<T>(player);
                Pile(type).AddInternal(card);
                return card;
            }
            void Move(CardModel card, PileType to, CardPilePosition position = CardPilePosition.Bottom)
                => check(CardPileCmd.Add(card, to, position).GetAwaiter().GetResult().success, $"{card.Id.Entry} moves to {to}");
            IEnumerable<CardModel> Draw(int count = 1)
                => CardPileCmd.Draw(new BlockingPlayerChoiceContext(), count, player).GetAwaiter().GetResult();
            List<string> Known() => (List<string>)Call("BuildKnownDrawTopUids", Pile(PileType.Draw))!;
            void Expect(string message, params CardModel[] cards)
            {
                var known = Known();
                check(known.SequenceEqual(cards.Select(card => (string)Call("GetStableCardUid", card)!)),
                    $"known draw top: {message} (got [{string.Join(", ", known)}])");
                check(cards.SequenceEqual(Pile(PileType.Draw).Cards.Take(cards.Length)), $"known draw top matches the pile: {message}");
            }
            // 山札に 4 種、手札・捨て札・プレイ中に 1 枚ずつ。
            (CardModel Strike, CardModel Defend, CardModel Slam, CardModel Pact, CardModel Hand, CardModel Discard, CardModel Play) Setup()
            {
                Fresh();
                return (In<StrikeIronclad>(PileType.Draw), In<DefendIronclad>(PileType.Draw), In<BodySlam>(PileType.Draw),
                    In<BurningPact>(PileType.Draw), In<Stomp>(PileType.Hand), In<Bully>(PileType.Discard), In<RocketPunch>(PileType.Play));
            }

            var c = Setup();
            Expect("combat setup publishes no order");
            Move(c.Discard, PileType.Draw, CardPilePosition.Top);
            Expect("a card put back from the discard pile", c.Discard);
            Move(c.Hand, PileType.Draw, CardPilePosition.Top);
            Move(c.Play, PileType.Draw, CardPilePosition.Top);
            Expect("the last card put on top is first", c.Play, c.Hand, c.Discard);
            check(Draw().Single() == c.Play, "the first uid is the next draw");
            Expect("drawing removes the first card", c.Hand, c.Discard);
            Move(c.Strike, PileType.Hand);
            Expect("taking a distinguishable unknown card keeps the known top", c.Hand, c.Discard);
            Move(c.Hand, PileType.Exhaust);
            Expect("exhausting a distinguishable known card keeps the rest", c.Discard);
            Move(c.Play, PileType.Draw);
            Expect("adding to the bottom keeps the known top", c.Discard);
            Move(c.Strike, PileType.Draw, CardPilePosition.Random);
            Expect("a random insertion forgets the order");
            Move(c.Hand, PileType.Draw, CardPilePosition.Top);
            Expect("tracking restarts after it was forgotten", c.Hand);

            c = Setup();
            Move(c.Discard, PileType.Draw, CardPilePosition.Top);
            Move(c.Slam, PileType.Draw, CardPilePosition.Top);
            Expect("Draw to Draw (KiChant) is never published");

            c = Setup();
            Move(c.Discard, PileType.Draw, CardPilePosition.Top);
            CardPileCmd.Add(combat.CreateCard<Stomp>(player), PileType.Draw, CardPilePosition.Top).GetAwaiter().GetResult();
            Expect("a generated card on top is not the player's placement and hides what is below");

            c = Setup();
            CardPileCmd.Add(new[] { c.Hand, c.Discard }, PileType.Draw, CardPilePosition.Top).GetAwaiter().GetResult();
            Expect("several cards at once are not published");

            foreach (var (name, act) in new (string, Action<CardPile, CardModel>)[]
            {
                ("MoveToTopInternal (innate)", (pile, card) => pile.MoveToTopInternal(card)),
                ("MoveToBottomInternal", (pile, card) => pile.MoveToBottomInternal(card)),
                ("RandomizeOrderInternal", (pile, _) => pile.RandomizeOrderInternal(player, player.RunState.Rng.Shuffle, combat)),
                ("an indexed insertion (CardCmd.Transform)", (pile, _) => pile.AddInternal(combat.CreateCard<Stomp>(player), 2))
            })
            {
                c = Setup();
                Move(c.Discard, PileType.Draw, CardPilePosition.Top);
                act(Pile(PileType.Draw), c.Pact);
                Expect($"{name} forgets the order");
            }

            c = Setup();
            Move(c.Hand, PileType.Draw, CardPilePosition.Top);
            CardPileCmd.Add(Pile(PileType.Draw).Cards.Concat(Pile(PileType.Discard).Cards).Reverse().ToList(), PileType.Draw)
                .GetAwaiter().GetResult();
            Expect("re-adding the whole pile (CardPileCmd.Shuffle) forgets the order");

            // 同じ見た目の札: 抜けた・変わったのがどちらかは人間に分からない。
            CardModel PlaceTwin()
            {
                c = Setup();
                var twin = In<StrikeIronclad>(PileType.Hand);
                Move(c.Discard, PileType.Draw, CardPilePosition.Top);
                Move(twin, PileType.Draw, CardPilePosition.Top);
                Move(c.Hand, PileType.Draw, CardPilePosition.Top);
                Expect("a known card may have an identical card below", c.Hand, twin, c.Discard);
                return twin;
            }
            PlaceTwin();
            Move(c.Strike, PileType.Hand);
            Expect("taking the unknown twin does not reveal which one left", c.Hand);
            Move(PlaceTwin(), PileType.Hand);
            Expect("taking the known twin gives the same answer", c.Hand);
            PlaceTwin().BaseReplayCount++;
            Expect("a visible change of the known twin does not reveal which one changed", c.Hand);
            PlaceTwin();
            c.Strike.BaseReplayCount++;
            Expect("a visible change of the unknown twin gives the same answer", c.Hand);
            PlaceTwin();
            c.Strike.BaseReplayCount++;
            Draw();
            Expect("a change is noticed before the next pile operation");
            PlaceTwin();
            check(Draw(2).Last().Id.Entry == "STRIKE_IRONCLAD", "the second draw is the known twin");
            Expect("a draw always takes the first card, so the rest stays known", c.Discard);
            var top = PlaceTwin();
            Draw();
            Move(top, PileType.Play);
            Expect("the known twin leaving the top without a draw hides the rest");
            Move(c.Hand, PileType.Draw, CardPilePosition.Top);
            Expect("the hidden rest does not come back", c.Hand);

            // 追っていない経路で実際の順と食い違ったとき、前の戦闘の札、先読み中。
            c = Setup();
            Move(c.Hand, PileType.Draw, CardPilePosition.Top);
            var cards = (List<CardModel>)AccessTools.Field(typeof(CardPile), "_cards").GetValue(Pile(PileType.Draw))!;
            cards.Reverse();
            check(Known().Count == 0, "an untracked reorder is not published");
            cards.Reverse();
            check(Known().Count == 0, "a mismatch is forgotten for good");
            Move(c.Discard, PileType.Draw, CardPilePosition.Top);
            Fresh();
            check(Known().Count == 0, "a new combat starts without known cards");

            c = Setup();
            Move(c.Discard, PileType.Draw, CardPilePosition.Top);
            void Speculate(bool on)
            {
                foreach (string name in new[] { "_headlessCombat", "HeadlessSpeculating" })
                    mod.GetProperty(name, Static)!.SetValue(null, on);
            }
            Speculate(true);
            try
            {
                Pile(PileType.Draw).RemoveInternal(c.Discard);
                Pile(PileType.Draw).AddInternal(c.Discard, 0);
            }
            finally { Speculate(false); }
            Expect("headless speculation does not touch the live record", c.Discard);

            var installed = mod.GetField("_knownDrawTopTracking", Static)!;
            installed.SetValue(null, false);
            try
            {
                var row = new Row();
                Call("ReadInternalStateValue", row, "known_draw_top_uids", (Func<object?>)(() => Known()), "player");
                check(row["known_draw_top_uids"] == null
                    && ((Dictionary<string, string>)row["unavailable_reasons"]!).ContainsKey("known_draw_top_uids"),
                    "without the patches the field is null with a reason, not an empty list");
            }
            finally { installed.SetValue(null, true); }

            // 恒久札の行の、本文に出る札ごとの値。
            var science = (MadScience)ModelDb.Card<MadScience>().ToMutable();
            science.TinkerTimeType = CardType.Skill;
            science.TinkerTimeRider = Enum.GetValues<TinkerTime.RiderEffect>().Last();
            var guilty = (Guilty)ModelDb.Card<Guilty>().ToMutable();
            guilty.CombatsSeen = 2;
            var stolen = (Row)Call("BuildStolenDeckCard", science)!;
            check(Equals(stolen["type"], "Skill") && Equals(stolen["tinker_time_rider"], science.TinkerTimeRider.ToString()),
                "a stolen Mad Science keeps the chosen type and rider");
            var guiltyRow = (Row)Call("BuildStolenDeckCard", guilty)!;
            check(((Row)guiltyRow["dynamic_vars"]!).Count == 1 && Equals(((Row)guiltyRow["dynamic_vars"]!)["Combats"], 3m),
                "Guilty publishes the combats left on its text");
            var plain = (Row)Call("BuildStolenDeckCard", ModelDb.Card<StrikeIronclad>().ToMutable())!;
            check(!plain.ContainsKey("type") && !plain.ContainsKey("tinker_time_rider") && !plain.ContainsKey("dynamic_vars"),
                "other cards keep their row");
        }
        finally
        {
            silent.UnpatchAll("test.known_draw_top");
            TestMode.IsOn = previousTestMode;
            turnField.SetValue(manager, previousTurn);
            combatStateProperty.SetValue(player, previousPiles);
            player.Creature.CombatState = previousCombat;
        }
    }
}
