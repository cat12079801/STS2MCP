using System.Text.Json;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace STS2_MCP;

public static partial class McpMod
{
    // sts2#2379: every card_resolution_events row says in which turn it was recorded.
    private static void CheckResolutionTurns()
    {
        const string key = "card_resolution_events";
        var combat = new CombatState();
        var owner = new Player { NetId = 7, Creature = new Creature { CombatState = combat } };
        var history = new CombatHistory();
        CombatManager.Instance.Value = history;
        AutoPlayReservations.Reset();
        var card = new CardModel(CardType.Status) { Id = new("DAZED") };
        void Draw(bool fromHandDraw, int turn, int round, CombatSide side)
        {
            var entry = new CardDrawnEntry(card, fromHandDraw, owner.Creature);
            entry.Recorded(round, side, (3, 99), (7, turn));
            history.Items.Add(entry);
        }

        BeginStateWarnings();
        RefreshCardUidRegistry(combat);
        Draw(true, 1, 1, CombatSide.Player);
        Draw(false, 1, 1, CombatSide.Player);
        Draw(false, 1, 1, CombatSide.Enemy);
        var before = Stream(BuildCombatHistoryState(owner));
        Draw(true, 2, 2, CombatSide.Player);
        Draw(false, 3, 2, CombatSide.Player); // an extra turn: the same round, the next turn number
        var state = BuildCombatHistoryState(owner);
        var rows = Stream(state);
        static string Turn(Dictionary<string, object?> e) => $"{e["turn_number"]}/{e["round"]}/{e["side"]}";
        Check(rows.Select(Turn).SequenceEqual(new[] { "1/1/player", "1/1/player", "1/1/enemy", "2/2/player", "3/2/player" }),
            "行の手番は entry が持つ所有者の TurnNumber・round・側（追加の手番は同じ round で TurnNumber が違う）");
        Check(rows.Take(before.Count).Select(Turn).SequenceEqual(before.Select(Turn)), "手番が進んでも前の行の手番は変わらない");
        Check(Reasons(state).Count == 0 && _stateWarnings.Count == 0, "警告なし");
        using (var json = JsonDocument.Parse(JsonSerializer.Serialize(state, WireOptions)))
        {
            var row = json.RootElement.GetProperty(key)[2];
            Check(row.GetProperty("turn_number").GetInt32() == 1 && row.GetProperty("round").GetInt32() == 1
                && row.GetProperty("side").GetString() == "enemy", "wire の手番");
        }

        var unknown = new CardDrawnEntry(card, false, owner.Creature);
        unknown.Recorded(2, CombatSide.Player, (3, 99));
        history.Items.Add(unknown);
        var failed = BuildCombatHistoryState(owner);
        Check(failed[key] == null && Reasons(failed)[key].Contains("turn number"), "所有者の手番が無い entry は推測せず配列全体を null にする");
        history.Items.Clear();
        BeginStateWarnings();
    }

    // sts2#2379: Voltaic counts the owner's OrbChanneledEntry of the whole combat.
    private static void CheckOrbsChanneled()
    {
        const string key = "orbs_channeled_this_combat";
        var combat = new CombatState();
        var owner = new Player { NetId = 1, Creature = new Creature { CombatState = combat } };
        var other = new Player { NetId = 2, Creature = new Creature { CombatState = combat } };
        var history = new CombatHistory();
        CombatManager.Instance.Value = history;
        static Dictionary<string, int> Orbs(Dictionary<string, object?> state) => (Dictionary<string, int>)state[key]!;

        BeginStateWarnings();
        var empty = BuildCombatHistoryState(owner);
        Check(Orbs(empty).Count == 0 && !Reasons(empty).ContainsKey(key) && !Markdown(empty).Contains("orbs channeled"),
            "オーブを作っていなければ既知の空");
        foreach (var (id, player) in new[] { ("LIGHTNING_ORB", owner), ("FROST_ORB", owner), ("LIGHTNING_ORB", other), ("LIGHTNING_ORB", owner) })
            history.Items.Add(new OrbChanneledEntry(new OrbModel(id), player));
        history.Items.Add(new CardExhaustedEntry { Actor = owner.Creature });
        var state = BuildCombatHistoryState(owner);
        Check(Orbs(state).Select(p => $"{p.Key}={p.Value}").SequenceEqual(new[] { "FROST_ORB=1", "LIGHTNING_ORB=2" }),
            "手番の条件なしに所有者の分だけを種類ごとに数え、種類の名前順に並べる");
        using (var json = JsonDocument.Parse(JsonSerializer.Serialize(state, WireOptions)))
            Check(json.RootElement.GetProperty(key).GetProperty("LIGHTNING_ORB").GetInt32() == 2, "wire の数");
        Check(Markdown(state).Contains("orbs channeled (combat)=FROST_ORB:1, LIGHTNING_ORB:2"), "Markdown の種類ごとの数");
        history.ThrowEntries = true;
        var failed = BuildCombatHistoryState(owner);
        Check(failed[key] == null && Reasons(failed).ContainsKey(key), "読めなければ空でなく null と理由");
        history.ThrowEntries = false;
        history.Items.Clear();
        Check(Orbs(BuildCombatHistoryState(owner)).Count == 0 && Orbs(state).Count == 2, "次の戦闘で空に戻り、前の snapshot は独立");
        BeginStateWarnings();
    }
}
