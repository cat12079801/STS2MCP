using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;

namespace HarmonyLib
{
    public sealed class Harmony(string id)
    {
        public void Patch(object? method, HarmonyMethod? prefix = null, HarmonyMethod? postfix = null) => _ = id;
        public void UnpatchAll(string owner) { }
    }
    public sealed class HarmonyMethod(Type type, string name)
    {
        public override string ToString() => type.Name + "." + name;
    }
    public static class AccessTools
    {
        public static object DeclaredMethod(Type type, string name) => (type, name);
    }
}

namespace Godot
{
    public class Node
    {
        public Node? Parent;
        public List<Node> Children { get; } = [];
        public Dictionary<string, Node> Named { get; } = [];
        public T? GetNodeOrNull<T>(string name) where T : Node => Named.GetValueOrDefault(name) as T;
        public Node? GetParent() => Parent;

        public T Add<T>(T child, string? name = null) where T : Node
        {
            child.Parent = this;
            Children.Add(child);
            if (name != null) Named.Add(name, child);
            return child;
        }
    }
    public class Control : Node
    {
        public bool Visible = true;
        public string? Text;
        public Variant Get(string key) => new(Text);
    }
    public readonly record struct Variant(string? Text)
    {
        public enum Type { Nil, String }
        public Type VariantType => Text == null ? Type.Nil : Type.String;
        public string AsString() => Text!;
    }
    public sealed class SceneTree { public Node Root { get; } = new(); }
    public static class Engine
    {
        private static readonly SceneTree Tree = new();
        public static object GetMainLoop() => Tree;
    }
    public static class GD
    {
        public static void PrintErr(string text) => throw new InvalidOperationException(text);
    }
    public readonly record struct Vector2I(int X, int Y);
}

