global using MegaCrit.Sts2.Core.Multiplayer.Game;

using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace MegaCrit.Sts2.Core.Localization
{
    public sealed record LocString(string Text, bool FailFormatting = false)
    {
        public LocString(string table, string key) : this(key) { LocTable = table; LocEntryKey = key; }
        public string LocTable { get; init; } = "events";
        public string LocEntryKey { get; init; } = "";
        public string? RawText { get; init; }
        public Dictionary<string, object> Variables { get; } = new();
        public string GetFormattedText() => FailFormatting ? throw new FormatException("本文の整形に失敗") : Text;
        public string GetRawText() => RawText ?? Text;
        public void Add(DynamicVar variable) => Variables[variable.Name] = variable;
        public void Add(string name, string value) => Variables[name] = value;
    }
}

namespace MegaCrit.Sts2.Core.Models
{
    public sealed class CharacterModel
    {
        public LocString Title { get; } = new("キャラクター");
        public CardPoolModel CardPool { get; set; } = new();
    }

    public class EventModel(ModelId id, LocString title)
    {
        public const int RngSeed = 1791;
        private EventModel? _canonicalInstance;
        private IReadOnlyList<EventOption>? _currentOptions;
        private DynamicVarSet? _dynamicVars;

        public ModelId Id { get; } = id;
        public LocString Title { get; } = title;
        public EventModel CanonicalInstance { get => _canonicalInstance ?? this; set => _canonicalInstance = value; }
        public LocString InitialDescription { get; } = new("初期ページのテンプレート");
        public LocString? Description { get; set; }
        public Player? Owner { get; set; }
        public object? Node { get; set; }
        public Random Rng { get; } = new(RngSeed);
        public bool IsFinished { get; set; }
        public bool HasInitializedOptions => _currentOptions != null;
        public bool HasInitializedVars => _dynamicVars != null;
        public DynamicVarSet DynamicVars => _dynamicVars ??= new() { ["PushVigorousAmount"] = new(8), ["Cards"] = new(2) };
        public void SetDynamicVars(DynamicVarSet vars) => _dynamicVars = vars;
        public IReadOnlyList<EventOption> CurrentOptions
        {
            get => _currentOptions ??= [];
            set => _currentOptions = value;
        }
    }

    public class AncientEventModel(ModelId id, LocString title) : EventModel(id, title);
}

namespace Godot
{
    public class Control
    {
        public enum MouseFilterEnum { Stop, Pass, Ignore }
        public MouseFilterEnum MouseFilter { get; set; }
        public bool Visible { get; set; } = true;
        public bool AncestorsVisible { get; set; } = true;
    }
}

namespace MegaCrit.Sts2.Core.Entities.Ancients
{
    public sealed class AncientDialogueLine;
}

namespace MegaCrit.Sts2.Core.Localization.DynamicVars
{
    public class DynamicVar(int intValue)
    {
        public int IntValue { get; } = intValue;
        public virtual decimal BaseValue => IntValue;
        public string Name { get; init; } = "";
    }
    public sealed class StringVar(string stringValue) : DynamicVar(0) { public string StringValue => stringValue; }
    public sealed class MaxHpVar(decimal amount) : DynamicVar((int)amount)
    {
        public override decimal BaseValue => amount;
    }
    public sealed class EnergyVar(int amount) : DynamicVar(amount)
    {
        public string? ColorPrefix { get; set; }
        public object Clone() => MemberwiseClone();
    }

    public sealed class DynamicVarSet : Dictionary<string, DynamicVar>
    {
        public DynamicVarSet() { }
        public DynamicVarSet(IEnumerable<DynamicVar> values) : base(values.ToDictionary(value => value.Name)) { }
        public DynamicVar Cards => this["Cards"];
    }
}

namespace MegaCrit.Sts2.Core.Models.Events
{
    public sealed class Neow() : AncientEventModel(new("NEOW"), new("ネオー"));
    public sealed class Darv() : AncientEventModel(new("DARV"), new("ダーヴ"));
    public sealed class Vakuu() : AncientEventModel(new("VAKUU"), new("ヴァクー"));
    public sealed class CrystalSphere() : EventModel(new("CRYSTAL_SPHERE"), new("水晶玉"));
    public sealed class SelfHelpBook() : EventModel(new("SELF_HELP_BOOK"), new("自己啓発本"));
    public sealed class StoneOfAllTime() : EventModel(new("STONE_OF_ALL_TIME"), new("万古の石"));
    public sealed class SpiralingWhirlpool() : EventModel(new("SPIRALING_WHIRLPOOL"), new("らせんの渦巻き"));
    public sealed class WaterloggedScriptorium() : EventModel(new("WATERLOGGED_SCRIPTORIUM"), new("水浸しの写字室"));
    public sealed class GraveOfTheForgotten() : EventModel(new("GRAVE_OF_THE_FORGOTTEN"), new("忘れられし者の墓"));
}

