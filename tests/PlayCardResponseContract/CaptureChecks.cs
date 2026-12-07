using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using static STS2_MCP.Contract;

namespace STS2_MCP;

internal static class CaptureChecks
{
    private const string EventsKey = "card_play_events_this_turn";
    private const string StartedKey = "card_plays_started_this_turn";
    private const string FinishedKey = "card_plays_finished_this_turn";

    internal static void Verify(string directory)
    {
        var manifest = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(directory, "manifest.json")));
        Check(manifest.GetProperty("profile").GetInt32() == 2, "manifest: profile 2");
        foreach (string key in new[] { "run_id", "seed", "encounter", "attempt_id", "game_version", "game_commit", "mod_commit", "schema" })
            Text(manifest, key);
        var cases = manifest.GetProperty("cases").EnumerateArray().ToArray();
        Check(cases.Select(row => Text(row, "id")).SequenceEqual(new[] { "A", "B", "C" }), "manifest: capture order A/B/C");

        var a = ReadCase(directory, manifest, cases[0]);
        var b = ReadCase(directory, manifest, cases[1]);
        var c = ReadCase(directory, manifest, cases[2]);
        string missingUid = Text(a.Request, "card_uid");
        string missingTarget = Text(b.Request, "target");
        string targetId = Text(a.Request, "target");
        string strikeUid = Text(b.Request, "card_uid");

        Check(!a.Before.HandUids.Contains(missingUid), "A: requested UID outside hand");
        Check(new[] { "draw_pile", "discard_pile", "exhaust_pile", "play_pile" }.Any(pile =>
            a.Before.Player.GetProperty(pile).EnumerateArray().Any(card => Text(card, "uid") == missingUid)),
            "A: requested UID exists in a visible pile");
        uint combatId = LivingEnemy(a.Before, targetId).GetProperty("combat_id").GetUInt32();
        HandRejection(a.Response, missingUid, a.Before.HandUids);
        SameInput(a.Before, a.After, "A rejection");

        PlayableStrike(b.Before, strikeUid);
        Check(!decimal.TryParse(missingTarget, NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            && b.Before.Enemies.All(enemy => Text(enemy, "entity_id") != missingTarget),
            "B: target is a non-numeric entity ID absent from enemies");
        TargetRejection(b.Response, missingTarget);
        SameInput(b.Before, b.After, "B rejection");

        SameInput(a.After, b.Before, "A after to B before");
        SameInput(b.After, c.Before, "B after to C before");
        Check(Text(c.Request, "card_uid") == strikeUid && Text(c.Request, "target") == targetId,
            "C: same card as B and same target as A");
        var strike = PlayableStrike(c.Before, strikeUid);
        Acceptance(c.Response, Text(strike, "name"));
        Check(LivingEnemy(c.Before, targetId).GetProperty("combat_id").GetUInt32() == combatId
            && LivingEnemy(c.After, targetId).GetProperty("combat_id").GetUInt32() == combatId,
            "C: target remains the same creature and survives");
        Check(c.After.Energy == c.Before.Energy - 1, "C: one energy spent");
        Check(c.After.HandUids.SequenceEqual(c.Before.HandUids.Where(uid => uid != strikeUid)),
            "C: selected UID removed from the hand");
        var previous = c.Before.Events.EnumerateArray().ToArray();
        var current = c.After.Events.EnumerateArray().ToArray();
        Check(current.Length == previous.Length + 2 && previous.Select((row, index) =>
            JsonElement.DeepEquals(row, current[index])).All(equal => equal), "C: ordered history gains exactly two rows");
        ManualPlay(current[^2], "started", strikeUid, targetId, combatId);
        ManualPlay(current[^1], "finished", strikeUid, targetId, combatId);
        OneMoreAttack(c.Before.Started, c.After.Started, StartedKey);
        OneMoreAttack(c.Before.Finished, c.After.Finished, FinishedKey);
        Console.WriteLine("play_card 実機採取の原本照合 A/B/C 成功");
    }

    private static Capture ReadCase(string directory, JsonElement manifest, JsonElement entry)
    {
        string id = Text(entry, "id");
        Check(entry.GetProperty("http_status").GetInt32() == 200, $"{id}: HTTP 200");
        var hashes = entry.GetProperty("sha256");

        JsonElement Read(string name)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(directory, id, name));
            string actual = Convert.ToHexString(SHA256.HashData(bytes));
            Check(actual.Equals(Text(hashes, name), StringComparison.OrdinalIgnoreCase), $"{id}/{name}: SHA-256 mismatch");
            return JsonSerializer.Deserialize<JsonElement>(bytes);
        }

        var request = Read("request.json");
        Check(Text(request, "action") == "play_card" && request.GetProperty("wait").GetBoolean(), $"{id}: waited play_card");
        return new Capture(request, Read("response.json"),
            ReadSnapshot(Read("before.json"), manifest, $"{id}/before"), ReadSnapshot(Read("after.json"), manifest, $"{id}/after"));
    }

    private static Snapshot ReadSnapshot(JsonElement state, JsonElement manifest, string context)
    {
        foreach (string key in new[] { "game_version", "game_commit", "mod_commit", "schema" })
            Check(Text(state, key) == Text(manifest, key), $"{context}: {key} matches manifest");
        var run = state.GetProperty("run");
        Check(run.GetProperty("player_count").GetInt32() == 1, $"{context}: solo run");
        foreach (string key in new[] { "floor", "ascension" })
            Check(run.GetProperty(key).GetInt32() == manifest.GetProperty(key).GetInt32(), $"{context}: {key} matches manifest");

        var battle = state.GetProperty("battle");
        var attempt = battle.GetProperty("attempt_identity");
        Check(attempt.GetProperty("known").GetBoolean() && Text(attempt, "attempt_id") == Text(manifest, "attempt_id")
            && battle.GetProperty("round").GetInt32() == manifest.GetProperty("round").GetInt32(),
            $"{context}: same combat attempt and round");
        Check(!state.GetProperty("is_resolving").GetBoolean() && Text(battle, "turn") == "player"
            && battle.GetProperty("is_play_phase").GetBoolean(), $"{context}: stable player input");

        var player = state.GetProperty("player");
        var hand = player.GetProperty("hand").EnumerateArray().ToArray();
        var history = player.GetProperty("combat_history");
        var reasons = history.GetProperty("unavailable_reasons");
        var events = history.GetProperty(EventsKey);
        Check(events.ValueKind == JsonValueKind.Array, $"{context}: ordered play events available");
        foreach (string key in new[] { EventsKey, StartedKey, FinishedKey })
            Check(!reasons.TryGetProperty(key, out _), $"{context}: history {key} must be available");

        var started = history.GetProperty(StartedKey);
        var finished = history.GetProperty(FinishedKey);
        Check(ValidSummary(started) && ValidSummary(finished), $"{context}: play counts available");
        return new Snapshot(player, hand, hand.Select(card => Text(card, "uid")).ToArray(),
            player.GetProperty("energy").GetInt32(), battle.GetProperty("enemies").EnumerateArray().ToArray(),
            events, started, finished);
    }

    private static bool ValidSummary(JsonElement summary)
    {
        var types = CountsByType(summary);
        return types.ContainsKey("Attack") && types.Values.All(count => count >= 0)
            && summary.GetProperty("total").GetInt32() == types.Values.Sum();
    }

    private static Dictionary<string, int> CountsByType(JsonElement summary) =>
        summary.GetProperty("by_type").EnumerateObject().ToDictionary(type => type.Name, type => type.Value.GetInt32());

    private static void SameInput(Snapshot before, Snapshot after, string context)
    {
        Check(before.HandUids.SequenceEqual(after.HandUids), $"{context}: hand UID order unchanged");
        Check(before.Energy == after.Energy, $"{context}: energy unchanged");
        Check(JsonElement.DeepEquals(before.Events, after.Events), $"{context}: ordered play events unchanged");
        Check(JsonElement.DeepEquals(before.Started, after.Started), $"{context}: started counts unchanged");
        Check(JsonElement.DeepEquals(before.Finished, after.Finished), $"{context}: finished counts unchanged");
    }

    private static JsonElement PlayableStrike(Snapshot state, string uid)
    {
        var card = state.Hand.Single(row => Text(row, "uid") == uid);
        Check(Text(card, "id") == "STRIKE_IRONCLAD" && Text(card, "target_type") == "AnyEnemy"
            && !card.GetProperty("is_upgraded").GetBoolean() && card.GetProperty("can_play").GetBoolean()
            && Text(card, "cost") == "1" && state.Energy >= 1, "playable unupgraded Strike costing one energy");
        return card;
    }

    private static JsonElement LivingEnemy(Snapshot state, string targetId)
    {
        var enemy = state.Enemies.Single(row => Text(row, "entity_id") == targetId);
        Check(enemy.GetProperty("alive").GetBoolean(), $"target {targetId} is alive");
        return enemy;
    }

    private static void ManualPlay(JsonElement row, string phase, string uid, string targetId, uint combatId)
    {
        var target = row.GetProperty("target");
        Check(Text(row, "phase") == phase && Text(row, "uid") == uid && !row.GetProperty("is_auto_play").GetBoolean()
            && Text(target, "entity_id") == targetId && target.GetProperty("combat_id").GetUInt32() == combatId,
            $"C: manual {phase} for the requested card and target");
    }

    private static void OneMoreAttack(JsonElement before, JsonElement after, string key)
    {
        var expected = CountsByType(before);
        expected["Attack"]++;
        var actual = CountsByType(after);
        Check(after.GetProperty("total").GetInt32() == before.GetProperty("total").GetInt32() + 1
            && expected.Count == actual.Count
            && expected.All(type => actual.TryGetValue(type.Key, out int count) && count == type.Value),
            $"C: {key} gains exactly one Attack");
    }

    private sealed record Capture(JsonElement Request, JsonElement Response, Snapshot Before, Snapshot After);

    private sealed record Snapshot(JsonElement Player, JsonElement[] Hand, string[] HandUids, int Energy,
        JsonElement[] Enemies, JsonElement Events, JsonElement Started, JsonElement Finished);
}
