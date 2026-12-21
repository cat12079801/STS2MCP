using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace STS2_MCP;

public static partial class McpMod
{
    private static readonly Dictionary<uint, DepartedCreature> _departedCreatures = new();
    public static bool HeadlessSpeculating { get; set; }
    private static CombatAttempt? _departedCreaturesAttempt;
    private static string? _departureTrackingError = "not installed";

    private sealed record DepartedCreature(uint CombatId, string EntityId, string MonsterId, string Departure);
    private sealed record PendingDeparture(CombatAttempt Attempt, DepartedCreature Creature);

    private static void InstallDepartureTracking()
    {
        try
        {
            var method = AccessTools.DeclaredMethod(typeof(CombatState), nameof(CombatState.RemoveCreature),
                new[] { typeof(Creature), typeof(bool) })
                ?? throw new MissingMethodException(nameof(CombatState), nameof(CombatState.RemoveCreature));
            new Harmony("com.sts2mcp.departures").Patch(method,
                prefix: new HarmonyMethod(typeof(McpMod), nameof(BeforeEnemyRemoval)),
                postfix: new HarmonyMethod(typeof(McpMod), nameof(AfterEnemyRemoval)));
            _departureTrackingError = null;
        }
        catch (Exception ex)
        {
            _departureTrackingError = ex.Message;
            GD.PrintErr($"[STS2 MCP] Departure tracking unavailable: {ex}");
        }
    }

    // Kill and Escape are requests. The common removal is also reached when a dead attacker or
    // moving monster finishes unwinding. Kept corpses never pass this boundary.
    private static void BeforeEnemyRemoval(CombatState __instance, Creature creature, out PendingDeparture? __state)
    {
        __state = null;
        if (_headlessCombat && HeadlessSpeculating) return;
        try
        {
            if (creature.Monster is not { } monster || creature.CombatId is not uint id
                || !__instance.Enemies.Contains(creature)
                || CaptureCombatAttempt(__instance, liveOnly: true) is not { } attempt) return;

            string? departure = __instance.EscapedCreatures.Contains(creature) ? "escaped"
                : creature.IsDead ? "killed" : null;
            if (departure == null) return;

            RefreshEntityIdRegistry(__instance);
            __state = new PendingDeparture(attempt,
                new DepartedCreature(id, GetStableEntityId(creature), monster.Id.Entry, departure));
        }
        catch (Exception ex) { Warn("battle.departed_creatures", ex); }
    }

    private static void AfterEnemyRemoval(CombatState __instance, Creature creature, PendingDeparture? __state)
    {
        if (__state == null || __instance.Enemies.Contains(creature)) return;

        BindDepartureAttempt(__state.Attempt);
        _departedCreatures[__state.Creature.CombatId] = __state.Creature;
    }

    private static void BindDepartureAttempt(CombatAttempt? attempt)
    {
        if (attempt?.Matches(_departedCreaturesAttempt) == true) return;
        _departedCreaturesAttempt = attempt;
        _departedCreatures.Clear();
    }

    public static void HeadlessAssignDepartures(CombatState combat,
        IEnumerable<(uint combatId, string entityId, string monsterId, string departure)> rows)
    {
        if (!_headlessCombat || CaptureCombatAttempt(combat, liveOnly: true) is not { } attempt)
            throw new InvalidOperationException("A headless combat attempt is required");
        BindDepartureAttempt(attempt);
        _departedCreatures.Clear();
        foreach (var row in rows)
            _departedCreatures.Add(row.combatId, new DepartedCreature(row.combatId, row.entityId, row.monsterId, row.departure));
    }

    private static void AttachDepartedCreatures(Dictionary<string, object?> battle, CombatAttempt? attempt)
    {
        BindDepartureAttempt(attempt);
        ReadInternalStateValue(battle, "departed_creatures", () =>
        {
            if (attempt == null)
                throw new InvalidOperationException("no live combat attempt");
            if (_departureTrackingError != null)
                throw new InvalidOperationException(_departureTrackingError);
            return _departedCreatures.Values.OrderBy(creature => creature.CombatId)
                .Select(creature => new Dictionary<string, object?>
                {
                    ["combat_id"] = creature.CombatId,
                    ["entity_id"] = creature.EntityId,
                    ["monster_id"] = creature.MonsterId,
                    ["departure"] = creature.Departure
                }).ToList();
        }, "battle");
    }
}
