using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Runs;

namespace Godot
{
    public class Node { public bool Visible = true; }
    public class SceneTree { public Node Root { get; } = new(); }
    public static class Engine { public static SceneTree GetMainLoop() => new(); }
    public static class Time
    {
        public static ulong Ticks;
        public static ulong GetTicksMsec() => Ticks;
    }
}

namespace MegaCrit.Sts2.Core.Combat
{
    public class CombatManager
    {
        public static CombatManager Instance { get; } = new();
        public bool IsInProgress;
    }
}

namespace MegaCrit.Sts2.Core.Context
{
    public static class LocalContext { public static Player? GetMe(RunState run) => run.LocalPlayer; }
}

namespace MegaCrit.Sts2.Core.Entities.Players
{
    public class Player(RunState run, ulong id)
    {
        public RunState RunState => run;
        public ulong NetId => id;
    }
}

namespace MegaCrit.Sts2.Core.Models
{
    public class CardModel(string id, Player owner)
    {
        public string Id => id;
        public Player Owner { get; set; } = owner;
    }
    public class RelicModel { public Task AfterObtained() => throw new InvalidOperationException(); }
}

namespace MegaCrit.Sts2.Core.Models.Relics
{
    public class LeadPaperweight : RelicModel;
    public class HeftyTablet : RelicModel;
    public class MassiveScroll : RelicModel;
}

namespace MegaCrit.Sts2.Core.Runs
{
    public enum GameMode { Standard, Blitz }
    public class RunState
    {
        public Player? LocalPlayer;
        public GameMode GameMode;
    }
    public class RunManager
    {
        public static RunManager Instance { get; } = new();
        public RunState? Run;
        public RunState? DebugOnlyGetState() => Run;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Cards.Holders
{
    public class NCardHolder : Godot.Node
    {
        protected bool _isClickable = true;
        public void SetClickable(bool value) => _isClickable = value;
    }
    public class NGridCardHolder(CardModel card) : NCardHolder
    {
        public CardModel? CardModel { get; set; } = card;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.CardSelection
{
    public class NChoiceSelectionSkipButton : Godot.Node { public bool IsEnabled = true; }

    public class NChooseACardSelectionScreen(IReadOnlyList<CardModel> cards, ulong openedTicks) : Godot.Node
    {
        private readonly IReadOnlyList<CardModel> _cards = cards;
        private readonly ulong _openedTicks = openedTicks;
        private readonly NChoiceSelectionSkipButton _skipButton = new();
        private TaskCompletionSource<IEnumerable<CardModel>>? _completionSource = new();
        private bool _screenComplete;

        public List<NGridCardHolder> Holders { get; } = cards.Select(card => new NGridCardHolder(card)).ToList();
        public NChoiceSelectionSkipButton? SkipNode { get; set; }
        public bool Complete { get => _screenComplete; set => _screenComplete = value; }
        public int Presses;
        public bool IgnorePress;
        public IEnumerable<CardModel>? Result => _completionSource?.Task.IsCompletedSuccessfully == true
            ? _completionSource.Task.Result : null;

        public void ConnectSkipNode() => SkipNode = _skipButton;
        public void LoseCompletionSource() => _completionSource = null;
        public void Press(CardModel? card)
        {
            Presses++;
            if (!IgnorePress && (card == null || Godot.Time.Ticks - _openedTicks > 350))
                _completionSource!.SetResult(card == null ? [] : [card]);
        }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.Overlays
{
    public class NOverlayStack
    {
        public static NOverlayStack Instance { get; } = new();
        public object? Overlay;
        public object? Peek() => Overlay;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext
{
    public class ActiveScreenContext
    {
        public static ActiveScreenContext Instance { get; } = new();
        public object? Screen;
        public object? GetCurrentScreen() => Screen;
    }
}

namespace STS2_MCP.Recorder
{
    internal static class CombatRecorder { internal static string SessionId = "contract-session"; }
}
