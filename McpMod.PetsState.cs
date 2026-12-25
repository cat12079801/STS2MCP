using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Monsters;
using WuppyMonster = MegaCrit.Sts2.Core.Models.Monsters.Wuppy;
using WuppyRelic = MegaCrit.Sts2.Core.Models.Relics.Wuppy;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void AttachPetsState(Dictionary<string, object?> state, Player owner, string context)
    {
        var manager = CombatManager.Instance;
        if (!manager.IsInProgress) return;

        try
        {
            var relics = owner.Relics.OfType<WuppyRelic>().ToList();
            var combatState = owner.PlayerCombatState;
            if (combatState == null)
            {
                if (relics.Count == 0) return;
                throw new InvalidOperationException("PlayerCombatState is unavailable");
            }

            var wuppies = combatState.Pets.Where(pet => pet.Monster is WuppyMonster).ToList();
            if (relics.Count > 0 || wuppies.Count > 0)
                ValidateWuppyPets(owner, manager.DebugOnlyGetState(), relics, wuppies);
            // The remaining pets keep the order of PlayerCombatState.Pets, whatever their model is.
            var others = combatState.Pets.Where(pet => pet.Monster is not (Osty or WuppyMonster)).ToList();
            if (others.Count > 0)
                ValidatePetMembership(owner, manager.DebugOnlyGetState(), others);

            var pets = new List<Dictionary<string, object?>>();
            Creature? osty = combatState.GetPet<Osty>();
            if (osty != null)
            {
                var row = new Dictionary<string, object?>
                {
                    ["id"] = osty.Monster?.Id.Entry ?? "OSTY",
                    ["name"] = SafeGetText(() => osty.Monster?.Title) ?? "Otsy",
                    ["alive"] = osty.IsAlive,
                    ["hp"] = osty.CurrentHp,
                    ["max_hp"] = osty.MaxHp,
                    ["block"] = osty.Block,
                    ["status"] = BuildPowersState(osty)
                };
                ReadInternalStateValue(row, "combat_id", () => osty.CombatId
                    ?? throw new InvalidOperationException("Osty has no CombatId"), $"{context}.{CombatPetsKey}[{pets.Count}]");
                pets.Add(row);
            }

            foreach (var pet in wuppies.Concat(others))
                pets.Add(BuildPetState(pet, $"{context}.{CombatPetsKey}[{pets.Count}]"));

            if (pets.Count > 0 || relics.Count > 0)
                state[CombatPetsKey] = pets;
        }
        catch (Exception ex)
        {
            state[CombatPetsKey] = null;
            RecordInternalStateFailure(state, CombatPetsKey, ex, context);
        }
    }

    private static void ValidateWuppyPets(Player owner, ICombatState? combat, List<WuppyRelic> relics, List<Creature> wuppies)
    {
        // CombatState.IterateHookListeners skips melted relics. Their references can outlive their effects.
        var activeRelics = relics.Where(relic => !relic.IsMelted).ToList();
        if (activeRelics.Count > 1)
            throw new InvalidOperationException($"Duplicate WUPPY relics for the same owner ({activeRelics.Count} non-melted)");

        ValidatePetMembership(owner, combat, wuppies);
        if (activeRelics.Count == 0) return;
        var referencedPet = activeRelics[0].CombatWuppy;
        if (wuppies.Count == 0)
        {
            // Relics.Wuppy.SummonPet assigns CombatWuppy before PlayerCmd.AddPet registers it.
            if (referencedPet != null && ReferenceEquals(referencedPet.CombatState, combat) && combat!.ContainsCreature(referencedPet))
                throw new InvalidOperationException("Relic's current CombatWuppy is missing from PlayerCombatState.Pets");
        }
        else if (wuppies.Count != 1 || !ReferenceEquals(wuppies[0], referencedPet))
        {
            throw new InvalidOperationException("PlayerCombatState.Pets disagrees with the relic's CombatWuppy");
        }
    }

    private static void ValidatePetMembership(Player owner, ICombatState? combat, List<Creature> pets)
    {
        if (combat == null || !ReferenceEquals(owner.Creature.CombatState, combat))
            throw new InvalidOperationException("Owner is not attached to the current combat");

        foreach (var pet in pets)
        {
            if (!ReferenceEquals(pet.PetOwner, owner))
                throw new InvalidOperationException($"{PetLabel(pet)} in PlayerCombatState.Pets belongs to a different owner");
            if (!ReferenceEquals(pet.CombatState, combat) || !combat.Allies.Contains(pet))
                throw new InvalidOperationException($"{PetLabel(pet)} in PlayerCombatState.Pets is not an ally in the current combat");
        }
    }

    private static string PetLabel(Creature pet) => pet.Monster?.GetType().Name ?? "Pet";

    private static Dictionary<string, object?> BuildPetState(Creature pet, string context)
    {
        var row = new Dictionary<string, object?>();
        ReadInternalStateValue(row, "id", () => pet.Monster?.Id.Entry is { Length: > 0 } id
            ? id : throw new InvalidOperationException("Pet has no monster ID"), context);
        ReadInternalStateValue(row, "name", () => StripRichTextTags(pet.Name), context);
        ReadInternalStateValue(row, "combat_id", () => pet.CombatId
            ?? throw new InvalidOperationException($"{PetLabel(pet)} has no CombatId"), context);
        ReadInternalStateValue(row, "hp", () => pet.CurrentHp, context);
        ReadInternalStateValue(row, "max_hp", () => pet.MaxHp, context);
        ReadInternalStateValue(row, "alive", () => pet.IsAlive, context);
        ReadInternalStateValue(row, "block", () => pet.Block, context);
        ReadInternalStateValue(row, "status", () => BuildPowersState(pet), context);
        ReadInternalStateValue(row, PetPowerIdsKey, () => pet.Powers.Select(power => power.Id.Entry is { Length: > 0 } id
            ? id : throw new InvalidOperationException($"{PetLabel(pet)} power has no ID")).ToList(), context);
        return row;
    }
}
