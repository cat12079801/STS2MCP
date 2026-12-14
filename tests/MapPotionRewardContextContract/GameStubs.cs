using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace MegaCrit.Sts2.Core.Map
{
    internal enum MapPointType { Unknown, Ancient, Monster, Elite, Boss, Shop }
    internal readonly record struct MapCoord(int col, int row);
    internal sealed class MapPoint(MapCoord coord)
    {
        public readonly MapCoord coord = coord;
        public MapPointType PointType { get; set; }
        public HashSet<MapPoint> Children { get; } = new();
    }

    internal class ActMap
    {
        public Dictionary<MapCoord, MapPoint> Points { get; } = new();
        public MapPoint StartingMapPoint { get; set; } = new(new(0, 0)) { PointType = MapPointType.Ancient };
        public MapPoint BossMapPoint { get; set; } = new(new(3, 15)) { PointType = MapPointType.Boss };
        public MapPoint? SecondBossMapPoint { get; set; }

        public MapPoint? GetPoint(MapCoord coord)
        {
            if (StartingMapPoint.coord == coord) return StartingMapPoint;
            if (BossMapPoint.coord == coord) return BossMapPoint;
            if (SecondBossMapPoint?.coord == coord) return SecondBossMapPoint;
            return Points.GetValueOrDefault(coord);
        }

        public IEnumerable<MapPoint> GetAllMapPoints()
            => Points.Values.OrderBy(p => p.coord.col).ThenBy(p => p.coord.row);
    }

    internal sealed class NullActMap : ActMap;
}

namespace MegaCrit.Sts2.Core.Runs
{
    internal enum GameMode { Standard, Daily, Blitz }

    internal sealed class RunState
    {
        public GameMode GameMode { get; set; }
        public bool IsCustomGame { get; set; }
        public List<Player> Players { get; } = new();
        public List<object> Acts { get; } = new() { new(), new(), new() };
        public int CurrentActIndex { get; set; }
        public List<MapCoord> VisitedMapCoords { get; } = new();
        public MapCoord? CurrentMapCoord => VisitedMapCoords.Count == 0 ? null : VisitedMapCoords[^1];
        public AbstractRoom? CurrentRoom { get; set; }
        private ActMap _map = new();
        public bool RejectMapReads { get; set; }
        public ActMap Map
        {
            get => RejectMapReads ? throw new InvalidOperationException("battle read the map") : _map;
            set => _map = value;
        }
        public ulong HiddenSeed { get; set; }
    }

    internal sealed class RunManager
    {
        public static RunManager Instance { get; } = new();
        public RunState? Run { get; set; }
        public NetGameService? NetService { get; set; } = new();
        public bool IsInProgress => Run != null;
        public bool IsChangingRooms { get; set; }
        public RunState? DebugOnlyGetState() => Run;
    }
}

