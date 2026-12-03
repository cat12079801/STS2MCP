using System.Text.Json;
using MegaCrit.Sts2.Core.Models;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void RunScenarioCardIdsContract(JsonSerializerOptions options)
    {
        BeginStateWarnings();
        var card = new CardModel { ModelId = new("GIANT_ROCK") };

        Dictionary<string, object?> ReadPileRow()
        {
            var row = Details(card);
            // Deliberately give the UID a different prefix from the live card's ID.
            row["uid"] = "STRIKE_IRONCLAD#0";
            AttachScenarioCardId(row, card);
            return row;
        }

        var enabled = BuildStateWithScenarioCardIds(true, "1", ReadPileRow);
        Check(enabled[ScenarioCardIdsKey] is 1 && Equals(enabled["id"], "GIANT_ROCK")
            && Equals(enabled["uid"], "STRIKE_IRONCLAD#0") && !Reasons(enabled).ContainsKey("id"),
            "passive opt-in reads the current model ID independently of the UID");
        Check(!ReadPileRow().ContainsKey("id"), "the option ends as soon as the opted-in build returns");

        card.ThrowOn.Add("id");
        foreach (var (passive, requested) in new (bool, string?)[] { (true, null), (false, "1"), (true, "0"), (true, "") })
        {
            var ordinary = BuildStateWithScenarioCardIds(passive, requested, ReadPileRow);
            Check(!ordinary.ContainsKey(ScenarioCardIdsKey) && !ordinary.ContainsKey("id")
                && !Reasons(ordinary).ContainsKey("id") && _stateWarnings.Count == 0,
                $"subsequent read passive={passive}, option={requested ?? "(absent)"} skips the ID getter");
        }

        var failed = BuildStateWithScenarioCardIds(true, "1", ReadPileRow);
        Check(failed[ScenarioCardIdsKey] is 1 && failed["id"] is null && Equals(failed["uid"], "STRIKE_IRONCLAD#0")
            && Equals(failed["type"], "Attack") && Reasons(failed)["id"] == "InvalidOperationException: id failed"
            && _stateWarnings.Single().StartsWith("card.id:"), "ID failure preserves the row and reports the field reason");
        using (var json = JsonDocument.Parse(JsonSerializer.Serialize(failed, options)))
            Check(json.RootElement.GetProperty(ScenarioCardIdsKey).GetInt32() == 1
                && json.RootElement.GetProperty("id").ValueKind == JsonValueKind.Null
                && json.RootElement.GetProperty("unavailable_reasons").GetProperty("id").GetString() == Reasons(failed)["id"],
                "wire uses a numeric contract stamp and keeps the failed ID null with its reason");

        var setup = BuildStateWithScenarioCardIds(true, "1", () => new() { ["state_type"] = "map" });
        var empty = BuildStateWithScenarioCardIds(true, "1", () => new() { ["draw_pile"] = Array.Empty<object>() });
        Check(setup[ScenarioCardIdsKey] is 1 && empty[ScenarioCardIdsKey] is 1,
            "the stamp is present on setup states and when the pile has no rows");

        var failure = new InvalidOperationException("state build failed");
        try
        {
            BuildStateWithScenarioCardIds(true, "1", () => throw failure);
            throw new Exception("the state build should propagate its exception");
        }
        catch (InvalidOperationException ex) when (ReferenceEquals(ex, failure))
        {
            Check(!ReadPileRow().ContainsKey("id"), "a failed build also restores the option before any later state build");
        }
    }
}
