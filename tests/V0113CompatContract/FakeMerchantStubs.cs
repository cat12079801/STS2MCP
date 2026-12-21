using System.Runtime.CompilerServices;
using Godot;

namespace MegaCrit.Sts2.Core.Combat
{
    internal sealed class CombatManager
    {
        public static CombatManager Instance { get; } = new();
        public bool IsStarting { get; set; }
        public bool IsInProgress { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Combat
{
    internal sealed class NTargetManager
    {
        public static NTargetManager Instance { get; } = new();
        public bool IsInSelection { get; set; }
    }
}

namespace STS2_MCP
{
    public static partial class McpMod
    {
        private static readonly ConditionalWeakTable<Control, string> TestRoomIds = new();
        private static string GetRoomInputId(Control ui) => TestRoomIds.GetValue(ui, _ => Guid.NewGuid().ToString("N"));
        private static bool IsInputNodeReady(ShopNode? node) => IsLiveNode(node) && node!.IsNodeReady();
        private static bool IsActiveInputNode(Control node) => node is ShopNode shop && IsInputNodeReady(shop) && IsNodeVisible(shop);
        private static bool IsRoomControlReady(MegaCrit.Sts2.Core.Nodes.GodotExtensions.NButton? button, ShopNode owner)
            => button is { IsEnabled: true } && IsActiveInputNode(button) && IsDescendantOf(button, owner);
        private static bool IsDescendantOf(Control node, ShopNode owner)
            => ReferenceEquals(node, owner) || owner.Children.Any(child => IsDescendantOf(node, child));

        private static string? TestInputCover { get; set; }
        private static ShopNode? TestHotkeyBlock { get; set; }
        private static string? ReadInputCoverReason() => TestInputCover;
        private static ShopNode? ReadActiveHotkeyBlock() => TestHotkeyBlock;
        private static Func<Dictionary<string, object?>>? TestGameState { get; set; }
        private static Dictionary<string, object?> BuildGameState() => TestGameState!();
    }
}
