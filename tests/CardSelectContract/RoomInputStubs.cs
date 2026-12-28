global using System.Diagnostics;
global using MegaCrit.Sts2.Core.Multiplayer.Game;

using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace MegaCrit.Sts2.Core.Multiplayer.Game
{
    public enum NetGameType { Singleplayer, Host }
    public sealed class NetService { public NetGameType Type { get; set; } }

    public static class NetGameTypeExtensions
    {
        public static bool IsMultiplayer(this NetGameType type) => type == NetGameType.Host;
    }
}

namespace MegaCrit.Sts2.Core.Entities.Ancients
{
    public sealed class AncientDialogueLine;
}

namespace MegaCrit.Sts2.Core.Entities.RestSite
{
    public sealed record RestSiteOption(string OptionId, Player Owner)
    {
        public bool IsEnabled { get; set; } = true;
        public string Title => OptionId;
        public string Description => OptionId;
    }
}

namespace MegaCrit.Sts2.Core.Events
{
    public sealed class EventOption(string title)
    {
        public string Title { get; } = title;
        public string? Description { get; set; }
        public bool IsLocked { get; set; }
        public bool WasChosen { get; set; }
        public bool IsProceed { get; set; }
        public RelicModel? Relic { get; set; }
        public IEnumerable<object> HoverTips => [];
    }
}

