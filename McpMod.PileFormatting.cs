using System.Collections.Generic;
using System.Text;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void FormatDeckPilesMarkdown(StringBuilder sb, Dictionary<string, object?> player)
    {
        sb.AppendLine("### Deck Information");
        sb.AppendLine();

        FormatPileMarkdown(sb, player, "draw_pile", "draw_pile_count", "Draw Pile", " display order, ties hide draw order");
        if (player.GetValueOrDefault("known_draw_top_uids") is List<string> { Count: > 0 } top)
        {
            sb.AppendLine($"- Known top (next draw first): {string.Join(", ", top)}");
            sb.AppendLine();
        }
        FormatPileMarkdown(sb, player, "discard_pile", "discard_pile_count", "Discard Pile");
        FormatPileMarkdown(sb, player, "exhaust_pile", "exhaust_pile_count", "Exhaust Pile");
        if (player.GetValueOrDefault("play_pile_count") is int count && count >= 1)
            FormatPileMarkdown(sb, player, "play_pile", "play_pile_count", "Play Pile");
    }

    private static void FormatPileMarkdown(StringBuilder sb, Dictionary<string, object?> player,
        string pileKey, string countKey, string label, string suffix = "")
    {
        sb.AppendLine($"#### {label} ({player[countKey]} cards{(suffix.Length > 0 ? "," : "")}{suffix})");
        if (player.TryGetValue(pileKey, out var pileObj) && pileObj is List<Dictionary<string, object?>> pile && pile.Count > 0)
        {
            foreach (var card in pile)
            {
                string starCost = card.TryGetValue("star_cost", out var sc) && sc != null ? $" + {sc} star" : "";
                string exhaustNext = card.GetValueOrDefault("exhaust_on_next_play") is true ? " [exhaust-next]" : "";
                string shape = card.ContainsKey("type")
                    ? $" [{card["type"] ?? "null"}/{card.GetValueOrDefault("target_type") ?? "null"}]" : "";
                sb.AppendLine($"- {card["name"]} ({card["cost"]}{starCost}){exhaustNext}: {card["description"]}{shape}");
                // CanPlay at the card's current pile; location itself is not one of its reasons.
                if (card.GetValueOrDefault("can_play") is false)
                    sb.AppendLine($"  - can_play false ({card.GetValueOrDefault("unplayable_reason") ?? "no reason"})");
                AppendCardEnergyCostMarkdown(sb, card);
                AppendCardDetailsMarkdown(sb, card);
                // Combat rows print only a failed upgrade preview; ready values are in the JSON.
                AppendUpgradePreviewLine(sb, card, showReady: false);
            }
        }
        else
            sb.AppendLine("- *(empty)*");
        sb.AppendLine();
    }
}
