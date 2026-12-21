using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Nodes.TreasureRooms;

namespace Godot
{
    internal class Control
    {
        internal enum MouseFilterEnum { Stop, Pass, Ignore }
    }

    internal static class Time
    {
        public static ulong Ticks { get; set; } = 1_000;
        public static ulong GetTicksMsec() => Ticks;
    }
}

namespace MegaCrit.Sts2.Core.Context { }

namespace MegaCrit.Sts2.Core.Nodes
{
    internal sealed class NRun
    {
        public static NRun? Instance { get; set; }
        public NTreasureRoom? TreasureRoom { get; set; }
        public NEventRoom? EventRoom { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Rooms
{
    internal sealed class TreasureRoom
    {
        private IRunState? _runState;
        public void CompleteEntry(IRunState runState) => _runState = runState;
        public bool IsInitialized => _runState != null;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.CommonUi
{
    internal sealed class NModalContainer
    {
        public static NModalContainer? Instance { get; set; } = new();
        public object? OpenModal { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Rooms
{
    internal sealed class NTreasureRoom(TreasureRoom room) : ShopNode
    {
        private TreasureRoom _room = room;
        private bool _isRelicCollectionOpen;
        public TreasureRoom Room => _room;
        public bool CollectionOpen { get => _isRelicCollectionOpen; set => _isRelicCollectionOpen = value; }
        public NTreasureButton? Chest { get; set; } = new() { IsEnabled = true };
        public NProceedButton ProceedButton { get; } = new();
        public NTreasureRoomRelicCollection Collection { get; } = new();
        public T? GetNodeOrNull<T>(string path) where T : ShopNode => path switch
        {
            "%Chest" => Chest as T,
            "%RelicCollection" => Collection as T,
            _ => null
        };
    }
}

namespace MegaCrit.Sts2.Core.Nodes.TreasureRooms
{
    internal sealed class NTreasureButton : NButton;
}

namespace MegaCrit.Sts2.Core.Models
{
    internal record RelicModel(string Entry) : STS2_MCP.McpMod.ShopModel(Entry);
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic
{
    internal sealed class NTreasureRoomRelicCollection : ShopNode
    {
        private ulong _openedTicks;
        private bool _isEmptyChest;
        public ulong OpenedTicks { get => _openedTicks; set => _openedTicks = value; }
        public bool Empty { get => _isEmptyChest; set => _isEmptyChest = value; }
        public List<NTreasureRoomRelicHolder> HoldersInUse { get; } = [];
        public TaskCompletionSource Completion { get; } = new();
        public Task RelicPickingFinished() => Completion.Task;
    }

    internal sealed class NTreasureRoomRelicHolder : NButton
    {
        public int Index { get; set; }
        public RelicNode? Relic { get; set; }
        public Godot.Control.MouseFilterEnum MouseFilter { get; set; }
    }

    internal sealed class RelicNode(RelicModel model) : ShopNode
    {
        public RelicModel Model { get; } = model;
    }
}

namespace MegaCrit.Sts2.Core.Multiplayer.Game
{
    internal sealed class TreasureRoomRelicSynchronizer
    {
        private int _currentRound;
        private int _rounds;
        public int Round { get => _currentRound; set => _currentRound = value; }
        public int Rounds { get => _rounds; set => _rounds = value; }
        public IReadOnlyList<RelicModel>? Relics { get; set; }
        public int CandidateReads { get; private set; }
        public bool FailCandidateRead { get; set; }
        public IReadOnlyList<RelicModel>? CurrentRelics
        {
            get
            {
                CandidateReads++;
                return FailCandidateRead ? throw new InvalidOperationException("Candidate read failed") : Relics;
            }
        }
        public Dictionary<ulong, PlayerVote> Votes { get; } = [];
        public PlayerVote? GetPlayerVote(Player player) => Votes.GetValueOrDefault(player.NetId);
        public sealed record PlayerVote(bool voteReceived, int? index);
    }
}

namespace STS2_MCP
{
    public static partial class McpMod
    {
        // The separate CrystalSphereContract runs the actual sphere reward branch.
        private static Dictionary<string, object?>? TryProceedFromCrystalSphereRewards(
            Dictionary<string, System.Text.Json.JsonElement> data) => null;
        private static Dictionary<string, object?> ExecuteRewardPotionProceed(
            Dictionary<string, System.Text.Json.JsonElement> data) => Error("no matching potion exchange in this fixture");

        private static bool MapVisible { get; set; }
        private static bool FtueVisible { get; set; }
        private static bool IsMapScreenOpenOrVisible() => MapVisible;
        private static bool IsAnyFtueVisible(ShopNode root) => FtueVisible;
        private static bool IsNodeVisible(ShopNode? node) => IsLiveNode(node) && node!.VisibleInTree;
        private static object[] BuildAllPlayersState(RunState runState) => [];

        // The localized detail formatter is covered with actual game models in PatchTargetsContract.
        // Identification, readiness, formatting of this screen and dispatch all use production code.
        private static Dictionary<string, object?> BuildRelicCandidate(RelicModel relic, int index, string section)
            => new() { ["id"] = relic.Id.Entry, ["index"] = index, ["name"] = relic.Id.Entry, ["description"] = "" };
    }
}
