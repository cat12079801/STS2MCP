using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Localization;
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
        private readonly EventModel? _canonicalInstance;

        public ModelId Id { get; } = id;
        public LocString Title { get; } = title;
        public EventModel CanonicalInstance { get => _canonicalInstance ?? this; init => _canonicalInstance = value; }
        public LocString InitialDescription { get; } = new("初期ページのテンプレート");
        public LocString? Description { get; set; }
        public IReadOnlyList<EventOption> CurrentOptions { get; } = [];
    }

    public sealed class AncientEventModel(ModelId id, LocString title) : EventModel(id, title);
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
        public bool IsLocked => false;
        public bool WasChosen => false;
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
    public sealed record NEventOptionButton(EventOption Option);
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
    public sealed class RunState
    {
        public IReadOnlyList<Player> Players { get; } = [];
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
    public static partial class McpMod
    {
        private static T? FindFirst<T>(NEventRoom room) where T : class => null;
        private static List<T> FindAll<T>(NEventRoom room) => room.Buttons.OfType<T>().ToList();
        private static bool IsNodeVisible(NEventOptionButton button) => true;
        private static List<Dictionary<string, object?>> BuildHoverTips(IEnumerable<object> tips) => [];
        private static List<Dictionary<string, object?>> BuildAllPlayersState(RunState runState) => [];
    }
}
