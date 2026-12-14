using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Relics;

namespace STS2_MCP;

public static partial class McpMod
{
    private sealed record ShopPickupRelic(Dictionary<string, object?> Item, RelicModel Relic);

    private static bool IsShopPickupRelic(RelicModel relic) => relic is DollysMirror or Kifuda or RoyalStamp or PunchDagger;

    private static void AttachShopPickupDeck(Dictionary<string, object?> shop, List<ShopPickupRelic>? stocked,
        Player? player, Dictionary<string, object?>? playerState)
    {
        if (stocked == null && player?.Relics.Any(IsShopPickupRelic) != true)
            return;

        if (stocked != null)
        {
            foreach (var (item, relic) in stocked)
            {
                if (relic is DollysMirror) continue; // The published card type is enough for the mirror.

                EnchantmentModel? enchantment = null;
                item["deck_targets"] = ReadShopPickupDeckRows(player, playerState,
                    $"shop.items[{item["index"]}].deck_targets", "can_enchant", card =>
                    {
                        // The same canonical rules as the relic's AfterObtained, with no selection or RNG.
                        enchantment ??= relic switch
                        {
                            Kifuda => ModelDb.Enchantment<Adroit>(),
                            RoyalStamp => ModelDb.Enchantment<RoyallyApproved>(),
                            PunchDagger => ModelDb.Enchantment<Momentum>(),
                            _ => throw new InvalidOperationException("Relic has no pickup enchantment.")
                        };
                        return enchantment.CanEnchant(card);
                    });
            }
        }

        shop["pickup_deck"] = ReadShopPickupDeckRows(player, playerState, "shop.pickup_deck", "enchantment", card =>
            card.Enchantment is { } enchantment
                ? new Dictionary<string, object?>
                {
                    ["id"] = !string.IsNullOrWhiteSpace(enchantment.Id.Entry)
                        ? enchantment.Id.Entry : throw new InvalidOperationException("Enchantment ID is empty."),
                    [ShopPickupEnchantmentAmountKey] = enchantment.Amount
                }
                : null);
    }

    private static Dictionary<string, object?> ReadShopPickupDeckRows(Player? player, Dictionary<string, object?>? playerState,
        string context, string field, Func<CardModel, object?> read)
    {
        var rows = new List<Dictionary<string, object?>>();
        var reasons = new Dictionary<string, string>();
        string path = "player.deck";
        try
        {
            var deck = ReadPublishedDeck(player, playerState, ref path, verifyInstances: true);
            for (int i = 0; i < deck.Cards.Count; i++)
            {
                path = $"rows[{i}].{field}";
                rows.Add(new()
                {
                    ["deck_index"] = i,
                    ["card_id"] = deck.Rows[i]["id"],
                    [field] = read(deck.Cards[i])
                });
            }
        }
        catch (Exception ex)
        {
            rows.Clear();
            reasons[path] = Flatten($"{ex.GetType().Name}: {ex.Message}");
            Warn($"{context}.{path}", ex);
        }

        return new() { ["known"] = reasons.Count == 0, ["rows"] = rows, ["unavailable_reasons"] = reasons };
    }

    private static void FormatShopPickupDeckMarkdown(StringBuilder sb, Dictionary<string, object?> parent, string key, string label)
    {
        if (parent.GetValueOrDefault(key) is not Dictionary<string, object?> observation)
            return;

        if (observation["known"] is true && observation["rows"] is List<Dictionary<string, object?>> rows)
        {
            var values = rows.Select(row =>
            {
                string value = key == "deck_targets"
                    ? (row["can_enchant"] is true ? "eligible" : "ineligible")
                    : row["enchantment"] is Dictionary<string, object?> enchantment
                        ? $"{enchantment["id"]} ×{enchantment[ShopPickupEnchantmentAmountKey]}" : "none";
                return $"[{row["deck_index"]}] {row["card_id"]} ({value})";
            });
            sb.AppendLine($"{label}: {(rows.Count == 0 ? "empty deck" : string.Join(", ", values))}");
        }
        else if (observation["unavailable_reasons"] is Dictionary<string, string> reasons)
            sb.AppendLine($"{label}: unavailable ({string.Join(", ", reasons.Keys)})");
    }
}
