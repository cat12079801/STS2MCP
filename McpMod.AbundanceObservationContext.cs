using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;

namespace STS2_MCP;

public static partial class McpMod
{
    private static Dictionary<string, (CardModel Card, Dictionary<string, object?> Costs)> ReadCardObservationParentCosts(
        IReadOnlyList<CardModel> parents,
        CardPile hand, CombatState combat, IReadOnlyList<AbstractModel> combatModels)
    {
        // Hook.ModifyEnergyCostInCombat has two passes. Hook.ModifyStarCost has one.
        foreach (var type in combatModels.Select(model => model.GetType()).Distinct())
        {
            if (!IsAuditedCardObservationCostHook(type, nameof(AbstractModel.TryModifyEnergyCostInCombat))
                || !IsAuditedCardObservationCostHook(type, nameof(AbstractModel.TryModifyEnergyCostInCombatLate))
                || !IsAuditedCardObservationCostHook(type, nameof(AbstractModel.TryModifyStarCost)))
                throw new CardObservationUnavailable("unaudited_cost_modifier");
        }

        var registered = new Dictionary<string, CardModel>(StringComparer.Ordinal);
        foreach (var card in parents)
        {
            if (hand.Cards.Count(candidate => ReferenceEquals(candidate, card)) != 1
                || !ReferenceEquals(card.CombatState, combat) || !combat.ContainsCard(card))
                throw new CardObservationUnavailable("owner_or_hand_mismatch");
            if (!TryGetRegisteredCardUid(card, out var uid) || !registered.TryAdd(uid, card))
                throw new CardObservationUnavailable("parent_uid_unavailable");
            if (card.EnergyCost.CostsX || card.HasStarCostX)
                throw new CardObservationUnavailable("x_cost_unsupported");

        }
        return registered.ToDictionary(pair => pair.Key, pair =>
        {
            var card = pair.Value;
            return (card, new Dictionary<string, object?>
            {
                ["energy_to_spend"] = card.EnergyCost.GetAmountToSpend(),
                ["stars_to_spend"] = Math.Max(0, card.GetStarCostWithModifiers())
            });
        }, StringComparer.Ordinal);
    }

    private static bool IsAuditedCardObservationCostHook(Type type, string method)
    {
        // Checked against the assembly pinned by the shared observation reader.
        // For example, VeilpiercerPower is excluded because its cost path also dispatches ModifyKeywordsInCombat.
        var implementation = type.GetMethod(method)?.DeclaringType;
        if (implementation == typeof(AbstractModel)) return true;
        return method switch
        {
            nameof(AbstractModel.TryModifyEnergyCostInCombat) =>
                implementation == typeof(BorrowedTimePower) || implementation == typeof(TangledPower)
                || implementation == typeof(CuriousPower) || implementation == typeof(SpikedGauntlets)
                || implementation == typeof(ChoLimbs) || implementation == typeof(Coda),
            nameof(AbstractModel.TryModifyEnergyCostInCombatLate) =>
                implementation == typeof(CorruptionPower) || implementation == typeof(EnsemblePower)
                || implementation == typeof(FreeAttackPower) || implementation == typeof(FreePowerPower)
                || implementation == typeof(FreeSkillPower) || implementation == typeof(BrilliantScarf)
                || implementation == typeof(VoidFormPower),
            nameof(AbstractModel.TryModifyStarCost) =>
                implementation == typeof(BrilliantScarf) || implementation == typeof(VoidFormPower),
            _ => false
        };
    }

    private static bool ReadNormalGeneratedCardSelectionPath(Player player)
    {
        var run = RunManager.Instance;
        var selectors = run.CardSelectorStack;
        var declaringType = typeof(CardSelectorStack);
        var stacks = ReadDeclaredStateField<List<Stack<ICardSelector>>>(selectors, declaringType, "_selectorStacks");
        var players = ReadDeclaredStateField<IPlayerCollection>(selectors, declaringType, "_playerCollection");
        if (!ReferenceEquals(players, player.RunState))
            throw new CardObservationUnavailable("selection_path_read_failed");
        int slot = players.GetPlayerSlotIndex(player);
        if (slot < 0 || slot >= players.Players.Count)
            throw new CardObservationUnavailable("selection_path_read_failed");

        // GetSelector grows the list to cover every player. Uncreated slots would start empty.
        bool hasPlayerSelector = slot < stacks.Count && stacks[slot].Count > 0;
        bool hasTestSelector = HasCardObservationFieldValue<ICardSelector>(declaringType, "_testSelector", null);
        bool hasLocalSelector = HasCardObservationFieldValue<ICardSelector>(declaringType, "_localSelector", selectors);
        bool hasGenerationOverride = HasCardObservationFieldValue<List<CardModel>>(typeof(TestRngInjector),
            "_combatCardGenerationOverride", null);
        bool hasNormalService = run.NetService.Type is NetGameType.Singleplayer or NetGameType.Host or NetGameType.Client;
        return LocalContext.IsMe(player) && hasNormalService
            && !hasPlayerSelector && !hasTestSelector && !hasLocalSelector && !hasGenerationOverride;
    }

    private static bool HasCardObservationFieldValue<T>(Type declaringType, string name, object? instance)
    {
        var field = declaringType.GetField(name, BindingFlags.NonPublic | BindingFlags.DeclaredOnly
            | (instance == null ? BindingFlags.Static : BindingFlags.Instance));
        if (field?.FieldType != typeof(T))
            throw new MissingFieldException(declaringType.Name, name);
        return field.GetValue(instance) != null;
    }
}
