using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace MegaCrit.Sts2.Core.Models
{
    public sealed record ModelId(string Entry) : IComparable<ModelId>
    {
        public int CompareTo(ModelId? other) => StringComparer.Ordinal.Compare(Entry, other?.Entry);
    }
    public sealed record EnchantmentModel(ModelId Id, int Amount);
    public abstract class RelicModel
    {
        public virtual Task AfterObtained() => Task.CompletedTask;
        public string? Title { get; set; }
        public string? DynamicDescription { get; set; }
    }
    public sealed record TestText(string Text);
    public class EventModel(ModelId id, TestText title)
    {
        public ModelId Id { get; } = id;
        public TestText Title { get; } = title;
        public EventModel CanonicalInstance { get; set; } = null!;
        public Player? Owner { get; set; }
        public bool IsFinished { get; set; }
        public Godot.Control? Node { get; set; }
        public string? Description { get; set; }
        private List<MegaCrit.Sts2.Core.Events.EventOption>? _currentOptions;
        public void SetOptions(params MegaCrit.Sts2.Core.Events.EventOption[] options) => _currentOptions = [.. options];
        public bool OptionsInitialized => _currentOptions != null;
    }
    public class AncientEventModel(ModelId id, TestText title) : EventModel(id, title);
}

namespace MegaCrit.Sts2.Core.Models.Events
{
    public sealed class CrystalSphere() : EventModel(new("CRYSTAL_SPHERE"), new("水晶玉"));
    public sealed class Pael() : EventModel(new("PAEL"), new("Pael"));
    public sealed class Tezcatara() : EventModel(new("TEZCATARA"), new("Tezcatara"));
    public sealed class Neow() : AncientEventModel(new("NEOW"), new("Neow"));
    public sealed class Tanx() : AncientEventModel(new("TANX"), new("Tanx"));
    public sealed class Darv() : AncientEventModel(new("DARV"), new("Darv"));
    public sealed class Vakuu() : AncientEventModel(new("VAKUU"), new("Vakuu"));
}

namespace MegaCrit.Sts2.Core.Models.Relics
{
    public sealed class DollysMirror : RelicModel;
    public sealed class PaelsTooth : RelicModel;
    public sealed class EmptyCage : RelicModel;
    public sealed class PreservedFog : RelicModel;
    public sealed class PreciseScissors : RelicModel;
    public sealed class PrecariousShears : RelicModel;
    public sealed class YummyCookie : RelicModel;
    public sealed class Pomander : RelicModel;
    public sealed class NewLeaf : RelicModel;
    public sealed class Astrolabe : RelicModel;
    public sealed class Claws : RelicModel;
}

namespace MegaCrit.Sts2.Core.Runs
{
    public enum GameMode { Standard, Blitz }
    public sealed class RunManager
    {
        public static RunManager Instance { get; } = new();
        public bool IsChangingRooms { get; set; }
        public NetService? NetService { get; set; } = new();
        public RunState? Run { get; set; }
        public RunState? DebugOnlyGetState() => Run;
    }
    public interface IRunState
    {
        GameMode GameMode { get; }
        bool IsCustomGame { get; }
        IReadOnlyList<Player> Players { get; }
        AbstractRoom? CurrentRoom { get; }
    }
    public sealed class RunState : IRunState
    {
        public GameMode GameMode { get; set; }
        public bool IsCustomGame { get; set; }
        public IReadOnlyList<Player> Players { get; set; } = [];
        public AbstractRoom? CurrentRoom { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Context
{
    public static class LocalContext
    {
        public static ulong? NetId { get; set; }
        public static Player? GetMe(IRunState run) => GetMe(run.Players);
        public static Player? GetMe(IEnumerable<Player> players) => players.FirstOrDefault(player => player.NetId == NetId);
    }
}

namespace MegaCrit.Sts2.Core.Rooms
{
    public record AbstractRoom;
    public sealed record MerchantRoom : AbstractRoom;
    public sealed record TreasureRoom : AbstractRoom;
    public sealed record RestSiteRoom : AbstractRoom
    {
        public IReadOnlyList<MegaCrit.Sts2.Core.Entities.RestSite.RestSiteOption> Options { get; set; } = [];
    }
    public sealed record EventRoom(MegaCrit.Sts2.Core.Models.EventModel CanonicalEvent,
        MegaCrit.Sts2.Core.Models.EventModel LocalMutableEvent) : AbstractRoom;
}

namespace MegaCrit.Sts2.Core.Entities.RestSite
{
    public sealed class SmithRestSiteOption
    {
        public void OnSelect() { }
    }

    public sealed class CookRestSiteOption
    {
        public void OnSelect() { }
    }
}

namespace Godot
{
    public struct Variant
    {
        public enum Type { Nil }
        public Type VariantType => Type.Nil;
        public string AsString() => "";
    }
}

namespace STS2_MCP
{
    public static partial class McpMod
    {
        internal sealed record StateAllowlistEntry(string Section, string Model, string DeclaringType, string Member,
            StateMemberKind Kind, string Key, StateValueConverter Converter, StateMarkdown Markdown, string Note);
        internal enum StateMemberKind { Field, AutoProperty, DataField }
        internal enum StateMarkdown { Always, Never, NonDefault, DiffersFromAmount }
        internal enum StateValueConverter
        {
            Bool, Int, NullableInt, Decimal, EnumName, CardUid, CardModelId, CardPlayCardUid, CreatureCombatId,
            CreatureCombatIds, KeywordNames, PowerRefs, SerializableCards, ModifierIds
        }

        private static string StripRichTextTags(string text) => text;
        private static List<TestSelectScreen> FindCardSelectPreviewContainers(NCardGridSelectionScreen screen)
            => screen is TestSelectScreen { Preview: true } preview ? [preview] : [];
        private static void AddPreviewCardsFromContainer(TestSelectScreen screen, List<Dictionary<string, object?>> cards)
        {
            foreach (var card in GetCardSelectSelection(screen) ?? [])
                cards.Add(BuildCardInfo(new(card.Id.Entry)));
        }
        private static NBackButton GetCardSelectPreviewCancel(TestSelectScreen screen) => new();
        private static NConfirmButton GetCardSelectPreviewConfirm(TestSelectScreen screen) => screen.PreviewConfirm ?? new();
        private static NConfirmButton? GetCardSelectMainConfirm(NCardGridSelectionScreen screen)
            => screen.GetNodeOrNull<NConfirmButton>("Confirm");
        private static List<T> FindAll<T>(TestNode node) where T : TestNode
        {
            var result = new List<T>();
            if (!node.Live)
                return result;
            if (node is T match)
                result.Add(match);
            foreach (var child in node.Children)
                result.AddRange(FindAll<T>(child));
            return result;
        }
        private static object? GetLiveCombatStateForSelection() => null;
        private static Dictionary<string, object?> BuildChoiceSource(string screen, object? cards, RunState run)
            => throw new InvalidOperationException("The run is outside combat");
        private static Dictionary<string, object?>? DeckDecision;
        private static Dictionary<string, object?> BuildDecisionContext(string screen, object? cards, RunState run,
            Dictionary<string, object?>? source) => DeckDecision ?? new()
        {
            ["screen"] = screen,
            ["chooser_player_id"] = "1",
            ["selector"] = "FromDeckForEnchantment",
            ["opener"] = new Dictionary<string, object?> { ["id"] = "SELF_HELP_BOOK", ["method"] = "SelectAndEnchant" }
        };
    }
}