namespace MegaCrit.Sts2.Core.Multiplayer.Game
{
    internal enum NetGameType { Singleplayer, Host }
    internal sealed class NetGameService
    {
        public NetGameType Type { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Context
{
    internal static class LocalContext
    {
        public static ulong? NetId { get; set; }
        public static Player? GetMe(RunState run)
            => NetId == null ? null : run.Players.First(p => p.NetId == NetId);
    }
}

namespace MegaCrit.Sts2.Core.Entities.Players
{
    using MegaCrit.Sts2.Core.Odds;
    using MegaCrit.Sts2.Core.Unlocks;

    internal sealed class Player
    {
        public ulong NetId { get; set; } = 7;
        public RunState? RunState { get; set; }
        public PlayerOddsSet? PlayerOdds { get; set; } = new();
        public bool IsActiveForHooks { get; set; } = true;
        public object Character { get; set; } = new();
        public UnlockState UnlockState { get; } = new();
        public bool ForcePotion { get; set; }
        public RoomType? UnreadableForce { get; set; }
        public bool UnreadablePlayerState { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Models.Characters
{
    internal sealed class Ironclad;
}

namespace MegaCrit.Sts2.Core.Unlocks
{
    internal sealed class UnlockState
    {
        public int NumberOfRuns { get; set; } = 1;
        public int Epochs { get; set; }
        public int EpochUnlockCount() => Epochs;
    }
}

namespace MegaCrit.Sts2.Core.Rooms
{
    internal enum RoomType { Monster, Elite, Boss, Event }
    internal class AbstractRoom;
    internal sealed class CombatRoom(CombatState combat) : AbstractRoom
    {
        public CombatState CombatState { get; } = combat;
        public EncounterModel Encounter => CombatState.Encounter;
        public RoomType RoomType => Encounter.RoomType;
    }
}

namespace MegaCrit.Sts2.Core.Models
{
    internal sealed class EncounterModel(RoomType type)
    {
        public bool UnreadableRoomType { get; set; }
        public bool UnreadableRewards { get; set; }
        public bool GivesRewards { get; set; } = true;
        public RoomType RoomType => UnreadableRoomType ? throw new InvalidOperationException("room type failed") : type;
        public bool ShouldGiveRewards => UnreadableRewards ? throw new InvalidOperationException("rewards failed") : GivesRewards;
    }
}

namespace MegaCrit.Sts2.Core.Combat
{
    internal interface ICombatState
    {
        RunState RunState { get; }
    }

    internal sealed class CombatState(RunState run, EncounterModel encounter) : ICombatState
    {
        public RunState RunState { get; } = run;
        public EncounterModel Encounter { get; } = encounter;
    }

    internal sealed class CombatManager
    {
        public static CombatManager Instance { get; } = new();
        public bool IsInProgress { get; set; }
        public CombatState? State { get; set; }
        public CombatState? DebugOnlyGetState() => State;
    }
}

namespace MegaCrit.Sts2.Core.Hooks
{
    internal static class Hook
    {
        public static List<(RunState Run, Player Player, RoomType Room)> Reads { get; } = new();

        public static bool ShouldForcePotionReward(RunState run, Player player, RoomType room)
        {
            Reads.Add((run, player, room));
            if (room == player.UnreadableForce)
                throw new InvalidOperationException("hook failed");
            return player.ForcePotion;
        }
    }
}

namespace MegaCrit.Sts2.Core.Odds
{
    internal sealed class PlayerOddsSet
    {
        public PotionRewardOdds? PotionReward { get; set; } = new();
    }
    internal class AbstractOdds
    {
#if POTION_ODDS_TYPE_MISMATCH
        public double CurrentValue { get; set; } = 0.4;
#else
        public float CurrentValue { get; set; } = 0.4f;
#endif
    }
    internal sealed class PotionRewardOdds : AbstractOdds;
}

namespace STS2_MCP
{
    using MegaCrit.Sts2.Core.Context;
    using MegaCrit.Sts2.Core.Hooks;

    public static partial class McpMod
    {
        // The StateAllowlistContract verifies the generated keys against the inventory.
        private const string PotionRewardContextKey = "potion_reward_context";
        private const string PotionRewardBaseOddsKey = "potion_reward_base_odds";

        private static Dictionary<string, object?> BuildGameStateCore() => throw new NotSupportedException();
        private static Dictionary<string, object?> BuildMultiplayerGameStateCore() => throw new NotSupportedException();
        private static Dictionary<string, object?> BuildPlayerState(Player player, string? screen,
            Dictionary<string, object?>? handSelect)
            => player.UnreadablePlayerState
                ? throw new InvalidOperationException("player state failed")
                : new() { ["player_id"] = player.NetId.ToString() };
        private static void AttachRestOrShopDeckFields(Dictionary<string, object?> result, RunState run, Player player) { }

        private static (RunState Run, Player Player) CreateMapPotionRun(IroncladFixture? fixture = null)
        {
            var run = new RunState();
            var player = new Player { RunState = run };
            if (fixture is { } tutorial)
            {
                player.Character = new MegaCrit.Sts2.Core.Models.Characters.Ironclad();
                player.UnlockState.NumberOfRuns = tutorial.Runs;
                player.UnlockState.Epochs = tutorial.Epochs;
            }
            run.Players.Add(player);
            RunManager.Instance.Run = run;
            RunManager.Instance.NetService = new();
            RunManager.Instance.IsChangingRooms = false;
            LocalContext.NetId = player.NetId;
            Hook.Reads.Clear();
            CombatManager.Instance.IsInProgress = false;
            CombatManager.Instance.State = null;
            return (run, player);
        }

        private readonly record struct IroncladFixture(int Runs, int Epochs);
    }
}
