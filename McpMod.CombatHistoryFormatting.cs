using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void AppendCombatHistoryMarkdown(StringBuilder sb, Dictionary<string, object?> player)
    {
        if (player.GetValueOrDefault("combat_history") is not Dictionary<string, object?> history) return;
        var parts = new List<string>();
        var reasons = history.GetValueOrDefault("unavailable_reasons") as Dictionary<string, string>;
        foreach (var (key, value) in history)
        {
            if (key is "turn_number" or "unavailable_reasons") continue;
            if (value == null)
                parts.Add($"{key}=null ({reasons?.GetValueOrDefault(key) ?? "unavailable"})");
            else if (key == "any_manual_cards_played_this_turn" && value is bool manual)
                parts.Add($"manual card played={(manual ? "yes" : "no")}");
            else if (value is int count && count > 0)
            {
                string label = key switch
                {
                    "cards_exhausted_this_turn" => "exhausted",
                    "bound_afflictions_this_turn" => "bound afflictions",
                    "unblocked_damage_events_this_turn" => "unblocked hits (turn)",
                    "unblocked_damage_events_this_combat" => "unblocked hits (combat)",
                    "block_gains_this_turn" => "card block gains",
                    "card_plays_with_block_gains_this_turn" => "card plays with block gains",
                    "card_plays_finished_this_combat" => "finished plays (combat)",
                    _ => key
                };
                parts.Add($"{label}={count}");
            }
            else if (key == "card_resolution_events" && value is List<Dictionary<string, object?>> stream)
            {
                // The whole combat's stream is long; Markdown shows only its size (JSON has the rows).
                if (stream.Count > 0)
                    parts.Add($"resolution events={stream.Count} ({string.Join(", ", stream
                        .GroupBy(e => e.GetValueOrDefault("kind") as string ?? "?")
                        .Select(g => $"{g.Key}:{g.Count()}"))})");
            }
            else if (key == "orbs_channeled_this_combat" && value is Dictionary<string, int> orbs)
            {
                if (orbs.Count > 0)
                    parts.Add($"orbs channeled (combat)={string.Join(", ", orbs.Select(p => $"{p.Key}:{p.Value}"))}");
            }
            else if (value is List<Dictionary<string, object?>> events && events.Count > 0)
                parts.Add($"play events=[{string.Join(", ", events.Select(FormatCardPlayEvent))}]");
            else if (value is List<string> uids && uids.Count > 0)
                parts.Add($"{(key == "card_plays_finished_this_turn_card_uids" ? "this turn" : "last turn")}=[{string.Join(", ", uids)}]");
            else if (value is Dictionary<string, object?> plays && plays.GetValueOrDefault("total") is int total && total > 0)
            {
                var byType = plays["by_type"] as Dictionary<string, int>;
                string types = byType == null ? "" : string.Join(", ", byType.Where(p => p.Value > 0).Select(p => $"{p.Key}:{p.Value}"));
                parts.Add($"{(key == "card_plays_started_this_turn" ? "started" : "finished")}={total} ({types})");
            }
        }
        if (history.GetValueOrDefault("turn_number") == null)
            parts.Insert(0, $"turn=null ({reasons?.GetValueOrDefault("turn_number") ?? "unavailable"})");
        if (parts.Count == 0) return;
        string turn = history.GetValueOrDefault("turn_number") is int number ? $" (player turn {number})" : "";
        sb.AppendLine($"History{turn}: {string.Join("; ", parts)}");
        sb.AppendLine();
    }

    // "start HAVOC#10", "start auto STRIKE_IRONCLAD#2 -> NIBBIT_0", "finish auto TAUNT#20 (2/2)".
    private static string FormatCardPlayEvent(Dictionary<string, object?> e)
    {
        string text = $"{(e.GetValueOrDefault("phase") as string == "started" ? "start" : "finish")}"
            + $"{(e.GetValueOrDefault("is_auto_play") is true ? " auto" : "")} {e.GetValueOrDefault("uid")}";
        if (e.GetValueOrDefault("target") is Dictionary<string, object?> target)
            text += $" -> {target.GetValueOrDefault("entity_id") ?? $"combat_id {target.GetValueOrDefault("combat_id")}"}";
        if (e.GetValueOrDefault("play_count") is int count && count > 1 && e.GetValueOrDefault("play_index") is int index)
            text += $" ({index + 1}/{count})";
        return text;
    }
}
