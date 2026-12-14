using System.Text.Json;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

STS2_MCP.McpMod.RunMapPotionRewardContextContract();

namespace STS2_MCP
{
    public static partial class McpMod
    {
        private static int _checks;

        public static void RunMapPotionRewardContextContract()
        {
#if POTION_ODDS_TYPE_MISMATCH
            CheckBattleOddsTypeMismatch();
#else
            CheckContextJson();
            CheckUnsupportedAndMissing();
            CheckInputIdentity();
            CheckBattleScreensAndOwner();
            CheckBattleRollConditions();
            CheckBattleUnavailable();
            CheckBattleRunIdentity();
#endif
            Console.WriteLine($"Map potion reward context contract passed ({_checks} checks)");
        }

        private static void CheckContextJson()
        {
            var (run, player) = CreateMapPotionRun(new IroncladFixture(1, 0));
            var json = ReadJson(run);
            Check(json.GetProperty("standard_projection").GetBoolean() && !json.GetProperty("is_final_act").GetBoolean(),
                "standard solo before the final act");
            Check(json.GetProperty("forced_by_room").EnumerateObject()
                .Select(p => (p.Name, p.Value.GetBoolean()))
                .SequenceEqual(new[] { ("Monster", false), ("Elite", false), ("Boss", false) }),
                "actual false for each combat room in the absence of a force effect");
            Check(Hook.Reads.SequenceEqual(new[]
            {
                (run, player, RoomType.Monster), (run, player, RoomType.Elite), (run, player, RoomType.Boss)
            }), "queries only the three combat rooms for the local player");
            Check(json.EnumerateObject().Count() == 5 && json.GetProperty("input_id").GetString()!.StartsWith("map-potion/")
                && json.GetProperty("run_instance_id").ValueKind == JsonValueKind.String,
                "context publishes the decisions and both opaque IDs");

            player.ForcePotion = true;
            run.CurrentActIndex = 2;
            json = ReadJson(run);
            Check(json.GetProperty("is_final_act").GetBoolean()
                && json.GetProperty("forced_by_room").EnumerateObject().All(p => p.Value.GetBoolean()),
                "the hook result remains a separate observation from final-boss reward eligibility");
            player.UnreadableForce = RoomType.Elite;
            json = ReadJson(run);
            Check(json.GetProperty("forced_by_room").GetProperty("Elite").ValueKind == JsonValueKind.Null
                && json.GetProperty("forced_by_room").GetProperty("Monster").GetBoolean()
                && json.GetProperty("unavailable_reasons").GetProperty("forced_by_room.Elite").GetString() == "force_hook_unreadable"
                && !ReadMapPotionRewardContext(run).CanLabel,
                "a failed room query is unavailable and keeps the other observations");
        }

        private static void CheckUnsupportedAndMissing()
        {
            var (run, player) = CreateMapPotionRun(new IroncladFixture(0, 0));
            CheckDisabled("tutorial candidate");
            player.UnlockState.Epochs = 1;
            Check(ReadMapPotionRewardContext(run).CanLabel, "first run with an unlocked epoch is eligible");
            player.UnlockState.Epochs = 0;
            player.Character = new object();
            Check(ReadMapPotionRewardContext(run).CanLabel, "the tutorial reward condition only applies to Ironclad");
            player.Character = new Ironclad();
            player.UnlockState.NumberOfRuns = 1;
            Check(ReadMapPotionRewardContext(run).CanLabel, "Ironclad after the first run is eligible");

            run.IsCustomGame = true;
            CheckDisabled("custom");
            run.IsCustomGame = false;
            run.GameMode = GameMode.Blitz;
            CheckDisabled("Blitz");
            run.GameMode = GameMode.Daily;
            CheckDisabled("Daily");
            run.GameMode = GameMode.Standard;
            player.IsActiveForHooks = false;
            CheckDisabled("inactive player");
            player.IsActiveForHooks = true;
            RunManager.Instance.NetService!.Type = NetGameType.Host;
            CheckDisabled("multiplayer host even with one remaining player");
            RunManager.Instance.NetService.Type = NetGameType.Singleplayer;
            run.Players.Add(new() { NetId = 9, RunState = run });
            CheckDisabled("multiple players");
            run.Players.RemoveAt(1);

            LocalContext.NetId = 9;
            Hook.Reads.Clear();
            var json = ReadJson(run);
            Check(json.GetProperty("standard_projection").ValueKind == JsonValueKind.Null
                && json.GetProperty("unavailable_reasons").GetProperty("standard_projection").GetString()
                    == "local_player_or_session_unavailable"
                && Hook.Reads.Count == 0, "another player's odds or hooks never fill a missing local identity");
            LocalContext.NetId = player.NetId;

            foreach (int invalidAct in new[] { -1, run.Acts.Count })
            {
                run.CurrentActIndex = invalidAct;
                json = ReadJson(run);
                Check(json.GetProperty("is_final_act").ValueKind == JsonValueKind.Null
                    && json.GetProperty("unavailable_reasons").GetProperty("is_final_act").GetString() == "invalid_act_index"
                    && !ReadMapPotionRewardContext(run).CanLabel, "act indices outside the list are unavailable");
            }
            run.CurrentActIndex = 0;

            var ready = ReadMapPotionRewardContext(run);
            player.PlayerOdds!.PotionReward!.CurrentValue = float.NaN;
            var missingOdds = ReadMapPotionRewardContext(run);
            var playerJson = new Dictionary<string, object?>();
            AttachPotionRewardBaseOdds(playerJson, player, "map", hasCurrentBattle: false);
            Check(!missingOdds.CanLabel && missingOdds.InputId != ready.InputId && missingOdds.InputId != null
                && playerJson["potion_reward_base_odds"] == null && playerJson.ContainsKey("unavailable_reasons"),
                "the shared finite odds reader fails closed while the map can still issue an ID for clearing");
            player.PlayerOdds = null;
            Check(ReadMapPotionRewardContext(run).BaseOdds == null, "missing odds backing object");

            run.Map = new NullActMap();
            json = ReadJson(run);
            Check(json.GetProperty("input_id").ValueKind == JsonValueKind.Null
                && json.GetProperty("unavailable_reasons").GetProperty("input_id").GetString() == "map_input_unreadable",
                "a missing act map cannot issue an identity");

            void CheckDisabled(string when)
            {
                Hook.Reads.Clear();
                var state = ReadJson(run);
                Check(state.GetProperty("standard_projection").ValueKind == JsonValueKind.False
                    && state.GetProperty("forced_by_room").EnumerateObject().All(p => p.Value.ValueKind == JsonValueKind.Null)
                    && state.GetProperty("unavailable_reasons").GetProperty("forced_by_room.Boss").GetString()
                        == "standard_projection_disabled"
                    && state.GetProperty("input_id").GetString() != null && Hook.Reads.Count == 0, when);
            }
        }

