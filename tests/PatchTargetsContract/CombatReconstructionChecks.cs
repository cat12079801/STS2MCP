using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Monsters;
using Row = System.Collections.Generic.Dictionary<string, object?>;

internal static class CombatReconstructionChecks
{
    internal static void Run(Type mod, Action<bool, string> check, Player player)
    {
        const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        object? Call(string method, params object?[] args) => mod.GetMethod(method, Static)!.Invoke(null, args);

        var resultHook = AccessTools.DeclaredMethod(typeof(Hook), nameof(Hook.ModifyCardPlayResultLocation));
        check(Harmony.GetPatchInfo(resultHook)?.Postfixes.Any(p => p.PatchMethod.Name == "CaptureBurningPactDestination") == true,
            "the continuation observes the game's final CardLocation");
        var remove = AccessTools.DeclaredMethod(typeof(CombatState), nameof(CombatState.RemoveCreature));
        var patches = Harmony.GetPatchInfo(remove);
        check(patches?.Prefixes.Any(p => p.PatchMethod.Name == "BeforeEnemyRemoval") == true
            && patches.Postfixes.Any(p => p.PatchMethod.Name == "AfterEnemyRemoval"),
            "departures observe both sides of the shipped roster removal");

        var manager = CombatManager.Instance;
        var field = AccessTools.Field(typeof(CombatManager), "_turnState");
        var previous = field.GetValue(manager);
        try
        {
            var combat = new CombatState(runState: player.RunState);
            object Bind(CombatState state)
            {
                var turn = Activator.CreateInstance(field.FieldType, state)!;
                AccessTools.Property(field.FieldType, "IsInProgress").SetValue(turn, true);
                field.SetValue(manager, turn);
                return Call("CaptureCombatAttempt", state, true)!;
            }
            object attempt = Bind(combat);
            Call("RefreshCardUidRegistry", combat);
            var card = ModelDb.Card<BurningPact>().ToMutable();
            card.Owner = player;
            var choice = new BranchingPlayerChoiceContext(card, player.NetId, new BlockingPlayerChoiceContext());
            choice.PushModel(card);
            var task = new TaskCompletionSource();
            var selectionType = mod.Assembly.GetType("STS2_MCP.OpenCardSelection")!;
            object selection = Activator.CreateInstance(selectionType)!;
            foreach (var (name, value) in new (string, object)[]
            {
                ("Selector", "FromHand"), ("Context", choice), ("Player", player), ("HandSource", card),
                ("Attempt", attempt), ("Sequence", 7L), ("SelectionTask", task.Task)
            })
                selectionType.GetProperty(name)!.SetValue(selection, value);

            var resources = new ResourceInfo { EnergySpent = 1, EnergyValue = 2, StarsSpent = 0, StarValue = 0 };
            var play = new CardPlay { Card = card, Player = player, Target = null, ResultPile = PileType.Draw,
                Resources = resources, IsAutoPlay = false, PlayIndex = 0, PlayCount = 2 };
            Row ReadChoice()
            {
                var row = new Row();
                Call("AttachBurningPactContinuation", row, selection, play, 0);
                return row;
            }
            var missing = (Row)ReadChoice()["continuation"]!;
            check(missing["known"] is false && ((Row)missing["card_play"]!)["result_position"] == null,
                "without an observation the reader keeps the CardPlay but does not guess its position");

            var location = new CardLocation(player, PileType.Draw, CardPilePosition.Random);
            Hook.ModifyCardPlayResultLocation(combat, card, false, resources, location, out _);
            var continuation = (Row)ReadChoice()["continuation"]!;
            var snapshot = (Row)continuation["card_play"]!;
            var paid = (Row)snapshot["resources"]!;
            check(continuation["known"] is true && ((string)continuation["selection_id"]!).EndsWith("/7")
                && Equals(snapshot["uid"], Call("GetStableCardUid", card)) && Equals(snapshot["stage"], "awaiting_selection"),
                "the active selector and last started play use their live identities");
            check((string)snapshot["result_pile"]! == "Draw" && (string)snapshot["result_position"]! == "Random"
                && snapshot.Keys.Order().SequenceEqual(new[] { "uid", "stage", "play_index", "play_count", "result_pile",
                    "result_position", "result_player_id", "resources", "remaining_hooks" }.Order()),
                "only the public insertion mode is sent, with no realized index, RNG or pile contents");
            check(Equals(paid["energy_spent"], 1) && Equals(paid["energy_value"], 2)
                && Equals(paid["stars_spent"], 0) && Equals(paid["star_value"], 0),
                "observed resource payment and value include both currencies and preserve zero");
            var hooks = ((List<Row>)snapshot["remaining_hooks"]!).Select(row => row["name"]).ToArray();
            check(hooks.SequenceEqual(new[] { "AfterCardPlayed", "AfterCardPlayedLate", "BeforeCardPlayed",
                "AfterCardChangedPiles", "AfterCardChangedPilesLate", "AfterHandEmptied" }),
                "remaining wrapper hooks include the replay boundary and preserve dispatch order");
            task.SetResult();
            check(ReadChoice().Count == 0, "a completed selector has no continuation");

            Creature Enemy(uint id, int hp)
            {
                var creature = (Creature)RuntimeHelpers.GetUninitializedObject(typeof(Creature));
                AccessTools.Field(typeof(Creature), "<Monster>k__BackingField").SetValue(creature, ModelDb.Monster<Nibbit>());
                AccessTools.Field(typeof(Creature), "<Side>k__BackingField").SetValue(creature, CombatSide.Enemy);
                AccessTools.Field(typeof(Creature), "_currentHp").SetValue(creature, hp);
                creature.CombatState = combat;
                creature.CombatId = id;
                combat.AddCreature(creature);
                return creature;
            }
            List<Row> Departures(object token)
            {
                var row = new Row();
                Call("AttachDepartedCreatures", row, token);
                return (List<Row>)row["departed_creatures"]!;
            }
            var killed = Enemy(4, 0);
            var escaped = Enemy(5, 10);
            _ = Enemy(6, 0);
            var liveRemoved = Enemy(7, 10);
            check(Departures(attempt).Count == 0, "dead enemies still in the roster are not departures");
            combat.RemoveCreature(killed);
            combat.CreatureEscaped(escaped);
            combat.RemoveCreature(liveRemoved);
            var departed = Departures(attempt);
            check(departed.Count == 2 && Equals(departed[0]["combat_id"], 4u) && Equals(departed[0]["entity_id"], "NIBBIT_0")
                && Equals(departed[0]["monster_id"], "NIBBIT") && Equals(departed[0]["departure"], "killed")
                && Equals(departed[1]["combat_id"], 5u) && Equals(departed[1]["entity_id"], "NIBBIT_1")
                && Equals(departed[1]["departure"], "escaped"), "only completed deaths and escapes enter the public roster");
            check(Departures(attempt).Count == 2 && departed.All(row => row.Count == 4),
                "departure records persist across polls and expose only identity and kind");
            check(Departures(Bind(new CombatState(runState: player.RunState))).Count == 0, "next combat starts a fresh roster");
        }
        finally { field.SetValue(manager, previous); }
    }
}
