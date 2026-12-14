using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;

namespace Godot
{
    public class CanvasItem : TestNode;
    public class Control : CanvasItem
    {
        public enum MouseFilterEnum { Stop, Pass, Ignore }
        public MouseFilterEnum MouseFilter { get; set; }
    }

    public sealed class SceneTree
    {
        public TestNode Root { get; } = new();
        public TestNode? RunSubmenu { get; set; }
        public bool FtueVisible { get; set; }
    }

    public static class Engine
    {
        public static SceneTree Tree { get; } = new();
        public static object GetMainLoop() => Tree;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.GodotExtensions
{
    public class NClickableControl : Control
    {
        public bool IsEnabled = true;
        public int Clicks;
        public Action? OnReleased;

        public void ForceClick()
        {
            Clicks++;
            OnReleased?.Invoke();
        }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext
{
    public sealed partial class ActiveScreenContext
    {
        public static ActiveScreenContext Instance { get; } = new();
        public object? Screen { get; set; }
        public object? GetCurrentScreen() => Screen;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Cards
{
    public sealed class NCardBundle(IReadOnlyList<CardModel> cards) : Control
    {
        public IReadOnlyList<CardModel> Bundle { get; } = cards;
        public NClickableControl? Hitbox { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Cards.Holders
{
    public sealed class NPreviewCardHolder(CardModel model) : Control
    {
        public CardModel CardModel { get; } = model;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.CardSelection
{
    public class NChooseABundleSelectionScreen : Control
    {
        private NCardBundle? _selectedBundle;
        private NPeekButton? _peekButton;
        private TaskCompletionSource<IEnumerable<IReadOnlyList<CardModel>>>? _completionSource = new();

        public Dictionary<string, TestNode> Nodes { get; } = new();
        public Control Row { get; } = new();
        public Control Preview { get; } = new() { Visible = false };
        public Control PreviewCards { get; } = new();
        public NConfirmButton Confirm { get; } = new() { IsEnabled = false };
        public NBackButton Cancel { get; } = new() { IsEnabled = false };
        public NPeekButton Peek { get; } = new();

        public NChooseABundleSelectionScreen()
        {
            Nodes["%BundleRow"] = Row;
            Nodes["%BundlePreviewContainer"] = Preview;
            Nodes["%Cards"] = PreviewCards;
            Nodes["%Confirm"] = Confirm;
            Nodes["%Cancel"] = Cancel;
            AddChild(Row);
            AddChild(Preview);
            Preview.AddChild(PreviewCards);
            Preview.AddChild(Confirm);
            Preview.AddChild(Cancel);
            AddChild(Peek);
            _peekButton = Peek;
            Cancel.OnReleased = () => SetSelection(null);
            Confirm.OnReleased = Complete;
        }

        public override TestNode? GetNodeOrNull(string path) => Nodes.GetValueOrDefault(path);
        public void SetPeek(NPeekButton? peek) => _peekButton = peek;
        public void Complete() => _completionSource!.SetResult([_selectedBundle!.Bundle]);
        public void DropCompletionSource() => _completionSource = null;

        public NCardBundle AddBundle(params CardModel[] cards)
        {
            var bundle = new NCardBundle(cards);
            var hitbox = new NClickableControl { OnReleased = () => SetSelection(bundle) };
            bundle.Hitbox = hitbox;
            Row.AddChild(bundle);
            bundle.AddChild(hitbox);
            return bundle;
        }

        public void SetSelection(NCardBundle? bundle)
        {
            _selectedBundle = bundle;
            Row.Visible = bundle == null;
            Preview.Visible = bundle != null;
            Confirm.IsEnabled = Preview.Visible;
            Cancel.IsEnabled = Preview.Visible;
            PreviewCards.Children.Clear();
            if (bundle != null)
                foreach (var card in bundle.Bundle)
                    PreviewCards.AddChild(new NPreviewCardHolder(card));
        }
    }
}

namespace STS2_MCP
{
    public static partial class McpMod
    {
        private static TestNode? GetOpenRunSubmenu(TestNode root) => Engine.Tree.RunSubmenu;
        private static bool IsAnyFtueVisible(TestNode root) => Engine.Tree.FtueVisible;

        private static bool IsDescendantOf(TestNode node, TestNode ancestor)
        {
            for (TestNode? current = node; current != null; current = current.Parent)
                if (ReferenceEquals(current, ancestor))
                    return true;
            return false;
        }
    }
}
