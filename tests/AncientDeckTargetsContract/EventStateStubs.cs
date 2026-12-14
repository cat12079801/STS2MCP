using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace MegaCrit.Sts2.Core.Localization
{
    public sealed record LocString(string Text, bool FailFormatting = false)
    {
        public Dictionary<string, object> Variables { get; } = new();
        public string GetFormattedText() => FailFormatting ? throw new FormatException("本文の整形に失敗") : Text;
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
        private readonly EventModel? _canonicalInstance;
        private IReadOnlyList<EventOption>? _currentOptions;
        private DynamicVarSet? _dynamicVars;

        public ModelId Id { get; } = id;
        public LocString Title { get; } = title;
        public EventModel CanonicalInstance { get => _canonicalInstance ?? this; init => _canonicalInstance = value; }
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

    public sealed class AncientEventModel(ModelId id, LocString title) : EventModel(id, title);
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
    public record DynamicVar(int IntValue) { public decimal BaseValue => IntValue; }
    public sealed record StringVar(string StringValue) : DynamicVar(0);

    public sealed class DynamicVarSet : Dictionary<string, DynamicVar>
    {
        public DynamicVar Cards => this["Cards"];
    }
}

namespace MegaCrit.Sts2.Core.Models.Events
{
    public sealed class SelfHelpBook() : EventModel(new("SELF_HELP_BOOK"), new("自己啓発本"));
    public sealed class StoneOfAllTime() : EventModel(new("STONE_OF_ALL_TIME"), new("万古の石"));
    public sealed class SpiralingWhirlpool() : EventModel(new("SPIRALING_WHIRLPOOL"), new("らせんの渦巻き"));
    public sealed class WaterloggedScriptorium() : EventModel(new("WATERLOGGED_SCRIPTORIUM"), new("水浸しの写字室"));
    public sealed class GraveOfTheForgotten() : EventModel(new("GRAVE_OF_THE_FORGOTTEN"), new("忘れられし者の墓"));
}

namespace MegaCrit.Sts2.Core.Rooms
{
    public sealed class EventRoom(EventModel canonical, EventModel local)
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
        public RelicModel? Relic => null;
        public IEnumerable<object> HoverTips { get; init; } = [];
        public Func<Player, bool>? WillKillPlayer { get; init; }
    }
}

namespace MegaCrit.Sts2.Core.HoverTips
{
    public sealed record CardHoverTip(CardModel Card);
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
        public Godot.Control.MouseFilterEnum MouseFilter { get; set; }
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

namespace MegaCrit.Sts2.Core.Context
{
    public static class LocalContext
    {
        public static bool IsMe(Player player) => true;
    }
}

namespace MegaCrit.Sts2.Core.Multiplayer.Game
{
    public enum NetGameType { Singleplayer, Host }
}

namespace MegaCrit.Sts2.Core.Runs
{
    public enum GameMode { Standard, Blitz }

    public sealed class RunState
    {
        public IReadOnlyList<Player> Players { get; set; } = [];
        public IReadOnlyList<AbstractModel> RunModels { get; } = [];
        public IReadOnlyList<AbstractModel> BadgeModels { get; } = [];
        public IReadOnlyList<AbstractModel> Modifiers { get; } = [];
        public AbstractModel? Dominion { get; set; }
        public int CurrentActIndex { get; set; }
        public int CardMultiplayerConstraint => 0;
        public MegaCrit.Sts2.Core.Rooms.EventRoom? CurrentRoom { get; set; }
        public GameMode GameMode { get; set; }
        public bool IsCustomGame { get; set; }
    }

    public sealed class RunManager
    {
        public static RunManager Instance { get; } = new();
        public bool IsChangingRooms { get; set; }
        public EventSynchronizer EventSynchronizer { get; } = new();
        public NetSession NetService { get; } = new();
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
    public static partial class McpMod
    {
        private static T? FindFirst<T>(NEventRoom room) where T : class => (room.DiscoveredAncientLayout ?? room.Layout) as T;
        private static List<T> FindAll<T>(NEventRoom room) => room.Buttons.OfType<T>().ToList();
        private static bool IsNodeVisible(NEventOptionButton button) => button.Visible;
        private static bool IsNodeVisible(Godot.Control node) => node.Visible && node.AncestorsVisible;
        private static Dictionary<string, object?> Error(string message) => new() { ["status"] = "error", ["error"] = message };
        private static List<Dictionary<string, object?>> BuildHoverTips(IEnumerable<object> tips, bool strict = false) => [];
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
        private static string GetCostDisplay(CardModel card) => card.ReadCost();
        private static string? GetStarCostDisplay(CardModel card) => card.StarCost;
        private static void AttachAllowlistedState(Dictionary<string, object?> row, string section, CardModel card, string context) { }
    }
}
