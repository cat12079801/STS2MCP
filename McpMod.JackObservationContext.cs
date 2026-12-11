using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Dread;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    // Recheck the guard and the iterator bodies together when adding a game assembly.
    // v0.115.0 (sts2-370a9fc5): RunState, CombatState.IterateHookListeners, CombatManager.ShouldSkipCombatEffect /
    // IsCombatEnding, the cost hooks of Hook.cs, JackOfAllTrades / Abundance / Discovery and the listener model base
    // types are unchanged from v0.114.0 (sts2-ae309f85). CombatState.GetPlayer and CardModel.Pile were rewritten as
    // loops with the same result.
    private const string AuditedCardObservationAssembly = "370a9fc5e3067839d4007b17d976cdb27a4f6ae9f9aa6714471c1ca5db77f76d";

    private sealed record CardObservationListeners(
        CombatAttempt Attempt,
        List<AbstractModel> CombatModels,
        Dictionary<string, object?> Combat,
        Dictionary<string, object?> Run);

    private static void AttachCardObservationContexts(Dictionary<string, object?> state, Player player, string? screen)
    {
        if (screen is not ("monster" or "elite" or "boss") || player.PlayerCombatState?.Hand is not { } hand)
            return;
        var jacks = hand.Cards.OfType<JackOfAllTrades>()
            .Where(card => card.IsUpgraded && card.UpgradePreviewType == CardUpgradePreviewType.None).ToArray();
        var abundances = hand.Cards.OfType<Abundance>()
            .Where(card => card.IsMutable && card.IsUpgraded && card.UpgradePreviewType == CardUpgradePreviewType.None).ToArray();
        var discoveries = hand.Cards.OfType<Discovery>()
            .Where(card => card.IsMutable && card.UpgradePreviewType == CardUpgradePreviewType.None).ToArray();

        CardObservationListeners? listeners = null;
        if (jacks.Length != 0)
            AttachCardObservationContext(state, JackObservationContextKey, player, hand, screen, jacks, ref listeners);
        if (abundances.Length != 0)
            AttachCardObservationContext(state, AbundanceObservationContextKey, player, hand, screen, abundances, ref listeners);
        if (discoveries.Length != 0)
            AttachCardObservationContext(state, DiscoveryObservationContextKey, player, hand, screen, discoveries, ref listeners);
    }

    private static void AttachCardObservationContext(Dictionary<string, object?> state, string key, Player player,
        CardPile hand, string screen, IReadOnlyList<CardModel> parents, ref CardObservationListeners? listeners)
    {
        var context = new Dictionary<string, object?>
        {
            ["version"] = 1,
            ["known"] = false,
            ["unavailable_reasons"] = Array.Empty<string>(),
            ["owner_player_id"] = player.NetId.ToString(CultureInfo.InvariantCulture),
            ["attempt_id"] = null,
            ["game_assembly_sha256"] = null,
            ["should_skip_combat_effect"] = null,
            ["combat"] = null,
            ["run"] = null
        };
        if (key == AbundanceObservationContextKey)
        {
            context["parent_costs"] = null;
            context["normal_selection_path"] = null;
        }
        if (key == DiscoveryObservationContextKey) context["parents"] = null;

        string readFailure = "settled_input_read_failed";
        try
        {
            if (player.Creature.CombatState is not CombatState combat
                || !IsSettledPotionInput(player, combat, screen, checkCombatEnding: false))
                return;

            readFailure = "identity_read_failed";
            var attempt = CaptureCombatAttempt(combat, liveOnly: true);
            context["attempt_id"] = attempt?.Id;
            string hash = GenerationAssemblySha256.Value;
            context["game_assembly_sha256"] = hash;
            if (hash != AuditedCardObservationAssembly)
                throw new CardObservationUnavailable("unaudited_game_assembly");

            // Same order as AttachChoicePotionContext. Without a living primary enemy,
            // CombatManager.IsCombatEnding can invoke Hook.ShouldStopCombatFromEnding.
            readFailure = "combat_effect_guard_read_failed";
            // Creature.IsSecondaryEnemy invokes the virtual PowerModel.OwnerIsSecondaryEnemy getter.
            if (combat.Enemies.Where(enemy => enemy is { IsAlive: true }).SelectMany(enemy => enemy.Powers)
                .Any(power => power.GetType().Assembly != typeof(AbstractModel).Assembly))
                throw new CardObservationUnavailable("external_listener_model");
            if (!combat.Enemies.Any(enemy => enemy is { IsAlive: true, IsPrimaryEnemy: true }))
                throw new CardObservationUnavailable("no_living_primary_enemy");
            bool shouldSkip = CombatManager.Instance.ShouldSkipCombatEffect;
            if (shouldSkip) return;
            context["should_skip_combat_effect"] = shouldSkip;
            if (attempt == null || (listeners != null && !attempt.Matches(listeners.Attempt)))
                throw new CardObservationUnavailable("combat_attempt_unavailable");

            readFailure = "owner_read_failed";
            if (player.RunState is not RunState run || !ReferenceEquals(combat.RunState, run)
                || !ReferenceEquals(player.Creature.Player, player) || !player.IsActiveForHooks
                || parents.Any(card => !ReferenceEquals(card.Owner, player) || card.HasBeenRemovedFromState
                    || !ReferenceEquals(card.Pile, hand)))
                throw new CardObservationUnavailable("owner_or_hand_mismatch");

            var runPlayers = run.Players.ToDictionary(p => p.NetId);
            var combatPlayers = combat.Players;
            if (runPlayers.Count != combatPlayers.Count
                || combatPlayers.Select(p => p.NetId).Distinct().Count() != runPlayers.Count
                || !runPlayers.TryGetValue(player.NetId, out var owner) || !ReferenceEquals(owner, player)
                || combatPlayers.Any(p => !runPlayers.TryGetValue(p.NetId, out var member)
                    || !ReferenceEquals(member, p) || !ReferenceEquals(p.Creature.CombatState, combat)))
                throw new CardObservationUnavailable("run_or_combat_players_mismatch");

            readFailure = "mod_subscriber_read_failed";
            int runSubscribers = CountModHookSubscribers("_runHookSubscribers");
            int combatSubscribers = CountModHookSubscribers("_combatHookSubscribers");
            if (runSubscribers > 0 || combatSubscribers > 0)
                throw new CardObservationUnavailable("external_hook_subscribers");

            if (listeners == null)
            {
                readFailure = "combat_listener_read_failed";
                var combatModels = combat.IterateHookListeners().ToList();
                var combatScope = BuildJackListenerScope(combatModels);
                readFailure = "run_listener_read_failed";
                var runModels = run.IterateHookListeners(combat).ToList();
                // RunState.IterateHookListeners(combat) appends the complete combat list.
                if (runModels.Count < combatModels.Count
                    || !runModels.Skip(runModels.Count - combatModels.Count)
                        .SequenceEqual(combatModels, ReferenceEqualityComparer.Instance))
                    throw new CardObservationUnavailable("run_combat_listeners_mismatch");
                listeners = new CardObservationListeners(attempt, combatModels, combatScope, BuildJackListenerScope(runModels));
            }

            if (key != JackObservationContextKey)
            {
                readFailure = "parent_cost_read_failed";
                var costs = ReadCardObservationParentCosts(parents, hand, combat, listeners.CombatModels);
                readFailure = "selection_path_read_failed";
                bool normalSelectionPath = ReadNormalGeneratedCardSelectionPath(player);
                if (key == DiscoveryObservationContextKey)
                {
                    foreach (var (card, row) in costs.Values)
                    {
                        bool hasMock = HasCardObservationFieldValue<CardModel>(typeof(Discovery), "_mockSelectedCard", card);
                        row["normal_selection_path"] = normalSelectionPath && !hasMock;
                    }
                    context["parents"] = costs.ToDictionary(pair => pair.Key, pair => (object?)pair.Value.Costs, StringComparer.Ordinal);
                }
                else
                {
                    context["parent_costs"] = costs.ToDictionary(pair => pair.Key, pair => (object?)pair.Value.Costs, StringComparer.Ordinal);
                    context["normal_selection_path"] = normalSelectionPath;
                }
            }
            context["combat"] = listeners.Combat;
            context["run"] = listeners.Run;
            context["known"] = true;
        }
        catch (CardObservationUnavailable ex)
        {
            context["unavailable_reasons"] = new[] { ex.Message };
        }
        catch (Exception ex)
        {
            context["unavailable_reasons"] = new[] { readFailure };
            // Engine exception messages can contain individual models or their positions.
            Warn("player." + key, readFailure + ": " + ex.GetType().Name);
        }
        state[key] = context;
    }

    private sealed class CardObservationUnavailable(string reason) : Exception(reason);

    private static Dictionary<string, object?> BuildJackListenerScope(IReadOnlyList<AbstractModel> listeners)
    {
        var rows = listeners.GroupBy(model => (Type: model.GetType(), model.Id)).Select(group =>
        {
            var (type, id) = group.Key;
            if (type.Assembly != typeof(AbstractModel).Assembly)
                throw new CardObservationUnavailable("external_listener_model");
            string category = group.First() switch
            {
                PowerModel => "power",
                MonsterModel => "monster",
                RelicModel => "relic",
                PotionModel => "potion",
                OrbModel => "orb",
                CardModel => "card",
                AfflictionModel => "affliction",
                EnchantmentModel => "enchantment",
                ModifierModel => "modifier",
                BadgeModel => "badge",
                RunModel => "run_model",
                DominionModel => "dominion",
                _ => throw new CardObservationUnavailable("unclassified_listener_model")
            };
            if (type.FullName is not { } concreteType || id is null || id == ModelId.none
                || string.IsNullOrWhiteSpace(id.Entry) || id != ModelDb.GetId(type))
                throw new CardObservationUnavailable("listener_identity_mismatch");
            return (Category: category, Id: id.Entry, ConcreteType: concreteType, Count: group.Count());
        }).OrderBy(row => row.Category, StringComparer.Ordinal)
            .ThenBy(row => row.Id, StringComparer.Ordinal)
            .ThenBy(row => row.ConcreteType, StringComparer.Ordinal)
            .Select(row => new Dictionary<string, object?>
            {
                ["category"] = row.Category,
                ["id"] = row.Id,
                ["concrete_type"] = row.ConcreteType,
                ["count"] = row.Count
            }).ToList();
        return new Dictionary<string, object?> { ["listener_count"] = listeners.Count, ["models"] = rows };
    }
}
