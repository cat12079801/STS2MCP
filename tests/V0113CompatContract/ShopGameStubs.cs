global using MegaCrit.Sts2.Core.Entities.Merchant;
global using MegaCrit.Sts2.Core.Entities.Players;
global using MegaCrit.Sts2.Core.Models.Potions;
global using MegaCrit.Sts2.Core.Models.Events;
global using MegaCrit.Sts2.Core.Multiplayer.Game;
global using MegaCrit.Sts2.Core.Nodes.CommonUi;
global using MegaCrit.Sts2.Core.Nodes.Events.Custom;
global using MegaCrit.Sts2.Core.Nodes.Rooms;
global using MegaCrit.Sts2.Core.Nodes.Screens;
global using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
global using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
global using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
global using MegaCrit.Sts2.Core.Rooms;
global using MegaCrit.Sts2.Core.Runs;

using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using STS2_MCP;

namespace MegaCrit.Sts2.Core.Entities.Merchant
{
    internal interface IShopEntry
    {
        int Cost { get; }
        bool IsStocked { get; }
        bool EnoughGold { get; }
    }

    internal sealed class MerchantRelicEntry(int cost, MegaCrit.Sts2.Core.Models.RelicModel? model = null,
        Player? player = null) : IShopEntry
    {
        public int Cost { get; set; } = cost;
        public MegaCrit.Sts2.Core.Models.RelicModel? Model { get; set; } = model;
        public Player? Player { get; set; } = player;
        public uint? Id { get; set; }
        public bool IsStocked => Model != null;
        public bool EnoughGold => Cost <= (Player?.Gold ?? 75);
    }

    internal sealed record MerchantInventory(McpMod.MerchantEntry[] CardEntries, IReadOnlyList<MerchantRelicEntry> RelicEntries,
        McpMod.MerchantEntry[] PotionEntries, McpMod.MerchantEntry? CardRemovalEntry)
    {
        public Player? Player { get; set; }
        public IReadOnlyList<IShopEntry>? EntriesOverride { get; set; }
        public IReadOnlyList<IShopEntry> AllEntries => EntriesOverride ??
            [.. CardEntries, .. RelicEntries, .. PotionEntries, .. CardRemovalEntry is { } removal ? new[] { removal } : []];
#if SHOP_LOCK_WRONG_TYPE
        private int _purchaseInFlight;
        public bool PurchaseActive { get => _purchaseInFlight != 0; set => _purchaseInFlight = value ? 1 : 0; }
#else
        private bool _purchaseInFlight;
        public bool PurchaseActive { get => _purchaseInFlight; set => _purchaseInFlight = value; }
#endif
    }

}

namespace MegaCrit.Sts2.Core.Multiplayer.Game
{
    internal enum NetGameType { Singleplayer, Multiplayer }
    internal sealed class NetService
    {
        public NetGameType Type { get; set; }
    }

    internal sealed class MerchantSynchronizer
    {
        public MerchantInventory? Inventory { get; set; }
        public bool FailRead { get; set; }
        public MerchantInventory? GetLocalInventory()
            => FailRead ? throw new InvalidOperationException("Inventory lookup failed") : Inventory;
        public Func<IShopEntry, Task<bool>>? Purchase { get; set; }
        public Task<bool> PurchaseLocalEntry(IShopEntry entry) => Purchase!(entry);
    }
}

