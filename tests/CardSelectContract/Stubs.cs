using System.Reflection;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;

// Boundary doubles only: no game DLL, Godot runtime, signals or UI rendering.
namespace MegaCrit.Sts2.Core.Models
{
    public class CardModel(string id)
    {
        public ModelId Id = new(id);
        public int Rarity;
        public string? TitleOverride;
        public string Title => TitleOverride ?? Id.Entry;
        public int DisplayRank;
        public bool ThrowCompare;
        public int CompareTo(CardModel other)
        {
            if (ThrowCompare || other.ThrowCompare) throw new InvalidOperationException("comparison unavailable");
            int idOrder = Id.CompareTo(other.Id);
            return idOrder != 0 ? idOrder : DisplayRank.CompareTo(other.DisplayRank);
        }
        public bool ExhaustOnNextPlay;
        public bool IsUpgradable = true;
        public bool IsTransformable = true;
        public MegaCrit.Sts2.Core.Entities.Cards.CardType Type = MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack;
        public EnchantmentModel? Enchantment;
        public int CurrentUpgradeLevel;
        public int MaxUpgradeLevel = 1;
        public Player? Owner;
        public MegaCrit.Sts2.Core.Entities.Cards.CardPile? Pile;
    }
}

namespace MegaCrit.Sts2.Core.Models.Cards
{
    public sealed class Doubt() : CardModel("DOUBT");
    public sealed class Shame() : CardModel("SHAME");
}

namespace MegaCrit.Sts2.Core.Entities.Cards
{
    public enum CardTag { Strike, Defend }
    public enum CardType { Attack, Curse, Quest }
    public enum PileType { Deck, Draw, Discard, Exhaust, Play }
    public class CardPile(PileType type)
    {
        public PileType Type = type;
        public IReadOnlyList<CardModel> Cards { get; init; } = [];
    }
    public static class PileTypeExtensions
    {
        public static CardPile GetPile(this PileType type, Player player)
            => type == PileType.Deck && player.Deck != null ? player.Deck : throw new InvalidOperationException("No deck");
    }
}

