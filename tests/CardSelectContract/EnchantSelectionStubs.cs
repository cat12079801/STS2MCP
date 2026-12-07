using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Runs;

namespace MegaCrit.Sts2.Core.Models
{
    public sealed record ModelId(string Entry);
    public sealed record EnchantmentModel(ModelId Id, int Amount);
}

namespace MegaCrit.Sts2.Core.Runs
{
    public enum GameMode { Standard, Blitz }
    public sealed class RunState
    {
        public GameMode GameMode { get; set; }
        public Player[] Players { get; set; } = [];
        public object? CurrentRoom { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Context
{
    public static class LocalContext
    {
        public static ulong? NetId { get; set; }
        public static Player? GetMe(RunState run) => GetMe(run.Players);
        public static Player? GetMe(IEnumerable<Player> players) => players.FirstOrDefault(player => player.NetId == NetId);
    }
}

namespace MegaCrit.Sts2.Core.Rooms
{
    public sealed class MerchantRoom;
}

namespace MegaCrit.Sts2.Core.Nodes.CommonUi
{
    public sealed class NConfirmButton : TestNode { public bool IsEnabled => true; }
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
            if (screen.LastCard is { } card)
                cards.Add(BuildCardInfo(new(card.Id)));
        }
        private static NBackButton GetCardSelectPreviewCancel(TestSelectScreen screen) => new();
        private static NConfirmButton GetCardSelectPreviewConfirm(TestSelectScreen screen) => new();
        private static NConfirmButton? GetCardSelectMainConfirm(NCardGridSelectionScreen screen) => null;
        private static IEnumerable<T> FindAll<T>(TestNode node) => [];
        private static object? GetLiveCombatStateForSelection() => null;
        private static Dictionary<string, object?> BuildChoiceSource(string screen, object? cards, RunState run)
            => throw new InvalidOperationException("The run is outside combat");
        private static Dictionary<string, object?> BuildDecisionContext(string screen, object? cards, RunState run,
            Dictionary<string, object?>? source) => new()
        {
            ["screen"] = screen,
            ["chooser_player_id"] = "1",
            ["selector"] = "FromDeckForEnchantment",
            ["opener"] = new Dictionary<string, object?> { ["id"] = "SELF_HELP_BOOK", ["method"] = "SelectAndEnchant" }
        };
    }
}
