using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Odds;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void RunPotionRewardBaseOddsContract()
    {
        Check(PotionRewardBaseOddsKey == "potion_reward_base_odds", "専用 reader の生成キー");
        Check(!StateAllowlist.Any(e => e.Key == PotionRewardBaseOddsKey || e.Member == "CurrentValue"
            || e.DeclaringType.StartsWith("MegaCrit.Sts2.Core.Odds.", StringComparison.Ordinal)),
            "odds の値は一般許可リストに入らない");

        var potionReward = new PotionRewardOdds(0f);
        var local = new Player { NetId = 7, PlayerOdds = new PlayerOddsSet { PotionReward = potionReward } };
        var teammate = new Player { NetId = 9, PlayerOdds = new PlayerOddsSet { PotionReward = new PotionRewardOdds(0.8f) } };
        foreach (var (screen, hasCurrentBattle) in new[]
                 {
                     ("map", false), ("monster", true), ("elite", true), ("boss", true),
                     ("card_select", true), ("hand_select", true), ("bundle_select", true), ("relic_select", true)
                 })
        foreach (float expected in new[] { 0f, 0.3725f, -0.05f, 1.05f })
        {
            BeginStateWarnings();
            potionReward.SetCurrentValue(expected);
            var state = JsonSerializer.SerializeToElement(new
            {
                player = PotionRewardOddsRow(local, screen, hasCurrentBattle),
                players = new[] { new { player_id = teammate.NetId.ToString() } }
            });
            var player = state.GetProperty("player");
            var odds = player.GetProperty(PotionRewardBaseOddsKey);
            Check(odds.ValueKind == JsonValueKind.Number && odds.GetSingle() == expected,
                $"{screen} の本人の現在値を JSON number で返す。ゼロ・小数・範囲外の有限値もそのまま読む");
            Check(player.EnumerateObject().Count() == 2 && player.GetProperty("player_id").GetString() == "7"
                && !state.GetProperty("players")[0].TryGetProperty(PotionRewardBaseOddsKey, out _)
                && _stateWarnings.Count == 0, "本人の行に基礎率だけを追加する");
        }

        var missingOdds = new Player { NetId = 7 };
        var missingPotionReward = new Player { NetId = 7, PlayerOdds = new PlayerOddsSet() };
        foreach (var screen in new[] { "rewards", "monster", "elite", "boss", "card_select", "hand_select", null })
        {
            BeginStateWarnings();
            Check(PotionRewardOddsRow(local, screen).Count == 1 && PotionRewardOddsRow(missingOdds, screen).Count == 1
                && _stateWarnings.Count == 0, $"{screen}: map でも現在室の進行中の戦闘でもない場合は、キー・理由・警告がない");
        }

        foreach (var (screen, hasCurrentBattle) in new[] { ("map", false), ("monster", true), ("hand_select", true) })
        {
            CheckUnavailable(missingOdds, "Player.<PlayerOdds>k__BackingField", screen, hasCurrentBattle);
            CheckUnavailable(missingPotionReward, "PlayerOddsSet.<PotionReward>k__BackingField", screen, hasCurrentBattle);
            foreach (float value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                potionReward.SetCurrentValue(value);
                CheckUnavailable(local, "not finite", screen, hasCurrentBattle);
            }
        }

        static void CheckUnavailable(Player player, string details, string screen, bool hasCurrentBattle)
        {
            BeginStateWarnings();
            var row = JsonSerializer.SerializeToElement(PotionRewardOddsRow(player, screen, hasCurrentBattle));
            var reasons = row.GetProperty("unavailable_reasons");
            Check(row.GetProperty(PotionRewardBaseOddsKey).ValueKind == JsonValueKind.Null && row.EnumerateObject().Count() == 3
                && row.GetProperty("player_id").GetString() == "7" && reasons.EnumerateObject().Count() == 1
                && reasons.GetProperty(PotionRewardBaseOddsKey).GetString()!.Contains(details, StringComparison.Ordinal)
                && _stateWarnings.Count == 1 && _stateWarnings[0].StartsWith("player.potion_reward_base_odds:", StringComparison.Ordinal),
                $"{details}: 欠測は基礎率だけに留まり、理由と警告を返す");
        }
    }

    private static Dictionary<string, object?> PotionRewardOddsRow(Player player, string? screen, bool hasCurrentBattle = false)
    {
        var row = new Dictionary<string, object?> { ["player_id"] = player.NetId.ToString() };
        AttachPotionRewardBaseOdds(row, player, screen, hasCurrentBattle);
        return row;
    }

    private static void CheckPotionRewardBaseOddsClassification(string root)
    {
        using var classification = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "docs", "state-inventory-classification.json")));
        var entries = classification.RootElement;
        const string parentPath = "Player.PlayerOdds";
        var parent = entries.GetProperty(parentPath);
        Check(parent.GetProperty("class").GetString() == "hidden" && !parent.TryGetProperty("section", out _)
            && !parent.TryGetProperty("reader_key", out _), "odds 集合は hidden");
        var scoped = entries.EnumerateObject().Single(p => p.Name.StartsWith(parentPath + ".", StringComparison.Ordinal));
        Check(scoped.Name == "Player.PlayerOdds.PotionReward.CurrentValue"
            && scoped.Value.GetProperty("class").GetString() == "public"
            && scoped.Value.GetProperty("reader_key").GetString() == nameof(PotionRewardBaseOddsKey)
            && scoped.Value.GetProperty("json_key").GetString() == PotionRewardBaseOddsKey
            && scoped.Value.GetProperty("type_full").GetString() == "MegaCrit.Sts2.Core.Odds.AbstractOdds"
            && scoped.Value.GetProperty("cs_type").GetString() == "float"
            && scoped.Value.GetProperty("kind").GetString() == "auto_property"
            && !scoped.Value.TryGetProperty("section", out _), "ポーション報酬の完全経路だけを専用 reader に公開する");
    }
}