namespace MegaCrit.Sts2.Core.Runs
{
    internal enum GameMode { Standard, Blitz }
    internal sealed class RunState : IRunState
    {
        public GameMode GameMode { get; init; }
        public Player? LocalPlayer { get; set; }
        public object? CurrentRoom { get; set; }
        public List<Player> Players { get; } = [];
        public bool IsCustomGame { get; set; }
        public (int col, int row)? CurrentMapCoord { get; set; }
        public int CurrentActIndex { get; set; }
        public int TotalFloor { get; set; }
    }
    internal interface IRunState
    {
        GameMode GameMode { get; }
        object? CurrentRoom { get; }
        List<Player> Players { get; }
        bool IsCustomGame { get; }
        (int col, int row)? CurrentMapCoord { get; }
        int CurrentActIndex { get; }
        int TotalFloor { get; }
    }
    internal sealed class RunManager
    {
        public static RunManager Instance { get; } = new();
        public MerchantSynchronizer MerchantSynchronizer { get; } = new();
        public NetService? NetService { get; set; } = new();
        public TestQueue? ActionQueueSet { get; set; } = new();
        public TestExecutor? ActionExecutor { get; set; } = new();
        public bool IsChangingRooms { get; set; }
        public bool IsInProgress { get; set; } = true;
        public MegaCrit.Sts2.Core.Multiplayer.Game.TreasureRoomRelicSynchronizer TreasureRoomRelicSynchronizer { get; } = new();
    }
    internal sealed class TestQueue
    {
        public bool IsEmpty { get; set; } = true;
    }
    internal sealed class TestExecutor
    {
        public object? CurrentlyRunningAction { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Entities.Players
{
    internal sealed class Player(RunState runState)
    {
        public McpMod.TestDeck? Deck { get; set; }
        public List<MegaCrit.Sts2.Core.Models.RelicModel> Relics { get; } = [];
        public RunState RunState { get; } = runState;
        public ShopCreature Creature { get; } = new();
        public List<McpMod.ShopModel?> PotionSlots { get; } = [];
        public McpMod.ShopModel? GetPotionAtSlotIndex(int slot) => PotionSlots[slot];
        public int Gold { get; set; } = 70;
        public ulong NetId { get; set; } = 1;
        public MegaCrit.Sts2.Core.Models.RelicModel Character { get; } = new("IRONCLAD");
    }
    internal sealed class ShopCreature
    {
        public object? CombatState { get; set; }
        public int CurrentHp { get; set; } = 45;
        public int MaxHp { get; set; } = 75;
        public bool IsDead => CurrentHp <= 0;
    }
}

namespace MegaCrit.Sts2.Core.Models.Potions
{
    internal sealed record FoulPotion(decimal BaseAmount = 100) : McpMod.ShopModel("FOUL_POTION")
    {
        private GoldVars? _vars;
        public bool VarsInitialized => _vars != null;
        public GoldVars DynamicVars => _vars ??= new(new(BaseAmount));
        public object MutableClone() => MemberwiseClone();
    }
    internal sealed record GoldVars(GoldVar Gold);
    internal sealed record GoldVar(decimal BaseValue);
}

namespace MegaCrit.Sts2.Core.Hooks
{
    internal static class Hook
    {
        public static decimal Multiplier { get; set; } = 1m;
        public static bool FailRead { get; set; }
        public static int Reads { get; set; }
        public static decimal ModifyGoldGained(RunState runState, object? combatState, decimal amount, Player player,
            out IEnumerable<object> modifiers)
        {
            if (!ReferenceEquals(runState.LocalPlayer, player) || combatState != null)
                throw new InvalidOperationException("Wrong hook owner or combat state");
            Reads++;
            if (FailRead) throw new InvalidOperationException("Gold hook unreadable");
            modifiers = [];
            return amount * Multiplier;
        }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.GodotExtensions
{
    internal class NButton : ShopNode
    {
        public bool IsEnabled { get; set; }
        public int Presses { get; private set; }
        public Action? OnPressed { get; set; }
        public void ForceClick()
        {
            Presses++;
            OnPressed?.Invoke();
        }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.CommonUi
{
    internal sealed class NBackButton : NButton;
    internal sealed class NProceedButton : NButton
    {
        public bool IsSkip { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Rooms
{
    internal class ShopNode : Godot.Control
    {
        public bool Live { get; set; } = true;
        public bool VisibleInTree { get; set; } = true;
        public bool IsInsideTree() => Live;
        public bool IsNodeReady() => Ready;
        public bool Ready { get; set; } = true;
        public List<ShopNode> Children { get; } = [];
        public bool Visible => VisibleInTree;
    }
    internal class NMerchantRoom : ShopNode
    {
        public static NMerchantRoom? Instance { get; set; }
        public NProceedButton ProceedButton { get; } = new();
        public NMerchantInventory? Inventory { get; set; }
        public void OpenInventory() => Inventory!.IsOpen = true;
    }
    internal sealed class NBlitzMerchantRoom : NMerchantRoom;
    internal sealed class NRestSiteRoom : ShopNode
    {
        public static NRestSiteRoom? Instance { get; set; }
        public NProceedButton ProceedButton { get; } = new();
    }
    internal sealed class NEventRoom : ShopNode
    {
        public static NEventRoom? Instance { get; set; }
        public NFakeMerchant? CustomEventNode { get; set; }
    }
    internal sealed class NMerchantButton : NButton;
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.Shops
{
    using MegaCrit.Sts2.Core.Nodes.Rooms;

    internal sealed class NMerchantInventory : ShopNode
    {
        public MerchantInventory? Inventory { get; set; }
        public bool IsOpen { get; set; }
        public NBackButton? BackButton { get; set; } = new();
        public T? GetNodeOrNull<T>(string path) where T : ShopNode
            => path == "%BackButton" ? BackButton as T : null;
    }
}

namespace MegaCrit.Sts2.Core.Rooms
{
    internal sealed class RestSiteRoom;
    internal sealed class MerchantRoom;
    internal sealed class EventRoom(FakeMerchant canonical)
    {
        public FakeMerchant CanonicalEvent { get; } = canonical;
        public FakeMerchant? LocalMutableEvent { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Events.Custom
{
    internal sealed class NFakeMerchant(NMerchantInventory inventory) : ShopNode
    {
        public NMerchantInventory Inventory { get; } = inventory;
        public NMerchantButton MerchantButton { get; } = new();
        public NProceedButton ProceedButton { get; } = new();
        public T? GetNodeOrNull<T>(string path) where T : ShopNode
            => path == "%ProceedButton" ? ProceedButton as T : null;
    }
}

namespace MegaCrit.Sts2.Core.Models.Events
{
    internal sealed class FakeMerchant
    {
        public McpMod.ModelId Id => new("FAKE_MERCHANT");
        public string Title => "Fake Merchant";
        public FakeMerchant? CanonicalInstance { get; set; }
        public Player? Owner { get; set; }
        public NFakeMerchant? Node { get; set; }
        public MerchantInventory? Inventory { get; set; }
        public bool StartedFight { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens
{
    internal sealed class NRewardsScreen : ShopNode;
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.Overlays
{
    internal sealed class NOverlayStack
    {
        public static NOverlayStack Instance { get; } = new();
        public ShopNode? Top { get; set; }
        public ShopNode? Peek() => Top;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext
{
    internal sealed class ActiveScreenContext
    {
        public static ActiveScreenContext Instance { get; } = new();
        public ShopNode? Current { get; set; }
        public bool IsCurrent(ShopNode screen) => ReferenceEquals(Current, screen);
        public ShopNode? GetCurrentScreen() => Current;
    }
}

namespace Godot
{
    internal static class Engine
    {
        public static SceneTree GetMainLoop() => new();
    }
    internal sealed class SceneTree
    {
        public ShopNode Root { get; } = new();
    }
}