namespace MegaCrit.Sts2.Core.Rooms
{
    public abstract class AbstractRoom;

    public sealed class EventRoom(EventModel canonical, EventModel local) : AbstractRoom
    {
        public EventModel CanonicalEvent { get; } = canonical;
        public bool FailLocalRead { get; set; }
        public EventModel LocalEvent { get; set; } = local;
        public EventModel LocalMutableEvent => FailLocalRead ? throw new InvalidOperationException("ローカル個体が未準備") : LocalEvent;
    }
}

namespace MegaCrit.Sts2.Core.Events
{
    public sealed record EventOption(LocString Title, LocString Description, bool IsProceed = false)
    {
        public string TextKey { get; init; } = "";
        public bool IsLocked { get; init; }
        public bool WasChosen { get; set; }
        public RelicModel? Relic { get; init; }
        public IEnumerable<MegaCrit.Sts2.Core.HoverTips.IHoverTip> HoverTips { get; init; } = [];
        public Func<Player, bool>? WillKillPlayer { get; init; }
    }
}

namespace MegaCrit.Sts2.Core.HoverTips
{
    public sealed record CardHoverTip(CardModel Card) : IHoverTip
    {
        public string Id => "CARD." + Card.Id.Entry + (Card.IsUpgraded ? "+" : "");
        public AbstractModel CanonicalModel => Card;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.GodotExtensions
{
    public sealed class NClickableControl : Godot.Control
    {
        public bool IsEnabled { get; set; } = true;
        public int Clicks { get; private set; }
        public Action? Released { get; set; }
        public void ForceClick()
        {
            Clicks++;
            Released?.Invoke();
        }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Events
{
    public sealed record NEventOptionButton(EventOption Option)
    {
        private int Index { get; set; }
        public void SetIndex(int index) => Index = index;
        public EventModel? Event { get; set; }
        public bool Visible { get; set; } = true;
        public bool IsEnabled { get; set; } = true;
        public Godot.Control.MouseFilterEnum MouseFilter { get; set; } = Godot.Control.MouseFilterEnum.Stop;
        public int Clicks { get; private set; }
        public void ForceClick() => Clicks++;
    }
    public class NEventLayout : Godot.Control
    {
        public IEnumerable<NEventOptionButton> OptionButtons { get; set; } = [];
    }
    public sealed class NAncientEventLayout : NEventLayout
    {
        private List<MegaCrit.Sts2.Core.Entities.Ancients.AncientDialogueLine>? _dialogue = [];
        private int _currentDialogueLine;

        public NClickableControl? Hitbox { get; set; } = new() { Visible = false, IsEnabled = false };
        public T? GetNodeOrNull<T>(string path) where T : class => path == "%DialogueHitbox" ? Hitbox as T : null;

        public void SetDialogue(int count, int index = 0)
        {
            _dialogue = Enumerable.Range(0, count)
                .Select(_ => new MegaCrit.Sts2.Core.Entities.Ancients.AncientDialogueLine()).ToList();
            SetLine(index);
        }

        public void SetLine(int index)
        {
            _currentDialogueLine = index;
            if (Hitbox is { } hitbox)
                hitbox.Visible = hitbox.IsEnabled = _currentDialogueLine < _dialogue!.Count - 1;
        }

        public void BreakDialogueRead() => _dialogue = null;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Rooms
{
    public sealed class NEventRoom
    {
        public static NEventRoom? Instance { get; set; }
        public NEventOptionButton[] Buttons { get; set; } = [];
        public NEventLayout? Layout { get; set; }
        public NAncientEventLayout? DiscoveredAncientLayout { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext
{
    public sealed class ActiveScreenContext
    {
        public static ActiveScreenContext Instance { get; } = new();
        public NEventRoom? Current { get; set; }
        public bool IsCurrent(NEventRoom room) => ReferenceEquals(Current, room);
    }
}

namespace MegaCrit.Sts2.Core.Context
{
    public static class LocalContext
    {
        public static bool IsMe(Player player) => true;
    }
}

namespace MegaCrit.Sts2.Core.Multiplayer.Game
{
    public enum NetGameType { None, Singleplayer, Host, Client, Replay }

    public static class NetGameTypeExtensions
    {
        public static bool IsMultiplayer(this NetGameType type) => type is NetGameType.Host or NetGameType.Client;
    }
}

namespace MegaCrit.Sts2.Core.Runs
{
    public enum GameMode { Standard, Daily, Dread, Blitz }

    public interface IRunState
    {
        GameMode GameMode { get; }
        bool IsCustomGame { get; }
        IReadOnlyList<AbstractModel> Modifiers { get; }
        IReadOnlyList<Player> Players { get; }
    }

    public sealed class RunState : IRunState
    {
        public IReadOnlyList<Player> Players { get; set; } = [];
        public IReadOnlyList<AbstractModel> RunModels { get; set; } = [];
        public IReadOnlyList<AbstractModel> BadgeModels { get; set; } = [];
        public IReadOnlyList<AbstractModel> Modifiers { get; set; } = [];
        public AbstractModel? Dominion { get; set; }
        public int CurrentActIndex { get; set; }
        public int CardMultiplayerConstraint => 0;
        public MegaCrit.Sts2.Core.Rooms.EventRoom? CurrentRoom { get; set; }
        public GameMode GameMode { get; set; }
        public bool IsCustomGame { get; set; }
        public IEnumerable<AbstractModel> IterateHookListeners(object? combatState)
        {
            foreach (var subscriber in STS2_MCP.McpMod.RunSubscribers) yield return subscriber();
            throw new InvalidOperationException("Do not invoke the game listener iterator or its subscribers.");
        }
    }

    public sealed class RunManager
    {
        public static RunManager Instance { get; } = new();
        public bool IsChangingRooms { get; set; }
        public EventSynchronizer EventSynchronizer { get; } = new();
        public NetSession NetService { get; set; } = new() { Type = MegaCrit.Sts2.Core.Multiplayer.Game.NetGameType.Singleplayer };
    }

    public sealed class NetSession
    {
        public MegaCrit.Sts2.Core.Multiplayer.Game.NetGameType Type { get; set; }
    }

    public sealed class EventSynchronizer
    {
        public bool IsShared => false;
        public uint? GetPlayerVote(Player player) => null;
    }
}

namespace STS2_MCP
{
    internal sealed partial class HeadlessRunView
    {
        internal NEventRoom EventUi => throw new InvalidOperationException("Headless event UI is unavailable in this contract");
    }

    public static partial class McpMod
    {
        private static List<NEventOptionButton> HeadlessEventButtons(EventRoom room) =>
            throw new InvalidOperationException("Headless event buttons are unavailable in this contract");
        private static void AttachHeadlessRoomInput(Dictionary<string, object?> state, EventRoom room,
            List<Dictionary<string, object?>> options) =>
            throw new InvalidOperationException("Headless room input is unavailable in this contract");

        // Standard-solo DARV is covered by CardSelectContract using the real observer.
        private sealed class RoomInputObservation
        {
            internal NClickableControl? Dialogue => throw new InvalidOperationException();
            internal NClickableControl? OptionAt(int index) => throw new InvalidOperationException();
            internal Dictionary<string, object?> ToState() => throw new InvalidOperationException();
        }
        private static RoomInputObservation? ObserveCurrentDarvInput() => null;
        private static RoomInputObservation? ObserveRoomInput(RunState run, EventRoom room, Player? player) => null;
        // Exercised by CrystalSphereContract.
        private static void AttachClosedRoomRewards(Dictionary<string, object?> state, EventRoom room, RunState run) { }
        private static Dictionary<string, object?> RoomInputUnavailable(RoomInputObservation observation) =>
            throw new InvalidOperationException();

        private static T? FindFirst<T>(NEventRoom room) where T : class => (room.DiscoveredAncientLayout ?? room.Layout) as T;
        private static List<T> FindAll<T>(NEventRoom room) => room.Buttons.OfType<T>().ToList();
        private static bool IsNodeVisible(NEventOptionButton button) => button.Visible;
        private static bool IsNodeVisible(Godot.Control node) => node.Visible && node.AncestorsVisible;
        private static Dictionary<string, object?> Error(string message) => new() { ["status"] = "error", ["error"] = message };
        private static List<Dictionary<string, object?>> BuildAllPlayersState(RunState runState) => [];
        private static Dictionary<string, object?> BuildCardInfo(CardModel card, PileType pile)
            => new()
            {
                ["id"] = card.Id.Entry, ["name"] = card.Title, ["upgrade_level"] = card.UpgradeLevel,
                ["max_upgrade_level"] = card.MaxUpgradeLevel, ["is_upgradable"] = card.IsUpgradable,
                ["description"] = card.GetDescriptionForPile(pile), ["cost"] = "1", ["star_cost"] = card.StarCost,
                ["is_upgraded"] = card.IsUpgraded,
                ["keywords"] = new List<Dictionary<string, object?>>(), ["type"] = card.Type.ToString()
            };
        private static readonly System.Reflection.MethodInfo ShallowCloneMethod =
            typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic)!;
        private static CardModel CreateIsolatedMutableClone(CardModel card) => card.ToMutable();
        // The numbers it writes are checked against the real cards by PatchTargetsContract.
        private static void HeadlessRefreshCardPreview(CardModel card)
        {
            if (card.FailDisplayRefresh) throw new InvalidOperationException("cannot refresh the display");
        }
        private static string GetCostDisplay(CardModel card) => card.ReadCost();
        private static string? GetStarCostDisplay(CardModel card) => card.StarCost;
        private static void AttachAllowlistedState(Dictionary<string, object?> row, string section, CardModel card, string context) { }
        private static string[] GetDeckCombatUids(CardModel card) => throw new InvalidOperationException("event deck outside combat");
    }
}