        private static void CheckInputIdentity()
        {
            var (run, player) = CreateMapPotionRun();
            var start = run.Map.StartingMapPoint;
            var monster = new MapPoint(new(3, 1)) { PointType = MapPointType.Monster };
            var elite = new MapPoint(new(2, 2)) { PointType = MapPointType.Elite };
            run.Map.Points.Add(monster.coord, monster);
            run.Map.Points.Add(elite.coord, elite);
            start.Children.UnionWith(new[] { monster, elite });
            string? original = Input();
            Check(original != null && Input() == original, "an unchanged map observation is stable");

            start.Children.Clear();
            start.Children.UnionWith(new[] { elite, monster });
            run.HiddenSeed++;
            Check(Input() == original, "child enumeration order and hidden seed do not affect the ID");
            start.Children.Remove(elite);
            Check(Input() != original, "an edge changes the ID");
            start.Children.Add(elite);
            elite.PointType = MapPointType.Unknown;
            Check(Input() != original, "a public point type changes the ID");
            elite.PointType = MapPointType.Elite;
            Check(Input() == original, "the same public snapshot on the same run gets the same ID");

            run.VisitedMapCoords.AddRange(new[] { start.coord, monster.coord });
            string? visited = Input();
            Check(visited != original, "the visited path (including current coordinate) changes the ID");
            run.VisitedMapCoords[0] = elite.coord;
            Check(Input() != visited, "a different visited prefix changes the ID even with the same current coordinate");
            run.VisitedMapCoords.Clear();
            run.CurrentActIndex = 1;
            Check(Input() != original, "the act changes the ID even when neither is the final act");
            run.CurrentActIndex = 0;
            run.Acts.RemoveRange(1, 2);
            Check(Input() != original, "the final-act decision is bound independently of the act index");
            run.Acts.AddRange(new[] { new object(), new object() });
            player.PlayerOdds!.PotionReward!.CurrentValue = MathF.BitIncrement(0.4f);
            Check(Input() != original, "the actual binary32 base odds change the ID");
            player.PlayerOdds.PotionReward.CurrentValue = 0.4f;
            player.ForcePotion = true;
            Check(Input() != original, "the force decisions change the ID");
            player.ForcePotion = false;
            player.NetId++;
            LocalContext.NetId = player.NetId;
            Check(Input() != original, "the local player ID is bound");
            player.NetId--;
            LocalContext.NetId = player.NetId;
            run.Map.SecondBossMapPoint = new(new(3, 16)) { PointType = MapPointType.Boss };
            Check(Input() != original, "the second boss is included");
            run.Map.SecondBossMapPoint = null;
            Check(Input() == original, "the original observation remains stable across repeated reads");

            var (freshRun, _) = CreateMapPotionRun();
            freshRun.Map = run.Map;
            Check(ReadMapPotionRewardContext(freshRun).InputId != original, "a new run cannot reuse an old token");

            string? Input() => ReadMapPotionRewardContext(run).InputId;
        }

        private static JsonElement ReadJson(RunState run)
        {
            var map = new Dictionary<string, object?>();
            AttachMapPotionRewardContext(map, run);
            return JsonSerializer.SerializeToElement(map[PotionRewardContextKey]);
        }

        private static void Check(bool success, string message)
        {
            _checks++;
            if (!success)
                throw new InvalidOperationException(message);
        }
    }
}
