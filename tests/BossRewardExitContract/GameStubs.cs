namespace MegaCrit.Sts2.Core.Multiplayer.Game
{
    public enum NetGameType { Singleplayer, Host }
}

namespace MegaCrit.Sts2.Core.Rooms
{
    public enum RoomType { Unassigned, Monster, Elite, Boss, Event }
    public class AbstractRoom(RoomType roomType)
    {
        public RoomType RoomType { get; } = roomType;
    }
    public sealed class CombatRoom(RoomType roomType) : AbstractRoom(roomType);
}

namespace MegaCrit.Sts2.Core.Map
{
    public sealed class MapPoint(int col, int row)
    {
        public (int col, int row) coord = (col, row);
    }
    public class ActMap
    {
        public MapPoint? BossMapPoint { get; set; }
        public MapPoint? SecondBossMapPoint { get; set; }
    }
    public sealed class NullActMap : ActMap;
}

namespace MegaCrit.Sts2.Core.Runs
{
    using MegaCrit.Sts2.Core.Map;
    using MegaCrit.Sts2.Core.Multiplayer.Game;
    using MegaCrit.Sts2.Core.Rooms;

    public enum GameMode { Standard, Daily, Blitz }
    public interface IRunState
    {
        int CurrentActIndex { get; }
        IReadOnlyList<int> Acts { get; }
        ActMap? Map { get; }
        MapPoint? CurrentMapPoint { get; }
    }
    public sealed class RunState : IRunState
    {
        public GameMode GameMode { get; set; }
        public bool IsCustomGame { get; set; }
        public IReadOnlyList<int> Players { get; set; } = [1];
        public AbstractRoom? CurrentRoom { get; set; } = new CombatRoom(RoomType.Boss);
        public int CurrentActIndex { get; set; }
        public IReadOnlyList<int> Acts { get; set; } = [1, 2, 3];
        public ActMap? Map { get; set; }
        public bool FailPointRead { get; set; }
        public MapPoint? Point { get; set; }
        public MapPoint? CurrentMapPoint => FailPointRead ? throw new InvalidOperationException("map read failed") : Point;
    }
    public sealed class RunManager
    {
        public static RunManager Instance { get; } = new();
        public NetSession? NetService { get; set; } = new();
        public Action? debugAfterCombatRewardsOverride;
    }
    public sealed class NetSession
    {
        public NetGameType Type { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens
{
    using MegaCrit.Sts2.Core.Runs;

    public sealed class NRewardsScreen(IRunState? run, bool terminal)
    {
        private readonly IRunState? _runState = run;
        private readonly bool _isTerminal = terminal;
        public bool Visible { get; set; } = true;
    }
}
