using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;

namespace STS2_MCP;

public static partial class McpMod
{
    private static Dictionary<string, object?> BuildRelicCandidate(RelicModel relic, int index, string section)
    {
        string id = relic.Id.Entry;
        var row = new Dictionary<string, object?>
        {
            ["index"] = index,
            ["id"] = id,
            ["name"] = SafeGetText(() => relic.Title),
            ["description"] = SafeGetText(() => ReadRelicCandidateDescription(relic)),
            ["rarity"] = relic.Rarity.ToString(),
            ["keywords"] = BuildHoverTips(relic.HoverTipsExcludingRelic)
        };
        AttachRelicCandidateVars(row, relic, id, section);
        return row;
    }

    private static void AttachRelicCandidateVars(Dictionary<string, object?> row, RelicModel relic, string id, string section)
    {
        if (id is not ("STRAWBERRY" or "PEAR" or "MANGO" or "NUTRITIOUS_OYSTER" or "LOOMING_FRUIT")) return;
        string context = $"{section}.relics.{id}";
        ReadInternalStateValue(row, "vars", () =>
        {
            var dynamicVars = ReadRelicCandidateVarSet(relic);
            var values = new Dictionary<string, object?>();
            try
            {
                if (!dynamicVars.TryGetValue(RelicCandidateMaxHpKey, out var value) || value is not MaxHpVar)
                    throw new InvalidOperationException("MaxHpVar is missing from the candidate");
                values[RelicCandidateMaxHpKey] = value.BaseValue;
            }
            catch (Exception ex)
            {
                values[RelicCandidateMaxHpKey] = null;
                RecordInternalStateFailure(row, "vars." + RelicCandidateMaxHpKey, ex, context);
            }
            return values;
        }, context);
    }

    // Treasure shows the canonical model before AnimateRelicAwards clones it with ToMutable.
    // Use the same defaults as RelicModel.DynamicVars without populating the model's cache.
    private static DynamicVarSet ReadRelicCandidateVarSet(RelicModel relic)
        => ReadRelicDynamicVarSet(relic, relic.IsCanonical
            ? () => new DynamicVarSet(ReadDeclaredStateProperty<IEnumerable<DynamicVar>>(relic, typeof(RelicModel), "CanonicalVars"))
            : null);

    // RelicModel.DynamicDescription lazily initializes the set and changes EnergyVar.ColorPrefix.
    // Use its formatting on a fresh LocString and copy only the vars whose formatting mutates them.
    private static LocString ReadRelicCandidateDescription(RelicModel relic)
    {
        var vars = ReadRelicCandidateVarSet(relic);
        var description = new LocString("relics", relic.Id.Entry + ".description");
        string prefix = EnergyIconHelper.GetPrefix(relic);
        foreach (var value in vars.Values)
        {
            if (value is EnergyVar energy)
            {
                var copy = (EnergyVar)energy.Clone();
                copy.ColorPrefix = prefix;
                description.Add(copy);
            }
            else description.Add(value);
        }
        description.Add("energyPrefix", prefix);
        description.Add("singleStarIcon", "[img]res://images/packed/sprite_fonts/star_icon.png[/img]");
        return description;
    }
}
