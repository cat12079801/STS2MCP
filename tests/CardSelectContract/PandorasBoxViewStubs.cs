global using Node = MegaCrit.Sts2.Core.Nodes.Cards.TestNode;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;

namespace MegaCrit.Sts2.Core.Entities.Cards
{
    public struct CardPileAddResult { public CardModel? cardAdded; }
}

namespace MegaCrit.Sts2.Core.Localization
{
    public sealed record LocString(string LocTable, string LocEntryKey);
}

namespace MegaCrit.Sts2.Core.Nodes
{
    public sealed class NRun
    {
        public static NRun? Instance { get; set; }
        public NGlobalUi? GlobalUi { get; set; }
        public Node? CoveredRoot { get; set; }
        public MegaCrit.Sts2.Core.Nodes.Rooms.NEventRoom? EventRoom { get; set; }
        public MegaCrit.Sts2.Core.Nodes.Rooms.NRestSiteRoom? RestSiteRoom { get; set; }

        public bool IsBehindCapstone(Node node)
        {
            for (Node? current = node; current != null; current = current.Parent)
                if (ReferenceEquals(current, CoveredRoot))
                    return true;
            return false;
        }
    }

    public sealed class NGlobalUi
    {
        public NCapstoneContainer? CapstoneContainer => NCapstoneContainer.Instance;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.GodotExtensions
{
    public class NButton : NClickableControl;
}

namespace MegaCrit.Sts2.Core.Nodes.Screens
{
    public abstract class NCardsViewScreen : Control
    {
        protected LocString? _infoText;
        public void SetInfo(LocString? info) => _infoText = info;
    }

    public sealed class NSimpleCardsViewScreen : NCardsViewScreen
    {
        private readonly NButton _confirmButton = new();
        private List<CardPileAddResult>? _cardResults;
        public NButton Confirm => _confirmButton;
        public NCardGrid Grid { get; }
        public NSimpleCardsViewScreen(CardModel[] cards)
        {
            SetInfo(new("relics", "PANDORAS_BOX.infoText"));
            SetResults(cards);
            Grid = new(cards);
            AddChild(Grid);
            AddChild(Confirm);
        }

        public void SetResults(CardModel?[]? cards) =>
            _cardResults = cards?.Select(card => new CardPileAddResult { cardAdded = card }).ToList();
        public override TestNode? GetNodeOrNull(string path) => path == "CardGrid" ? Grid : null;
    }

    public sealed class NDeckViewScreen : NCardsViewScreen;
    public sealed class NCardPileScreen : Control;
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen
{
    public sealed class NGameOverScreen : Control
    {
        public NClickableControl MainMenu { get; } = new();
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu
{
    public sealed class NPauseMenu : Control;
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.Settings
{
    public sealed class NSettingsScreen : Control;
}

namespace MegaCrit.Sts2.Core.Nodes.CommonUi
{
    public sealed class NVerticalPopup : Control;
    public sealed class NHotkeyManager
    {
        public static NHotkeyManager? Instance { get; set; }
        private readonly List<Node> _blockingScreens = [];
        public List<Node> BlockingScreens => _blockingScreens;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Debug
{
    public static class NDevConsole
    {
        public static bool IsConsoleVisible { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext
{
    public sealed partial class ActiveScreenContext
    {
        public bool IsCurrent(object screen) => ReferenceEquals(Screen, screen);
    }
}

namespace STS2_MCP.Recorder
{
    internal static class CombatRecorder
    {
        internal static string SessionId { get; } = Guid.NewGuid().ToString("N");
    }
}

namespace STS2_MCP
{
    public static partial class McpMod
    {
        private static TestNode? OpenPandoraTestModal;
        private static NClickableControl? PandoraTestFtueButton;
        private static List<(string Name, NClickableControl Button)> PandoraTestPopupOptions = [];
        private static readonly NClickableControl PandoraTestLowerMenu = new();

        private static TestNode? GetOpenModalNode() => OpenPandoraTestModal;
        private static Dictionary<string, object?> BuildPlayerState(Player player, string? screen,
            Dictionary<string, object?>? handSelect)
        {
            var state = new Dictionary<string, object?> { ["player_id"] = player.NetId.ToString() };
            if (player.Deck?.Cards is { } deck)
            {
                var rows = new List<Dictionary<string, object?>>();
                foreach (var card in deck)
                {
                    var row = BuildCardInfo(card, PileType.Deck);
                    row["index"] = rows.Count;
                    rows.Add(row);
                }
                state["deck"] = rows;
                state["deck_count"] = rows.Count;
            }
            return state;
        }

        private static Dictionary<string, object?> BuildCardInfo(CardModel card, PileType pile) => BuildCardInfo(card);

        private static Dictionary<string, object?>? RunSubmenuBlockingError(SceneTree? tree, string action) =>
            tree?.RunSubmenu != null ? Error("Run submenu is open") : null;
        private static Dictionary<string, object?> GameplayCoverError(string action, string message) => Error(message);
        private static T? FindFirst<T>(TestNode node) where T : TestNode => FindAll<T>(node).FirstOrDefault();
        private static Control? FindVisibleAcceptTutorialsFtue(TestNode root) => null;
        private static TestNode? FindVisibleGenericFtue(TestNode root) =>
            Engine.Tree.FtueVisible ? PandoraTestFtueButton : null;
        private static NClickableControl? FindFtueAdvanceButton(TestNode ftue) => ftue as NClickableControl;
        private static bool IsFtueNodeActive(TestNode node) => IsNodeVisible(node);
        private static bool IsPopupButtonActionable(NClickableControl button) => IsNodeVisible(button) && button.IsEnabled;
        private static MegaCrit.Sts2.Core.Nodes.CommonUi.NVerticalPopup? FindVisibleVerticalPopup(TestNode root) => null;
        private static List<(string Name, NClickableControl Button)> GetPopupOptions(TestNode popup) => [];
        private static List<(string Name, NClickableControl Button)> GetVisiblePopupButtonOptions(TestNode root)
            => PandoraTestPopupOptions;
        private static Dictionary<string, object?> ExecuteSubmenuBackOption(TestNode submenu, string option) =>
            throw new InvalidOperationException("Unexpected submenu");
        private static Dictionary<string, object?> ExecutePauseMenuOption(NPauseMenu menu, string option) =>
            throw new InvalidOperationException("Unexpected pause menu");
        private static Dictionary<string, object?> ClickMenuButtonField(NGameOverScreen menu, string field, string message)
        {
            menu.MainMenu.ForceClick();
            return new() { ["status"] = "ok" };
        }
        private static Dictionary<string, object?> PressLowerMenu()
        {
            PandoraTestLowerMenu.ForceClick();
            return new() { ["status"] = "ok" };
        }
    }
}
