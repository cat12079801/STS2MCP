using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void FormatCardSelectMarkdown(StringBuilder sb, Dictionary<string, object?> cardSelect)
    {
        string screenType = cardSelect.TryGetValue("screen_type", out var st) ? st?.ToString() ?? "select" : "select";
        string screenLabel = screenType switch
        {
            "transform" => "Transform",
            "upgrade" => "Upgrade",
            "enchant" => "Enchant",
            "select" => "Select",
            "simple_select" => "Select",
            _ => screenType
        };
        sb.AppendLine($"## Card Selection: {screenLabel}");

        if (cardSelect.TryGetValue("prompt", out var promptObj) && promptObj != null)
        {
            sb.AppendLine($"*{promptObj}*");
        }

        if (cardSelect.TryGetValue("enchantment_id", out var enchantmentId))
        {
            string enchantment = enchantmentId is string id ? id : "unknown";
            var amount = cardSelect.GetValueOrDefault("enchantment_amount")?.ToString() ?? "unknown";
            sb.AppendLine($"**Enchantment: {enchantment} | Amount per card: {amount}**");
            if (cardSelect.GetValueOrDefault("unavailable_reasons") is Dictionary<string, string> reasons)
                sb.AppendLine($"Enchantment fields unavailable ({string.Join(", ", reasons.Keys)})");
        }

        if (cardSelect.GetValueOrDefault("unavailable_reasons") is Dictionary<string, string> screenReasons
            && screenReasons.TryGetValue("deck_index", out string? deckReason))
            sb.AppendLine($"Deck indices unavailable ({deckReason})");

        // How many are picked out of how many the screen wants. Without this line a caller
        // on a multi-card screen cannot tell whether confirming will do anything.
        if (cardSelect.TryGetValue("selected_count", out var selCountObj) && selCountObj is int selCount)
        {
            string wanted = "";
            if (cardSelect.TryGetValue("required_count", out var reqObj) && reqObj is int req)
                wanted = $" of {req} required";
            else if (cardSelect.TryGetValue("min_select", out var minObj) && minObj is int min
                     && cardSelect.TryGetValue("max_select", out var maxObj) && maxObj is int max)
                wanted = $" ({min}-{max} accepted)";
            sb.AppendLine($"**Selected: {selCount}{wanted}**");
        }
        // The screen can be the live overlay and still be hidden (under the map, or peeking).
        if (cardSelect.TryGetValue("screen_visible", out var visibleObj) && visibleObj is false)
        {
            string hiddenBy = cardSelect.GetValueOrDefault("hidden_by")?.ToString() ?? "unknown";
            sb.AppendLine(cardSelect.GetValueOrDefault("reveal_on_action") is true
                ? hiddenBy == "map"
                    ? "**Selection screen is hidden behind the map** - `select_card` / `confirm_selection` / `cancel_selection` first close the map with its back button, as a player would."
                    : $"**Selection screen is hidden (hidden_by: {hiddenBy})** - `select_card` / `confirm_selection` / `cancel_selection` reveal it first, as a player would."
                : $"**Selection screen is hidden (hidden_by: {hiddenBy})** - the API cannot reveal it; selection actions return an error.");
        }
        sb.AppendLine();

        if (cardSelect.TryGetValue("cards", out var cardsObj) && cardsObj is List<Dictionary<string, object?>> cards)
        {
            sb.AppendLine(screenType == "choose" ? "### Cards" : $"### Cards ({cards.Count} candidates)");
            if (screenType != "choose")
                sb.AppendLine("All candidate indices are available without scrolling; re-read state when candidates change.");
            foreach (var card in cards)
            {
                string starCost = card.TryGetValue("star_cost", out var sc) && sc != null ? $" + {sc} star" : "";
                string selected = card.TryGetValue("selected", out var selObj) && selObj is true ? "[x] " : "";
                string uid = card.TryGetValue("uid", out var u) && u != null ? $" `{u}`" : "";
                string exhaustNext = card.GetValueOrDefault("exhaust_on_next_play") is true ? " [exhaust-next]" : "";
                sb.AppendLine($"- {selected}[{card["index"]}]{uid} **{card["name"]}** ({card["cost"]} energy{starCost}) [{card["type"]}] {card["rarity"]}{exhaustNext} - {card["description"]}");
                if (card.TryGetValue("deck_index", out var deckIndex))
                    sb.AppendLine(deckIndex is int index ? $"  - Deck index: {index}" : "  - Deck index unavailable (deck_index)");
                AppendUpgradePreviewLine(sb, card);
                AppendCardEnergyCostMarkdown(sb, card);
                AppendCombatInstanceMarkdown(sb, card);
            }
            sb.AppendLine();
        }
        else
        {
            sb.AppendLine("Card candidates unavailable (cards: null). Re-read state before selecting.");
            sb.AppendLine();
        }

        FormatPickupTransformMarkdown(sb, cardSelect);

        // Combat choose: who listens to what follows a pick (counts only; details in JSON).
        if (cardSelect.GetValueOrDefault("continuation_context") is Dictionary<string, object?> continuation)
        {
            if (continuation.GetValueOrDefault("known") is true
                && continuation.GetValueOrDefault("notifications") is Dictionary<string, object?> notifications)
                sb.AppendLine("Continuation listeners: " + string.Join(", ", notifications.Select(n =>
                    $"{n.Key}={((n.Value as Dictionary<string, object?>)?.GetValueOrDefault("listeners") as System.Collections.ICollection)?.Count.ToString() ?? "?"}")));
            else
                sb.AppendLine($"Continuation listeners: unknown ({string.Join("; ", continuation.GetValueOrDefault("unavailable_reasons") as List<string> ?? new List<string>())})");
            sb.AppendLine();
        }

        bool preview = cardSelect.TryGetValue("preview_showing", out var pv) && pv is true;
        bool canConfirm = cardSelect.TryGetValue("can_confirm", out var cc) && cc is true;
        bool canCancel = cardSelect.TryGetValue("can_cancel", out var cn) && cn is true;

        if (preview)
        {
            sb.AppendLine("**Preview is showing** - use `confirm_selection` to confirm or `cancel_selection` to go back.");
            if (cardSelect.TryGetValue("preview_cards", out var previewCardsObj) && previewCardsObj is List<Dictionary<string, object?>> previewCards && previewCards.Count > 0)
            {
                sb.AppendLine("### Preview Cards");
                foreach (var card in previewCards)
                {
                    string starCost = card.TryGetValue("star_cost", out var sc) && sc != null ? $" + {sc} star" : "";
                    sb.AppendLine($"- **{card["name"]}** ({card["cost"]} energy{starCost}) [{card["type"]}] {card["rarity"]} - {card["description"]}");
                }
                sb.AppendLine();
            }
        }
        else
        {
            if (screenType == "choose")
                sb.AppendLine("Choose immediately using `select_card(index)`.");
            else
                sb.AppendLine($"**Select cards** using `select_card(index)`. Can confirm: {(canConfirm ? "Yes" : "No")} | Can cancel: {(canCancel ? "Yes" : "No")}");
        }
        sb.AppendLine();
    }

    private static void FormatPickupTransformMarkdown(StringBuilder sb, Dictionary<string, object?> cardSelect)
    {
        if (cardSelect.GetValueOrDefault("pickup_transform") is not Dictionary<string, object?> transform) return;
        string order = transform["selected_indices"] is List<int> selected ? $"[{string.Join(", ", selected)}]" : "unavailable";
        sb.AppendLine($"### Transform Results: {transform["source"]} ({(transform["known"] is true ? "known" : "unavailable")})");
        sb.AppendLine($"Selection order (card indices): {order}");
        foreach (var row in transform["rows"] as List<Dictionary<string, object?>> ?? [])
        {
            string result = row["candidates"] switch
            {
                List<Dictionary<string, object?>> { Count: 1 } only =>
                    $"**{only[0]["name"]}** (level {only[0]["upgrade_level"]})"
                    + (only[0].GetValueOrDefault("enchantment_id") is string id ? $" with {id} {only[0]["enchantment_amount"]}" : ""),
                List<Dictionary<string, object?>> many => $"{many.Count} candidates",
                _ => "unavailable"
            };
            sb.AppendLine($"- Deck [{row["deck_index"]}] `{row["card_id"]}` -> {result}");
        }
        if (transform["unavailable_reasons"] is Dictionary<string, string> reasons)
            foreach (var (field, reason) in reasons) sb.AppendLine($"- {field}: unavailable ({reason})");
        sb.AppendLine();
    }
}
