using System.Text.Json;
using System.Text.Json.Serialization;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static readonly JsonSerializerOptions WireOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static void CheckBattleScreensAndOwner()
    {
        foreach (bool multiplayer in new[] { false, true })
        {
            var (run, player) = CreateMapPotionRun();
            var manager = CombatManager.Instance;
            if (multiplayer)
            {
                RunManager.Instance.NetService!.Type = NetGameType.Host;
                run.Players.Insert(0, new Player { NetId = 9, RunState = run });
                run.Players[0].PlayerOdds!.PotionReward!.CurrentValue = 0.9f;
            }
            player.PlayerOdds!.PotionReward!.CurrentValue = -0.25f;
            foreach (var type in new[] { RoomType.Monster, RoomType.Elite, RoomType.Boss })
            {
                StartBattle(run, type);
                foreach (string screen in new[] { type.ToString().ToLowerInvariant(), "hand_select", "card_select",
                             "bundle_select", "relic_select", "future_select" })
                {
                    var frame = ReadBattleFrame(run, screen, multiplayer);
                    var context = BattleContext(frame);
                    var row = frame.GetProperty("player");
                    Check(row.GetProperty("player_id").GetString() == "7"
                        && row.GetProperty(PotionRewardBaseOddsKey).GetSingle() == -0.25f,
                        $"{screen}: the shared outlet publishes only the local player's finite value");
                    Check(context.GetProperty("room_type").GetString() == type.ToString()
                        && context.GetProperty("standard_projection").GetBoolean() == !multiplayer,
                        $"{screen}: projection and room type come from the current fight");
                    if (multiplayer)
                        Check(frame.GetProperty("players").EnumerateArray().All(p => !p.TryGetProperty(PotionRewardBaseOddsKey, out _)),
                            $"{screen}: the multiplayer summary carries no base odds");
                }
            }

            var map = ReadBattleFrame(run, "map", multiplayer);
            Check(!map.TryGetProperty("battle", out _)
                && map.GetProperty("player").GetProperty(PotionRewardBaseOddsKey).GetSingle() == -0.25f
                && map.GetProperty("map").TryGetProperty(PotionRewardContextKey, out _) == !multiplayer,
                "map over a live fight uses the existing solo or multiplayer map contract");
            if (multiplayer)
            {
                var savedOdds = player.PlayerOdds;
                player.PlayerOdds = null;
                var frame = ReadBattleFrame(run, "boss", multiplayer);
                Check(frame.GetProperty("player").GetProperty(PotionRewardBaseOddsKey).ValueKind == JsonValueKind.Null
                    && HasWarning(frame, "player.potion_reward_base_odds:"),
                    "the teammate's valid odds cannot fill missing local odds");
                player.PlayerOdds = savedOdds;

                LocalContext.NetId = 99;
                frame = ReadBattleFrame(run, "boss", multiplayer);
                Check(!frame.TryGetProperty("player", out _)
                    && HasWarning(frame, "player.potion_reward_base_odds: local_player_unavailable")
                    && Missing(BattleContext(frame), "standard_roll_on_win", "standard_projection_disabled"),
                    "an unresolved local identity does not fall back to the first multiplayer player");
                LocalContext.NetId = player.NetId;
            }

            foreach (var screen in new[] { "rewards", "card_reward", "menu", "overlay" })
                CheckNoPotionState(ReadBattleFrame(run, screen, multiplayer), screen);

            var currentRoom = (CombatRoom)run.CurrentRoom!;
            manager.State = new CombatState(run, currentRoom.Encounter);
            CheckNoPotionState(ReadBattleFrame(run, "boss", multiplayer), "different combat instance in the same run");
            CheckNoPotionState(ReadBattleFrame(run, "hand_select", multiplayer), "different combat instance during selection");
            manager.State = currentRoom.CombatState;
            run.CurrentRoom = new AbstractRoom();
            CheckNoPotionState(ReadBattleFrame(run, "card_select", multiplayer), "selection outside a combat room");

            run.CurrentRoom = currentRoom;
            manager.IsInProgress = false;
            CheckNoPotionState(ReadBattleFrame(run, "boss", multiplayer), "combat start/end with only a retained combat instance");
            CheckNoPotionState(ReadBattleFrame(run, "hand_select", multiplayer), "selection with only a retained combat instance");

            manager.State = null;
            manager.IsInProgress = true;
            CheckNoPotionState(ReadBattleFrame(run, "boss", multiplayer), "no snapshot from CombatManager");

            run.CurrentRoom = new CombatRoom(new CombatState(new RunState(), currentRoom.Encounter));
            manager.State = ((CombatRoom)run.CurrentRoom).CombatState;
            CheckNoPotionState(ReadBattleFrame(run, "boss", multiplayer), "current room's combat belongs to a different run");
        }
    }

    private static void CheckBattleRollConditions()
    {
        var (run, player) = CreateMapPotionRun();
        foreach (var (room, act, givesRewards, forced, rolls) in new[]
                 {
                     (RoomType.Monster, 0, true, false, true),
                     (RoomType.Elite, 0, true, false, true),
                     (RoomType.Boss, 0, true, true, true),
                     (RoomType.Boss, 2, true, true, false),
                     (RoomType.Monster, 2, true, false, true),
                     (RoomType.Monster, 0, false, true, false)
                 })
        {
            run.CurrentActIndex = act;
            player.ForcePotion = forced;
            StartBattle(run, room).GivesRewards = givesRewards;
            Hook.Reads.Clear();
            var context = BattleContext(ReadBattleFrame(run, "hand_select"));
            Check(context.GetProperty("standard_roll_on_win").GetBoolean() == rolls
                && context.GetProperty("forced").GetBoolean() == forced
                && context.GetProperty("encounter_gives_rewards").GetBoolean() == givesRewards
                && context.GetProperty("is_final_act").GetBoolean() == (act == 2),
                $"{room} act {act}: reward eligibility and the force hook are independent");
            Check(Hook.Reads.SequenceEqual(new[] { (run, player, room) }), "only one hook query for the current room");
        }
    }

    private static void CheckBattleUnavailable()
    {
        var (run, player) = CreateMapPotionRun(new IroncladFixture(0, 0));
        var encounter = StartBattle(run, RoomType.Boss);
        CheckDisabled("first Ironclad");
        player.UnlockState.Epochs = 1;
        run.IsCustomGame = true;
        CheckDisabled("custom");
        run.IsCustomGame = false;
        run.GameMode = GameMode.Blitz;
        CheckDisabled("Blitz");
        run.GameMode = GameMode.Standard;
        player.IsActiveForHooks = false;
        CheckDisabled("inactive for hooks");
        player.IsActiveForHooks = true;
        RunManager.Instance.NetService!.Type = NetGameType.Host;
        CheckDisabled("multiplayer even with one player");
        RunManager.Instance.NetService = null;
        var frame = ReadBattleFrame(run, "boss");
        CheckMissingProjection(BattleContext(frame), "session missing");
        Check(frame.GetProperty("player").GetProperty(PotionRewardBaseOddsKey).GetSingle() == 0.4f,
            "session missing does not invalidate the local odds");
        RunManager.Instance.NetService = new();

        LocalContext.NetId = 99;
        CheckNoLocalPlayer("local ID is absent from run");
        LocalContext.NetId = player.NetId;
        player.RunState = new RunState();
        CheckNoLocalPlayer("local player belongs to a different run");
        player.RunState = run;
        player.UnreadablePlayerState = true;
        frame = ReadBattleFrame(run, "boss");
        Check(!frame.TryGetProperty("player", out _) && HasWarning(frame, "player.potion_reward_base_odds: player_state_unavailable")
            && BattleContext(frame).GetProperty("standard_roll_on_win").GetBoolean(),
            "an unreadable player row leaves the known battle information intact");
        player.UnreadablePlayerState = false;

        run.CurrentActIndex = run.Acts.Count;
        var context = BattleContext(ReadBattleFrame(run, "boss"));
        Check(Missing(context, "is_final_act", "invalid_act_index")
            && Missing(context, "standard_roll_on_win", "act_unavailable") && !context.GetProperty("forced").GetBoolean(),
            "invalid act blocks only the final-act observation and a Boss roll decision");
        StartBattle(run, RoomType.Monster);
        context = BattleContext(ReadBattleFrame(run, "monster"));
        Check(Missing(context, "is_final_act", "invalid_act_index") && context.GetProperty("standard_roll_on_win").GetBoolean(),
            "invalid act does not affect the Monster roll");

        run.CurrentActIndex = 0;
        encounter = StartBattle(run, RoomType.Elite);
        encounter.UnreadableRewards = true;
        context = BattleContext(ReadBattleFrame(run, "elite"));
        Check(Missing(context, "encounter_gives_rewards", "encounter_rewards_unreadable")
            && Missing(context, "standard_roll_on_win", "encounter_rewards_unavailable")
            && !context.GetProperty("forced").GetBoolean(), "a failing encounter getter supplies no default true");
        encounter.UnreadableRewards = false;
        player.UnreadableForce = RoomType.Elite;
        player.PlayerOdds = null;
        frame = ReadBattleFrame(run, "elite");
        context = BattleContext(frame);
        Check(Missing(context, "forced", "force_hook_unreadable") && context.GetProperty("standard_roll_on_win").GetBoolean(),
            "hook and odds failures leave the roll path known");
        Check(frame.GetProperty("player").GetProperty(PotionRewardBaseOddsKey).ValueKind == JsonValueKind.Null
            && HasWarning(frame, "player.potion_reward_base_odds:"), "missing odds keep the owner row and warn");
        encounter.UnreadableRoomType = true;
        context = BattleContext(ReadBattleFrame(run, "hand_select"));
        Check(Missing(context, "room_type", "room_type_unreadable") && Missing(context, "forced", "room_type_unavailable"),
            "a throwing room type cannot be a force-hook input");
        encounter = StartBattle(run, RoomType.Event);
        context = BattleContext(ReadBattleFrame(run, "hand_select"));
        Check(Missing(context, "room_type", "invalid_room_type") && Missing(context, "standard_roll_on_win", "room_type_unavailable"),
            "a noncombat enum cannot become a Monster room");
        StartBattle(run, (RoomType)99).GivesRewards = false;
        context = BattleContext(ReadBattleFrame(run, "hand_select"));
        Check(Missing(context, "room_type", "invalid_room_type") && !context.GetProperty("standard_roll_on_win").GetBoolean(),
            "confirmed no-rewards resolves the roll even when the room type is unknown");
        run.CurrentActIndex = 2;
        StartBattle(run, RoomType.Boss).UnreadableRewards = true;
        context = BattleContext(ReadBattleFrame(run, "boss"));
        Check(Missing(context, "encounter_gives_rewards", "encounter_rewards_unreadable")
            && !context.GetProperty("standard_roll_on_win").GetBoolean(),
            "confirmed final Boss resolves the roll even when the encounter getter fails");

        void CheckDisabled(string why)
        {
            Hook.Reads.Clear();
            var state = ReadBattleFrame(run, "boss");
            var battle = BattleContext(state);
            Check(!battle.GetProperty("standard_projection").GetBoolean()
                && Missing(battle, "standard_roll_on_win", "standard_projection_disabled")
                && Missing(battle, "forced", "standard_projection_disabled") && Hook.Reads.Count == 0
                && state.GetProperty("player").GetProperty(PotionRewardBaseOddsKey).GetSingle() == 0.4f, why);
        }

        void CheckMissingProjection(JsonElement battle, string why)
            => Check(Missing(battle, "standard_projection", "local_player_or_session_unavailable")
                && Missing(battle, "forced", "standard_projection_unavailable")
                && Missing(battle, "standard_roll_on_win", "standard_projection_unavailable")
                && battle.GetProperty("encounter_gives_rewards").GetBoolean(), why);

        void CheckNoLocalPlayer(string why)
        {
            Hook.Reads.Clear();
            var state = ReadBattleFrame(run, "boss");
            CheckMissingProjection(BattleContext(state), why);
            Check(!state.TryGetProperty("player", out _) && HasWarning(state, "player.potion_reward_base_odds: local_player_unavailable")
                && Hook.Reads.Count == 0, "no player or hooks borrowed from someone else");
        }
    }

    private static void CheckBattleRunIdentity()
    {
        var (run, player) = CreateMapPotionRun();
        run.VisitedMapCoords.Add(new(3, 1));
        var map = ReadJson(run);
        var firstId = map.GetProperty("run_instance_id").GetString();
        var input = map.GetProperty("input_id").GetString();
        run.VisitedMapCoords.Add(new(2, 2));
        var moved = ReadJson(run);
        Check(firstId != null && moved.GetProperty("run_instance_id").GetString() == firstId
            && moved.GetProperty("input_id").GetString() != input, "move changes only the drawing identity");

        run.RejectMapReads = true;
        StartBattle(run, RoomType.Monster);
        Hook.Reads.Clear();
        var battle = ReadBattleFrame(run, "monster");
        var selection = ReadBattleFrame(run, "hand_select");
        var context = BattleContext(battle);
        var position = context.GetProperty("current_position");
        Check(context.GetProperty("run_instance_id").GetString() == firstId
            && position.GetProperty("col").GetInt32() == 2 && position.GetProperty("row").GetInt32() == 2,
            "the battle matches the map run and destination even when battle cannot read the map");
        Check(context.GetRawText() == BattleContext(selection).GetRawText()
            && battle.GetProperty("player").GetRawText() == selection.GetProperty("player").GetRawText()
            && ReadPotionRewardBaseOdds(player) == 0.4f
            && Hook.Reads.SequenceEqual(Enumerable.Repeat((run, player, RoomType.Monster), 2)),
            "repeated reads, including selection, keep identical observations and only read the force hook");

        run.CurrentActIndex++;
        run.VisitedMapCoords.Clear();
        context = BattleContext(ReadBattleFrame(run, "monster"));
        Check(Missing(context, "current_position", "map_coord_unavailable")
            && context.GetProperty("run_instance_id").GetString() == firstId, "act change keeps run ID without inventing a coordinate");
        run.VisitedMapCoords.Add(new(0, 0));
        position = BattleContext(ReadBattleFrame(run, "monster")).GetProperty("current_position");
        Check(position.GetProperty("col").GetInt32() == 0 && position.GetProperty("row").GetInt32() == 0, "real origin is valid");

        var alternatePlayer = new Player { NetId = 9, RunState = run, ForcePotion = true };
        alternatePlayer.PlayerOdds!.PotionReward!.CurrentValue = 1.25f;
        run.Players[0] = alternatePlayer;
        LocalContext.NetId = alternatePlayer.NetId;
        var alternate = ReadBattleFrame(run, "monster");
        Check(alternate.GetProperty("player").GetProperty("player_id").GetString() == "9"
            && alternate.GetProperty("player").GetProperty(PotionRewardBaseOddsKey).GetSingle() == 1.25f
            && BattleContext(alternate).GetProperty("forced").GetBoolean()
            && BattleContext(alternate).GetProperty("run_instance_id").GetString() == firstId,
            "the local player is an independent part of the correlation key");

        run.RejectMapReads = false;
        var (reloaded, _) = CreateMapPotionRun();
        reloaded.Map = run.Map;
        reloaded.CurrentActIndex = run.CurrentActIndex;
        reloaded.VisitedMapCoords.AddRange(run.VisitedMapCoords);
        StartBattle(reloaded, RoomType.Monster);
        var newId = ReadJson(reloaded).GetProperty("run_instance_id").GetString();
        Check(newId != firstId && BattleContext(ReadBattleFrame(reloaded, "monster")).GetProperty("run_instance_id").GetString() == newId,
            "equal public coordinates in a new or reloaded RunState receive a different ID");
    }

    private static void CheckBattleOddsTypeMismatch()
    {
        var (run, _) = CreateMapPotionRun();
        StartBattle(run, RoomType.Monster);
        foreach (string screen in new[] { "map", "monster", "hand_select" })
        {
            var frame = ReadBattleFrame(run, screen);
            var row = frame.GetProperty("player");
            Check(row.GetProperty(PotionRewardBaseOddsKey).ValueKind == JsonValueKind.Null
                && row.GetProperty("unavailable_reasons").GetProperty(PotionRewardBaseOddsKey).GetString()!
                    .Contains("Expected non-null Single field AbstractOdds.<CurrentValue>k__BackingField")
                && HasWarning(frame, "player.potion_reward_base_odds:"), $"{screen}: a double field cannot substitute for float");
            if (screen != "map")
                Check(BattleContext(frame).GetProperty("standard_roll_on_win").GetBoolean(), "wrong odds type leaves roll path known");
        }
    }

    private static EncounterModel StartBattle(RunState run, RoomType type)
    {
        var encounter = new EncounterModel(type);
        var combat = new CombatState(run, encounter);
        run.CurrentRoom = new CombatRoom(combat);
        CombatManager.Instance.State = combat;
        CombatManager.Instance.IsInProgress = true;
        return encounter;
    }

    // Stand-in for the UI dispatch; the battle, selection gate and player outlets are production code.
    private static JsonElement ReadBattleFrame(RunState run, string screen, bool multiplayer = false)
    {
        BeginStateWarnings();
        var state = new Dictionary<string, object?> { ["state_type"] = screen };
        var player = ReadLocalRunPlayer(run);
        var manager = CombatManager.Instance;
        if (run.CurrentRoom is CombatRoom room && manager.DebugOnlyGetState() is { } combat
            && (ShouldAttachSelectionBattle(screen, false, true, IsCurrentBattle(run, room, combat))
                || (manager.IsInProgress && screen is "monster" or "elite" or "boss")))
        {
            var battle = new Dictionary<string, object?>();
            AttachBattlePotionRewardContext(battle, run, room, combat, player);
            state["battle"] = battle;
        }
        if (multiplayer)
            state["players"] = run.Players.Select(p => new { player_id = p.NetId.ToString() }).ToArray();
        if (screen == "map")
        {
            var map = new Dictionary<string, object?>();
            if (!multiplayer)
                AttachMapPotionRewardContext(map, run);
            state["map"] = map;
        }
        AttachLocalPlayerState(state, run, player);
        EndStateWarnings(state);
        return JsonSerializer.SerializeToElement(state, WireOptions);
    }

    private static JsonElement BattleContext(JsonElement frame) => frame.GetProperty("battle").GetProperty(PotionRewardContextKey);

    private static bool Missing(JsonElement context, string key, string reason)
        => context.GetProperty(key).ValueKind == JsonValueKind.Null
            && context.GetProperty("unavailable_reasons").GetProperty(key).GetString() == reason;

    private static bool HasWarning(JsonElement frame, string prefix)
        => frame.GetProperty("warnings").EnumerateArray().Any(w => w.GetString()!.StartsWith(prefix, StringComparison.Ordinal));

    private static void CheckNoPotionState(JsonElement frame, string why)
        => Check((!frame.TryGetProperty("battle", out var battle) || !battle.TryGetProperty(PotionRewardContextKey, out _))
            && !frame.GetProperty("player").TryGetProperty(PotionRewardBaseOddsKey, out _), why);
}