namespace MegaCrit.Sts2.Core.Nodes.GodotExtensions
{
    public class NClickableControl : Control
    {
        public static class SignalName { public const string Released = "Released"; }
        public bool IsEnabled = true;
        public int Presses { get; private set; }
        public Action? OnClick;
        public void ForceClick()
        {
            Presses++;
            OnClick?.Invoke();
        }
        public void EmitSignal(string signal, NClickableControl control)
        {
            if (signal != SignalName.Released || !ReferenceEquals(this, control))
                throw new InvalidOperationException("Unexpected signal");
            ForceClick();
        }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.CommonUi { public class NProceedButton : NClickableControl; }
namespace MegaCrit.Sts2.Core.Entities.Players { public sealed record Player(ulong NetId); }
namespace MegaCrit.Sts2.Core.Multiplayer.Game { public enum NetGameType { None, Singleplayer, Host, Client, Replay } }
namespace MegaCrit.Sts2.Core.Combat
{
    public sealed class CombatManager
    {
        public static CombatManager Instance { get; } = new();
        public bool IsInProgress;
    }
}
namespace MegaCrit.Sts2.Core.Runs
{
    public enum GameMode { Standard, Blitz }
    public interface IRunState
    {
        GameMode GameMode { get; }
        bool IsCustomGame { get; }
        IReadOnlyList<object> Modifiers { get; }
        IReadOnlyList<Player> Players { get; }
        int CurrentActIndex { get; }
        int TotalFloor { get; }
        Rooms.AbstractRoom? CurrentRoom { get; }
    }
    public sealed class RunState : IRunState
    {
        public GameMode GameMode { get; set; }
        public bool IsCustomGame { get; set; }
        public IReadOnlyList<object> Modifiers { get; set; } = [];
        public IReadOnlyList<Player> Players { get; set; } = [new(1234)];
        public int CurrentActIndex { get; set; }
        public int TotalFloor { get; set; }
        public Rooms.AbstractRoom? CurrentRoom { get; set; }
    }
    public sealed class RunManager
    {
        public sealed class Net { public NetGameType Type = NetGameType.Singleplayer; }
        public static RunManager Instance { get; } = new();
        public Net NetService { get; set; } = new();
        public bool IsChangingRooms;
        public RunState? Run;
        public RunState? DebugOnlyGetState() => Run;
    }
}
namespace MegaCrit.Sts2.Core.Models
{
    public sealed record ModelId(string Entry);
    public class EventModel(string id) { public ModelId Id { get; } = new(id); }
}
namespace MegaCrit.Sts2.Core.Models.Events
{
    public sealed class CrystalSphere() : EventModel("CRYSTAL_SPHERE");
    public sealed class FakeMerchant() : EventModel("FAKE_MERCHANT");
}
namespace MegaCrit.Sts2.Core.Rooms
{
    public abstract class AbstractRoom;
    public sealed class EventRoom(Models.EventModel model) : AbstractRoom { public Models.EventModel CanonicalEvent { get; } = model; }
    public sealed class RestSiteRoom : AbstractRoom;
    public sealed class MerchantRoom : AbstractRoom;
    public sealed class CombatRoom : AbstractRoom;
}
namespace MegaCrit.Sts2.Core.Context
{
    public static class LocalContext
    {
        public static Func<IRunState, Player?> ReadPlayer = run => run.Players.FirstOrDefault();
        public static Player? GetMe(IRunState run) => ReadPlayer(run);
    }
}
namespace MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent
{
    public abstract record CrystalSphereItem(Vector2I Position, Vector2I Size, bool IsGood);
    public sealed record CrystalSphereGold(Vector2I Position, Vector2I Size) : CrystalSphereItem(Position, Size, true);
    public sealed record CrystalSphereCurse(Vector2I Position, Vector2I Size) : CrystalSphereItem(Position, Size, false);
    public sealed class CrystalSphereMinigame(Player owner)
    {
        public enum CrystalSphereToolType { None, Small, Big }
        public Player Owner { get; } = owner;
        public CrystalSphereToolType CrystalSphereTool { get; set; } = CrystalSphereToolType.Big;
        public Vector2I GridSize { get; set; } = new(3, 2);
        public int DivinationCount { get; set; } = 2;
        public IEnumerable<CrystalSphereItem> Items => throw new InvalidOperationException("Read the hidden item list");
        public object Rng => throw new InvalidOperationException("Read the RNG");
        public Task CellClicked(CrystalSphereCell cell) => throw new InvalidOperationException("Use the fixture's UI boundary");
    }
    public sealed class CrystalSphereCell(int x, int y, bool hidden)
    {
        private CrystalSphereItem? _item;
        public int X { get; } = x;
        public int Y { get; } = y;
        public bool IsHidden { get; set; } = hidden;
        public bool IsHighlighted { get; set; }
        public bool IsHovered { get; set; }
        public CrystalSphereItem? Item
        {
            get => !IsHidden ? _item : throw new InvalidOperationException("Read a hidden cell's item");
            set => _item = value;
        }
    }
}
namespace MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere
{
    public sealed class NCrystalSphereScreen(CrystalSphereMinigame? model) : Control, IOverlayScreen
    {
        private readonly CrystalSphereMinigame? _entity = model;
        public CrystalSphereMinigame Model => _entity!;
    }
    public sealed class NCrystalSphereCell(CrystalSphereCell model) : NClickableControl
    {
        public CrystalSphereCell Entity { get; } = model;
    }
}
namespace MegaCrit.Sts2.Core.Nodes.Screens.Overlays
{
    public interface IOverlayScreen;
    public sealed class NOverlayStack
    {
        private readonly List<IOverlayScreen> _overlays = [];
        public static NOverlayStack Instance { get; } = new();
        public IOverlayScreen? Peek() => _overlays.LastOrDefault();
        public void Push(IOverlayScreen screen) => _overlays.Add(screen);
        public void Remove(IOverlayScreen screen) => _overlays.Remove(screen);
        public void Clear() => _overlays.Clear();
    }
}
namespace MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext
{
    public sealed class ActiveScreenContext
    {
        public static ActiveScreenContext Instance { get; } = new();
        public bool Blocked;
        public bool IsCurrent(IOverlayScreen screen) => !Blocked && ReferenceEquals(screen, NOverlayStack.Instance.Peek());
    }
}
namespace MegaCrit.Sts2.Core.Nodes.Screens
{
    public sealed class NRewardsScreen(IRunState? run = null, bool isTerminal = false) : Control, IOverlayScreen
    {
        private readonly IRunState _runState = run ?? RunManager.Instance.Run!;
        private readonly bool _isTerminal = isTerminal;
        public override string ToString() => $"{_runState.TotalFloor}/{_isTerminal}";
    }
}
namespace MegaCrit.Sts2.Core.Nodes.Screens.CardSelection
{
    public sealed class NCardRewardSelectionScreen : Control, IOverlayScreen
    {
        private readonly List<object> _options = [new()];
        private readonly List<Entities.CardRewardAlternatives.CardRewardAlternative> _extraOptions =
            [new("Skip", Entities.Rewards.PostAlternateCardRewardAction.EndSelectionAndDoNotCompleteReward)];
        internal int OptionCount => _options.Count + _extraOptions.Count;
    }
}
namespace MegaCrit.Sts2.Core.Nodes.Screens.Map { public sealed class NMapScreen; }
namespace MegaCrit.Sts2.Core.Entities.Rewards
{
    public enum PostAlternateCardRewardAction { EndSelectionAndDoNotCompleteReward, CompleteReward }
}
namespace MegaCrit.Sts2.Core.Entities.CardRewardAlternatives
{
    public sealed record CardRewardAlternative(string OptionId, Entities.Rewards.PostAlternateCardRewardAction AfterSelected);
}
namespace MegaCrit.Sts2.Core.Rewards
{
    using Nodes.Screens.CardSelection;
    public class Reward;
    public sealed class CardReward : Reward
    {
        private NCardRewardSelectionScreen? _currentlyShownScreen;
        public void SetScreen(NCardRewardSelectionScreen screen) => _currentlyShownScreen = screen;
        public NCardRewardSelectionScreen? Screen => _currentlyShownScreen;
    }
}
namespace MegaCrit.Sts2.Core.Nodes.Rewards
{
    using MegaCrit.Sts2.Core.Rewards;
    public sealed class NRewardButton(Reward reward) : NClickableControl { public Reward? Reward { get; } = reward; }
}