namespace MegaCrit.Sts2.Core.Nodes
{
    public sealed class NGame
    {
        public static NGame? Instance { get; set; }
        public Control? InspectCardScreen { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.CommonUi
{
    public sealed class NProceedButton : NButton;
}

namespace MegaCrit.Sts2.Core.Nodes.Events
{
    public sealed class NEventOptionButton(EventModel model, EventOption option, int index) : NButton
    {
        public EventModel Event { get; set; } = model;
        public EventOption Option { get; set; } = option;
        private int Index { get; } = index;
    }

    public sealed class NAncientEventLayout : Control
    {
        private List<Entities.Ancients.AncientDialogueLine> _dialogue = [];
        private int _currentDialogueLine;
        public NClickableControl Hitbox { get; } = new() { Visible = false, IsEnabled = false };
        public Control Options { get; } = new();
        public IEnumerable<NEventOptionButton> OptionButtons => Options.Children.OfType<NEventOptionButton>();

        public NAncientEventLayout()
        {
            AddChild(Hitbox);
            AddChild(Options);
        }

        public void SetDialogue(int count, int line)
        {
            _dialogue = Enumerable.Range(0, count).Select(_ => new Entities.Ancients.AncientDialogueLine()).ToList();
            _currentDialogueLine = line;
            Hitbox.Visible = Hitbox.IsEnabled = _currentDialogueLine < _dialogue.Count - 1;
        }

        public override Node? GetNodeOrNull(string path) => path == "%DialogueHitbox" ? Hitbox : null;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Rooms
{
    public sealed class NEventRoom : Control
    {
        public static NEventRoom? Instance => NRun.Instance?.EventRoom;
        public NAncientEventLayout Layout { get; } = new();
        public NEventRoom(EventModel model)
        {
            model.Node = Layout;
            AddChild(Layout);
        }
    }

    public sealed class NRestSiteRoom : Control
    {
        private readonly RestSiteRoom _room;
        private bool _roomExiting;
        public static NRestSiteRoom? Instance => NRun.Instance?.RestSiteRoom;
        public NProceedButton ProceedButton { get; } = new() { IsEnabled = false };
        public NRestSiteRoom(RestSiteRoom room)
        {
            _room = room;
            AddChild(ProceedButton);
        }

        public Nodes.RestSite.NRestSiteButton? GetButtonForOption(RestSiteOption option) =>
            Children.OfType<Nodes.RestSite.NRestSiteButton>().FirstOrDefault(button => button.Option == option);
        public void MarkExiting() => _roomExiting = true;
        public bool Exiting => _roomExiting;
    }

    public class NMerchantRoom : Control
    {
        public static NMerchantRoom? Instance { get; set; }
        public STS2_MCP.NMerchantInventory? Inventory { get; set; }
    }
    public sealed class NBlitzMerchantRoom : NMerchantRoom
    {
        public NProceedButton ProceedButton { get; } = new();
    }
}

namespace MegaCrit.Sts2.Core.Nodes.RestSite
{
    public sealed class NRestSiteButton(RestSiteOption option) : NButton
    {
        private bool _isUnclickable;
        public RestSiteOption Option { get; set; } = option;
        public bool Unclickable { get => _isUnclickable; set => _isUnclickable = value; }
    }
}

namespace STS2_MCP
{
    internal sealed partial class HeadlessRunView
    {
        internal NEventRoom EventUi => throw new InvalidOperationException("Headless event UI is unavailable in this contract");
        internal bool RestCanProceed => throw new InvalidOperationException("Headless rest-site input is unavailable in this contract");
        internal IReadOnlyList<CardModel>? GridCards { get; set; }
    }

    // Unrelated state enrichments and proceed routes are exercised by their own contracts.
    public sealed class NRewardsScreen : Control;
    public sealed class NFakeMerchant : Control;
    public sealed class NMerchantInventory : Control { public bool IsOpen { get; set; } }
    internal sealed class MainThreadUnavailableException : Exception;

    public static partial class McpMod
    {
        private static List<NEventOptionButton> HeadlessEventButtons(EventRoom room) =>
            throw new InvalidOperationException("Headless event buttons are unavailable in this contract");
        // Exercised by CrystalSphereContract.
        private static void AttachClosedRoomRewards(Dictionary<string, object?> state, AbstractRoom room, RunState run) { }
        private static void AttachHeadlessRoomInput(Dictionary<string, object?> state, AbstractRoom room,
            List<Dictionary<string, object?>> options) =>
            throw new InvalidOperationException("Headless room input is unavailable in this contract");
        private static readonly Dictionary<Type, NCardGridSelectionScreen> HeadlessGridScreens = new();
        private static void AttachHeadlessPrompt(Dictionary<string, object?> state, string? table, string? key) { }
        private static void SetHeadlessField(object node, Type type, string name, object? value)
            => throw new InvalidOperationException("The headless contract uses a removal grid");
        private static List<Dictionary<string, object?>> HeadlessPreviewCards(HeadlessGrid grid)
            => throw new InvalidOperationException("The headless contract reads before the preview");

        private const int MainThreadTimeoutMs = 100;
        private const int SettleNoChangeGiveUpMs = 0;
        private const int SettlePollIntervalMs = 0;
        private const int SettleConsecutivePolls = 3;
        private static Dictionary<string, object?> WaitState = new();
        private static Dictionary<string, object?> BuildGameState() => WaitState;
        private static T RunOnMainThreadBlocking<T>(Func<T> read, int timeoutMs) => read();

        private static bool IsMapScreenOpenOrVisible() =>
            MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance?.IsOpen == true;
        private static string? SafeGetText(Func<TestText?> read) => read()?.Text;
        private static List<Dictionary<string, object?>> BuildHoverTips(IEnumerable<object> tips) => [];
        private static void AttachEventOptionWillKillPlayer(Dictionary<string, object?> row, int index, EventOption option, Player? player) { }
        private static bool IsAncientDeckOfferInScope(int index, NEventOptionButton button,
            EventRoom room, RunState run, Player? player) => true;
        private static void AttachAncientDeckTargets(Dictionary<string, object?> row, bool visible, RelicModel relic, Player? player,
            Dictionary<string, object?>? playerState) { }
        private static void AttachAncientDeckUpgradePreviews(Dictionary<string, object?> state, List<NEventOptionButton> buttons,
            EventRoom room, RunState run, Player? player, Dictionary<string, object?>? playerState) { }
        private static void AttachEventEnchantmentOption(Dictionary<string, object?> row, int index, NEventOptionButton button,
            EventRoom room, RunState run, Player? player, Dictionary<string, object?>? playerState) { }
        private static void AttachEventDeckOptions(List<Dictionary<string, object?>> rows, List<NEventOptionButton> buttons,
            EventRoom room, RunState run, Player? player, Dictionary<string, object?>? playerState) { }
        // The live Crystal Sphere event observer is exercised by AncientDeckTargetsContract.
        private static void AttachCrystalSphereStandardSolo(Dictionary<string, object?> state, List<Dictionary<string, object?>> rows,
            List<NEventOptionButton> buttons, NEventRoom ui, EventRoom room, RunState run, Player? player) { }
        private static void AttachEventRelicOffers(List<Dictionary<string, object?>> rows, List<NEventOptionButton> buttons,
            EventRoom room, RunState run, Player? player) { }
        private static void AttachArchitectInputReadiness(List<Dictionary<string, object?>> rows, List<NEventOptionButton> buttons,
            NEventRoom ui, EventRoom room, RunState run, Player? player) { }
        private static void AttachAncientDialogueState(Dictionary<string, object?> state, List<Dictionary<string, object?>> rows,
            List<NEventOptionButton> buttons, NAncientEventLayout layout, NClickableControl? hitbox,
            NEventRoom ui, EventRoom room, RunState run, Player? player, bool inDialogue) { }
        private static Dictionary<string, object?>? TryProceedFromCrystalSphereRewards(Dictionary<string, System.Text.Json.JsonElement> data) => null;
        private static Dictionary<string, object?> ExecuteRewardPotionProceed(
            Dictionary<string, System.Text.Json.JsonElement> data) => Error("no matching potion exchange in this fixture");
        private static Dictionary<string, object?> ExecuteTreasureAction(IRunState run, string action,
            Dictionary<string, System.Text.Json.JsonElement> data) => throw new InvalidOperationException("Unexpected treasure");
        private const string FakeMerchantGuard = "expected_fake_merchant_input";
        private static Dictionary<string, object?> ExecuteFakeMerchantAction(Player player, string action,
            Dictionary<string, JsonElement> data, JsonElement expected) => throw new InvalidOperationException("Unexpected fake merchant");
        private static Dictionary<string, object?> ExecuteShopProceed() => throw new InvalidOperationException("Unexpected shop");
    }
}
