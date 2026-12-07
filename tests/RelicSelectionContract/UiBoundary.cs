using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Runs;

// Doubles for the native scene tree, UI dispatch and the sources of chooser/combat identity.
namespace Godot
{
    public class Control
    {
        public bool Visible { get; set; } = true;
        public bool InTree { get; set; } = true;
        public List<Control> Children { get; } = new();
        public Dictionary<string, Control> Named { get; } = new();
        public IEnumerable<Control> GetChildren() => Children;
        public T? GetNodeOrNull<T>(string name) where T : Control => Named.GetValueOrDefault(name) as T;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.GodotExtensions
{
    public class NClickableControl : Control
    {
        public bool IsEnabled { get; set; } = true;
        public int Presses { get; private set; }
        public void ForceClick() => Presses++;
    }
}

namespace MegaCrit.Sts2.Core.Models
{
    public sealed record RelicModel(string Title);
}

namespace MegaCrit.Sts2.Core.Nodes.Relics
{
    public sealed record RelicUi(Models.RelicModel Model);
    public sealed class NRelicBasicHolder : NClickableControl
    {
        public RelicUi? Relic { get; set; }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens
{
    public sealed class NChooseARelicSelection : Control
    {
        private bool _screenComplete;
        public bool Complete { get => _screenComplete; set => _screenComplete = value; }
    }
}

namespace MegaCrit.Sts2.Core.Entities.Players
{
    public sealed class Player { }
}

namespace MegaCrit.Sts2.Core.Runs
{
    public interface IRunState { }
    public sealed record RunState(Player? Local) : IRunState;
}

namespace MegaCrit.Sts2.Core.Context
{
    public static class LocalContext
    {
        public static Player? GetMe(IRunState state) => ((RunState)state).Local;
    }
}

namespace STS2_MCP
{
    public static partial class McpMod
    {
        private static object? _liveCombat;
        private static string? _decisionContextTrackingError;
        private static object? GetLiveCombatStateForSelection() => _liveCombat;
        private static bool IsLiveNode(Control node) => node.InTree;
        private static bool IsNodeVisible(Control? node) => node is { Visible: true, InTree: true };
        private static List<T> FindAll<T>(Control node) where T : Control
            => node is T typed ? new[] { typed }.Concat(node.Children.SelectMany(FindAll<T>)).ToList()
                : node.Children.SelectMany(FindAll<T>).ToList();
        private static string? SafeGetText(Func<string> read) => read();
        private static void Warn(string context, Exception ex) => throw new Exception(context, ex);
        private static void Warn(string context, string message) => throw new Exception($"{context}: {message}");
        private static Dictionary<string, object?> Error(string message) => new() { ["status"] = "error", ["error"] = message };
    }
}
