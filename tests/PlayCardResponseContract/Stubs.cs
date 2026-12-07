using MegaCrit.Sts2.Core.Combat;
using STS2_MCP;

namespace MegaCrit.Sts2.Core.Combat
{
    internal enum PlayerTurnPhase { Play }
    internal enum CombatSide { Player }

    internal interface ICombatState
    {
        CombatSide CurrentSide { get; }
        IReadOnlyList<Creature> Enemies { get; }
        Creature? GetCreature(uint combatId);
    }

    internal sealed record CombatState(IReadOnlyList<Creature> Enemies) : ICombatState
    {
        public CombatSide CurrentSide => CombatSide.Player;
        public Creature? GetCreature(uint combatId) => Enemies.SingleOrDefault(e => e.CombatId == combatId);
    }

    internal sealed class CombatManager
    {
        public static CombatManager Instance { get; } = new();
        public bool IsInProgress => true;
        public bool PlayerActionsDisabled => false;
        public ICombatState? State { get; set; }
        public ICombatState? DebugOnlyGetState() => State;
    }
}

namespace MegaCrit.Sts2.Core.Entities.Players
{
    internal sealed record Player(Creature Creature, PlayerCombatState? PlayerCombatState);
    internal sealed record PlayerCombatState(CardPile Hand)
    {
        public PlayerTurnPhase Phase => PlayerTurnPhase.Play;
    }

    internal sealed record CardPile(IReadOnlyList<CardModel> Cards);
}

namespace STS2_MCP
{
    internal enum TargetType { AnyEnemy }
    internal enum UnplayableReason { None, BlockedByHook, BlockedByCardLogic }

    internal sealed record CardModel(string Uid, string Title, UnplayableReason Reason = UnplayableReason.None)
    {
        public TargetType TargetType => TargetType.AnyEnemy;

        public bool CanPlay(out UnplayableReason reason, out object? preventer)
        {
            reason = Reason;
            preventer = null;
            return reason == UnplayableReason.None;
        }
    }

    internal sealed record Monster(string Title);

    internal sealed record Creature(uint CombatId, string EntityId, bool IsAlive, Monster? Monster = null)
    {
        public ICombatState? CombatState { get; init; }
    }

    internal sealed record PlayCardAction(CardModel Card, Creature? Target);

    internal sealed class ActionQueue
    {
        public List<PlayCardAction> Requests { get; } = [];
        public void RequestEnqueue(PlayCardAction action) => Requests.Add(action);
    }

    internal sealed class RunManager
    {
        public static RunManager Instance { get; } = new();
        public ActionQueue ActionQueueSynchronizer { get; } = new();
    }

    internal sealed class HttpListenerResponse : IDisposable
    {
        public int StatusCode { get; set; } = 200;
        public string? ContentType { get; set; }
        public long ContentLength64 { get; set; }
        public MemoryStream OutputStream { get; } = new();
        public bool Closed => !OutputStream.CanWrite;

        public void Close() => OutputStream.Close();
        public void Dispose() => OutputStream.Dispose();
    }

    public static partial class McpMod
    {
        private static void RefreshCardUidRegistry(ICombatState state) { }
        private static string GetStableCardUid(CardModel card) => card.Uid;
        private static void RefreshEntityIdRegistry(ICombatState state) { }
        private static string GetStableEntityId(Creature creature) => creature.EntityId;
        private static string? SafeGetText(Func<object?> read) => read()?.ToString();
    }
}

namespace STS2_MCP.Recorder
{
    internal static class CombatRecorder
    {
        internal static PlayCardAction TagApiAction(PlayCardAction action) => action;
    }
}
