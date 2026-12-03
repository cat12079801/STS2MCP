using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models;

namespace STS2_MCP;

public static partial class McpMod
{
    private const string ScenarioCardIdsKey = "scenario_card_ids";
    private static bool _scenarioCardIds;

    // Called on the main thread. Scope the option to this state build, including its early exits.
    private static Dictionary<string, object?> BuildStateWithScenarioCardIds(bool passive, string? requested,
        Func<Dictionary<string, object?>> buildState)
    {
        bool previous = _scenarioCardIds;
        bool enabled = passive && requested == "1";
        _scenarioCardIds = enabled;
        try
        {
            var state = buildState();
            if (enabled) state[ScenarioCardIdsKey] = 1;
            return state;
        }
        finally { _scenarioCardIds = previous; }
    }

    private static void AttachScenarioCardId(Dictionary<string, object?> state, CardModel card)
    {
        if (_scenarioCardIds)
            ReadCardDetailValue(state, (Dictionary<string, string>)state["unavailable_reasons"]!, "id", () => card.Id.Entry);
    }
}