namespace MegaCrit.Sts2.Core.Entities.Players
{
    public class Player
    {
        public ulong NetId { get; init; }
        public MegaCrit.Sts2.Core.Runs.RunState RunState { get; set; } = null!;
        public MegaCrit.Sts2.Core.Entities.Cards.CardPile? Deck { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Commands
{
    internal static class CardSelectCmd
    {
        public static void FromDeckForRemoval() { }
        public static void FromDeckGeneric() { }
        public static void FromDeckForUpgrade() { }
        public static void FromDeckForTransformation() { }
    }
}

namespace MegaCrit.Sts2.Core.Entities.Merchant
{
    internal class MerchantCardRemovalEntry
    {
        public static void DoCardRemoval() { }
    }
}

namespace MegaCrit.Sts2.Core.CardSelection
{
    public struct CardSelectorPrefs
    {
        public int MinSelect;
        public int MaxSelect;
    }
}

namespace MegaCrit.Sts2.Core.Combat
{
    public class CombatManager
    {
        public static CombatManager? Instance;
        public bool IsInProgress;
        public object? State;
        public object? DebugOnlyGetState() => State;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Cards
{
    public class TestNode
    {
        public bool Live = true;
        public bool Visible = true;
        public bool InTree = true;
        public bool Ready = true;
        public bool Processing = true;
        public TestNode? Parent;
        public List<TestNode> Children { get; } = [];
        public bool IsInsideTree() => InTree;
        public bool IsNodeReady() => Ready;
        public bool CanProcess() => Processing;
        public bool IsVisibleInTree() => Live && Visible && InTree && (Parent?.IsVisibleInTree() ?? true);
        public virtual TestNode? GetNodeOrNull(string path) => null;
        public T? GetNodeOrNull<T>(string path) where T : class => GetNodeOrNull(path) as T;
        public void AddChild(TestNode child)
        {
            Children.Add(child);
            child.Parent = this;
        }
        public Godot.Variant Get(string name) => default;
    }

    public class NCardGrid(object? cards) : TestNode
    {
        // object allows future-version type mismatch to be tested too.
        private object? _cards = cards;
        public IReadOnlyList<CardModel> SortedCards => (IReadOnlyList<CardModel>)_cards!;
        public bool IsShowingUpgrades { get; set; }
        public void SetCards(object? cards) => _cards = cards;
        public List<(CardModel Card, bool Visible)> Holders = [];
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.Overlays
{
    public class NOverlayStack
    {
        public static NOverlayStack? Instance = new();
        public object? Top;
        public object? Peek() => Top;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.CardSelection
{
    public abstract class NCardGridSelectionScreen(NCardGrid? grid) : TestNode
    {
        protected NCardGrid? _grid = grid;
        protected MegaCrit.Sts2.Core.Nodes.Combat.NPeekButton? _peekButton;
        public void SetPeekButton(MegaCrit.Sts2.Core.Nodes.Combat.NPeekButton? peek) => _peekButton = peek;
        // Combat pile: this remains empty while the grid has all candidates.
        protected IReadOnlyList<CardModel> _cards = Array.Empty<CardModel>();
        protected abstract void OnCardClicked(CardModel card);
    }

    public class TestSelectScreen(NCardGrid? grid) : NCardGridSelectionScreen(grid)
    {
        private HashSet<CardModel>? _selectedCards = [];
        private MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs _prefs = new() { MinSelect = 1, MaxSelect = 2 };
        public bool Preview;
        public bool PreviewAtLimit;
        public bool ReplaceSelection;
        public bool CloseImmediately;
        public bool ThrowOnClick;
        public bool ThrowOnReadAfterClose;
        public int Calls;
        public CardModel? LastCard;
        public MegaCrit.Sts2.Core.Nodes.CommonUi.NConfirmButton? Confirm;
        public MegaCrit.Sts2.Core.Nodes.CommonUi.NConfirmButton? PreviewConfirm;
        public override TestNode? GetNodeOrNull(string path) => path == "Confirm" ? Confirm : base.GetNodeOrNull(path);
        public void SetSelection(HashSet<CardModel>? selection) => _selectedCards = selection;
        public void SetPrefs(int min, int max) => _prefs = new() { MinSelect = min, MaxSelect = max };
        protected override void OnCardClicked(CardModel card)
        {
            Calls++;
            LastCard = card;
            if (ThrowOnClick) throw new InvalidOperationException("click failure");
            if (_selectedCards != null)
            {
                if (ReplaceSelection) _selectedCards = new(_selectedCards);
                if (!_selectedCards.Remove(card) && _selectedCards.Count < _prefs.MaxSelect) _selectedCards.Add(card);
                if (PreviewAtLimit && _selectedCards.Count == _prefs.MaxSelect) Preview = true;
            }
            if (CloseImmediately)
            {
                Live = false;
                NOverlayStack.Instance!.Top = null;
            }
        }
    }

    // No declared override here: resolution must walk to the concrete parent.
    public class NDeckUpgradeSelectScreen(NCardGrid? grid) : TestSelectScreen(grid);
    public class NDeckCardSelectScreen(NCardGrid? grid) : TestSelectScreen(grid);
    public class NDeckTransformSelectScreen(NCardGrid? grid) : TestSelectScreen(grid);
    public class NSimpleCardSelectScreen(NCardGrid? grid) : TestSelectScreen(grid);

    // The concrete test shapes let the real reader encounter changed and missing fields.
    public class NDeckEnchantSelectScreen(NCardGrid? grid) : TestSelectScreen(grid);

    public sealed class NCombatPileCardSelectScreen(NCardGrid? grid, MegaCrit.Sts2.Core.Entities.Cards.CardPile? pile) : TestSelectScreen(grid)
    {
        private readonly MegaCrit.Sts2.Core.Entities.Cards.CardPile? _pile = pile;
        public MegaCrit.Sts2.Core.Entities.Cards.CardPile? Pile => _pile;
    }

    public class NChooseACardSelectionScreen : TestNode
    {
        private MegaCrit.Sts2.Core.Nodes.Combat.NPeekButton? _peekButton;
        public void SetPeekButton(MegaCrit.Sts2.Core.Nodes.Combat.NPeekButton? peek) => _peekButton = peek;
    }

    public abstract class WrongSignatureScreen(NCardGrid? grid) : NCardGridSelectionScreen(grid)
    {
        protected void OnCardClicked(object card) => throw new Exception("wrong overload");
    }
}

// The covers of the overlay stack: the map (closed by its back button), capstones, and the
// peek button. Each double records the presses; the reveal effects mirror the game wiring
// (NMapScreen.Close -> Closed -> NOverlayStack.ShowOverlays -> AfterOverlayShown, and
// NPeekButton.SetPeeking(false) restoring its hidden targets).
namespace MegaCrit.Sts2.Core.Nodes.CommonUi
{
    public class NBackButton : MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl;
    public class NConfirmButton : MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl;
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.Map
{
    public class NMapScreen
    {
        public static NMapScreen? Instance;
        public bool IsOpen;
        public bool IsTraveling;
        private readonly MegaCrit.Sts2.Core.Nodes.CommonUi.NBackButton _backButton = new();
        public MegaCrit.Sts2.Core.Nodes.CommonUi.NBackButton Back => _backButton;
        public Action? Closed;
        public NMapScreen() => _backButton.OnReleased = () =>
        {
            IsOpen = false;
            Closed?.Invoke();
        };
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.Capstones
{
    public class NCapstoneContainer
    {
        public static NCapstoneContainer? Instance;
        public object? CurrentCapstoneScreen;
        private bool _inUse;
        public bool InUse { get => _inUse || CurrentCapstoneScreen != null; set => _inUse = value; }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Combat
{
    public class NPeekButton : TestNode
    {
        public bool IsPeeking { get; private set; }
        public int SetCalls;
        public List<MegaCrit.Sts2.Core.Nodes.Cards.TestNode> Targets = [];
        public void SetPeeking(bool isPeeking)
        {
            SetCalls++;
            if (IsPeeking == isPeeking) return;
            IsPeeking = isPeeking;
            foreach (var target in Targets) target.Visible = !isPeeking;
        }
    }
}

namespace STS2_MCP
{
    public static partial class McpMod
    {
        private static readonly List<string> Warnings = [];
        private static readonly Dictionary<CardModel, string> Uids = [];
        private static int RefreshCalls;
        private static int ClosedReads;
        private static void Warn(string field, string message) => Warnings.Add($"{field}: {message}");
        private static void Warn(string field, Exception ex) => Warn(field, ex.Message);
        private static bool IsLiveNode(TestNode? node) => node?.Live == true;
        private static bool IsNodeVisible(TestNode? node) => node?.IsVisibleInTree() == true;
        private static TestSelectScreen? FindVisibleCardSelectPreview(NCardGridSelectionScreen screen)
        {
            AssertReadable(screen);
            return screen is TestSelectScreen { Preview: true } preview ? preview : null;
        }
        private static object? GetInstanceFieldValue(object instance, string name)
        {
            if (instance is NCardGridSelectionScreen screen) AssertReadable(screen);
            for (Type? type = instance.GetType(); type != null; type = type.BaseType)
                if (type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } field)
                    return field.GetValue(instance);
            return null;
        }
        private static void AssertReadable(NCardGridSelectionScreen screen)
        {
            if (screen is TestSelectScreen { Live: false, ThrowOnReadAfterClose: true })
            {
                ClosedReads++;
                throw new Exception("read closed screen");
            }
        }
        private static Dictionary<string, object?> Error(string message) => new() { ["status"] = "error", ["error"] = message };
        private static string? SafeGetText(Func<string?> read) => read();
        private static bool? SafeGetBool(Func<bool> read) => read();
        private static void RefreshCardUidRegistry(object state) => RefreshCalls++;
        private static string GetStableCardUid(CardModel card)
        {
            if (!Uids.TryGetValue(card, out var uid)) Uids[card] = uid = $"c{Uids.Count}";
            return uid;
        }
        // McpMod.SelectionCandidate is a boundary (CombatUpgradePreviewContract tests it):
        // record that the grid asks for it, per candidate, during a live combat.
        private static readonly List<CardModel> CandidateInstanceCalls = new();
        private static Dictionary<string, object?> BuildSelectionCandidateInstance(CardModel card)
        {
            CandidateInstanceCalls.Add(card);
            return new() { ["source"] = CandidateSourcePile, ["pile"] = "Draw", ["uid"] = GetStableCardUid(card), ["unavailable_reasons"] = new Dictionary<string, string>() };
        }
        private static Dictionary<string, object?> BuildCardInfo(CardModel card) => new()
        {
            ["id"] = card.Id.Entry, ["name"] = card.Title, ["cost"] = "1", ["type"] = "Attack",
            ["rarity"] = "Common", ["description"] = "Test card", ["upgrade_level"] = card.CurrentUpgradeLevel
        };
        private static Dictionary<string, object?> BuildCardEnergyCostState(CardModel card) => new()
        {
            ["base"] = 1, ["with_local_modifiers"] = 1, ["with_all_modifiers"] = 1,
            ["base_raw"] = 1, ["canonical"] = 1, ["costs_x"] = false, ["captured_x_value"] = null,
            ["local_modifiers"] = new List<Dictionary<string, object?>>(),
            ["unavailable_reasons"] = new Dictionary<string, string> { ["captured_x_value"] = "not_x_cost" }
        };
        // Existing card serialization / upgrade preview construction is a boundary;
        // these tests exercise when the linked row builder attaches it, not game upgrades.
        private static void AttachUpgradePreview(Dictionary<string, object?> row, CardModel card)
        {
            if (card.IsUpgradable && card.CurrentUpgradeLevel < card.MaxUpgradeLevel)
                row["upgrade_preview"] = new Dictionary<string, object?> { ["cost"] = "1", ["description"] = "Upgraded" };
        }
    }
}
