using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace MegaCrit.Sts2.Core.Localization
{
    public sealed record LocString(string Text, bool FailFormatting = false)
    {
        public string GetFormattedText() => FailFormatting ? throw new FormatException("本文の整形に失敗") : Text;
    }
}

namespace MegaCrit.Sts2.Core.Models
{
    public sealed class CharacterModel
    {
        public LocString Title { get; } = new("キャラクター");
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

namespace MegaCrit.Sts2.Core.Localization.DynamicVars
{
    public sealed record DynamicVar(int IntValue);

    public sealed class DynamicVarSet : Dictionary<string, DynamicVar>
    {
        public DynamicVar Cards => this["Cards"];
    }
}

namespace MegaCrit.Sts2.Core.Models.Events
{
    public sealed class SelfHelpBook() : EventModel(new("SELF_HELP_BOOK"), new("自己啓発本"));
    public sealed class StoneOfAllTime() : EventModel(new("STONE_OF_ALL_TIME"), new("万古の石"));
    public sealed class Symbiote() : EventModel(new("SYMBIOTE"), new("共生体"));
    public sealed class SapphireSeed() : EventModel(new("SAPPHIRE_SEED"), new("サファイアの種"));
    public sealed class WoodCarvings() : EventModel(new("WOOD_CARVINGS"), new("木彫り"));
    public sealed class SpiralingWhirlpool() : EventModel(new("SPIRALING_WHIRLPOOL"), new("らせんの渦巻き"));
    public sealed class WaterloggedScriptorium() : EventModel(new("WATERLOGGED_SCRIPTORIUM"), new("水浸しの写字室"));
    public sealed class FieldOfManSizedHoles() : EventModel(new("FIELD_OF_MAN_SIZED_HOLES"), new("人型の穴"));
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
        public IEnumerable<object> HoverTips => [];
    }
}

namespace MegaCrit.Sts2.Core.Nodes.GodotExtensions
{
    public sealed class NClickableControl
    {
        public bool Visible => true;
        public bool IsEnabled => true;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Events
{
    public sealed record NEventOptionButton(EventOption Option)
    {
        public EventModel? Event { get; set; }
        public bool Visible { get; set; } = true;
        public bool IsEnabled { get; set; } = true;
    }
    public sealed class NAncientEventLayout
    {
        public T? GetNodeOrNull<T>(string path) where T : class => null;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Rooms
{
    public sealed class NEventRoom
    {
        public static NEventRoom? Instance { get; set; }
        public NEventOptionButton[] Buttons { get; set; } = [];
    }
}

namespace MegaCrit.Sts2.Core.Context
{
    public static class LocalContext
    {
        public static bool IsMe(Player player) => true;
    }
}

namespace MegaCrit.Sts2.Core.Runs
{
    public enum GameMode { Standard, Blitz }

    public sealed class RunState
    {
        public IReadOnlyList<Player> Players { get; } = [];
        public MegaCrit.Sts2.Core.Rooms.EventRoom? CurrentRoom { get; set; }
        public GameMode GameMode { get; set; }
    }

    public sealed class RunManager
    {
        public static RunManager Instance { get; } = new();
        public bool IsChangingRooms { get; set; }
        public EventSynchronizer EventSynchronizer { get; } = new();
    }

    public sealed class EventSynchronizer
    {
        public bool IsShared => false;
        public uint? GetPlayerVote(Player player) => null;
    }
}

namespace STS2_MCP
{
    public enum PileType { Deck }

    public static partial class McpMod
    {
        private static T? FindFirst<T>(NEventRoom room) where T : class => null;
        private static List<T> FindAll<T>(NEventRoom room) => room.Buttons.OfType<T>().ToList();
        private static bool IsNodeVisible(NEventOptionButton button) => button.Visible;
        private static List<Dictionary<string, object?>> BuildHoverTips(IEnumerable<object> tips) => [];
        private static List<Dictionary<string, object?>> BuildAllPlayersState(RunState runState) => [];
        private static Dictionary<string, object?> BuildCardInfo(CardModel card, PileType pile)
            => new() { ["id"] = card.Id.Entry, ["upgrade_level"] = card.UpgradeLevel };
        private static void AttachAllowlistedState(Dictionary<string, object?> row, string section, CardModel card, string context) { }
    }
}
