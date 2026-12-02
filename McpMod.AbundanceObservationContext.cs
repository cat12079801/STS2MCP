using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
    private static Dictionary<string, object?> ReadAbundanceParentCosts(IReadOnlyList<Abundance> parents,
        CardPile hand, CombatState combat, IReadOnlyList<AbstractModel> combatModels)
    {
        // Hook.ModifyEnergyCostInCombat has two passes. Hook.ModifyStarCost has one.
        foreach (var type in combatModels.Select(model => model.GetType()).Distinct())
        {
            if (!IsAuditedAbundanceCostHook(type, nameof(AbstractModel.TryModifyEnergyCostInCombat))
                || !IsAuditedAbundanceCostHook(type, nameof(AbstractModel.TryModifyEnergyCostInCombatLate))
                || !IsAuditedAbundanceCostHook(type, nameof(AbstractModel.TryModifyStarCost)))
                throw new CardObservationUnavailable("unaudited_cost_modifier");
        }

        var costs = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var card in parents)
        {
            if (hand.Cards.Count(candidate => ReferenceEquals(candidate, card)) != 1
                || !ReferenceEquals(card.CombatState, combat) || !combat.ContainsCard(card))
                throw new CardObservationUnavailable("owner_or_hand_mismatch");
            if (!TryGetRegisteredCardUid(card, out var uid) || costs.ContainsKey(uid))
                throw new CardObservationUnavailable("parent_uid_unavailable");
            if (card.EnergyCost.CostsX || card.HasStarCostX)
                throw new CardObservationUnavailable("x_cost_unsupported");

            costs.Add(uid, new Dictionary<string, object?>
            {
                ["energy_to_spend"] = card.EnergyCost.GetAmountToSpend(),
                ["stars_to_spend"] = Math.Max(0, card.GetStarCostWithModifiers())
            });
        }
        return costs;
    }

    private static bool IsAuditedAbundanceCostHook(Type type, string method)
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

    private static bool ReadAbundanceNormalSelectionPath(Player player)
    {
        var run = RunManager.Instance;
        var overrideField = typeof(TestRngInjector).GetField("_combatCardGenerationOverride",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        if (overrideField?.FieldType != typeof(List<CardModel>))
            throw new MissingFieldException(nameof(TestRngInjector), "_combatCardGenerationOverride");

        // Read only the presence of the override. CardFactory consumes it when generating cards.
        bool hasGenerationOverride = overrideField.GetValue(null) != null;
        return LocalContext.IsMe(player)
            && run.NetService.Type is NetGameType.Singleplayer or NetGameType.Host or NetGameType.Client
            && run.CardSelectorStack.GetSelector(player) == null && run.CardSelectorStack.LocalSelector == null
            && !hasGenerationOverride;
    }
}
