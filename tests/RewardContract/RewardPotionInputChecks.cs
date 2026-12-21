using System.Text.Json;
using STS2_MCP.Rewards;

internal static class RewardPotionInputChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var use = new Dictionary<string, JsonElement>
        {
            ["action"] = Json("prepare_reward_potion"), ["mode"] = Json("use"), ["expected_input_id"] = Json("input"),
            ["reward_id"] = Json("r"), ["screen_revision"] = Json("rev"), ["potion_id"] = Json("FRUIT_JUICE"),
            ["slot"] = Json(0), ["expected_potion_id"] = Json("BLOOD_POTION"), ["target"] = Json("player:1")
        };
        check(RewardPotionRequest.TryRead(use, out var request) && request is
            { InputId: "input", Slot: 0, Mode: "use", Target: "player:1", OfferId: "FRUIT_JUICE", HeldId: "BLOOD_POTION" },
            "prepare keeps the exact slot, target and both potion identifiers");
        foreach (var key in use.Keys.Where(key => key != "action"))
        {
            var missing = new Dictionary<string, JsonElement>(use);
            missing.Remove(key);
            check(!RewardPotionRequest.TryRead(missing, out _), "missing " + key + " rejects use");
        }
        foreach (var (key, bad) in new (string, object?)[]
        {
            ("slot", "0"), ("slot", -1), ("slot", 0.5), ("slot", long.MaxValue), ("target", null),
            ("target", 1), ("screen_revision", 4), ("potion_id", ""), ("expected_input_id", true),
            ("expected_reward_session_id", null), ("reward_id", " "), ("expected_potion_id", new[] { "BLOOD_POTION" }),
            ("mode", "replace"), ("index", 0), ("wait", "yes"), ("wait_timeout_ms", "100")
        })
        {
            var invalid = new Dictionary<string, JsonElement>(use) { [key] = Json(bad) };
            check(!RewardPotionRequest.TryRead(invalid, out _), "invalid prepare parameter " + key);
        }
        var discard = new Dictionary<string, JsonElement>(use) { ["mode"] = Json("discard") };
        check(!RewardPotionRequest.TryRead(discard, out _), "discard refuses an extra target");
        discard.Remove("target");
        discard["expected_reward_session_id"] = Json("sphere-rewards");
        check(RewardPotionRequest.TryRead(discard, out request) && request is { SessionId: "sphere-rewards", Target: null },
            "discard accepts the explicit sphere session and no target");

        var held = new object();
        var other = new object();
        var button = new object();
        var offer = new object();
        var original = new RewardPotionInputStamp(new object(), new object(), new object(), new object(),
            "rev:history:can_proceed", [button, offer], "capacity:verdict:hp:procurement", [held, other]);
        var unchanged = original with { RewardObjects = [button, offer], Belt = [held, other] };
        var token = new RewardPotionInputToken(original);
        check(token.Matches(token.Id, unchanged), "re-reading the same observed objects matches the input");
        foreach (var changed in new[]
        {
            original with { Run = new object() },
            original with { Room = new object() },
            original with { Screen = new object() },
            original with { Player = new object() },
            original with { List = "changed session, revision, history or proceed" },
            original with { RewardObjects = [offer, button] },
            original with { RewardObjects = [button, new object()] },
            original with { Belt = [new object(), other] },
            original with { Belt = [other, held] },
            original with { Belt = [held, other, new object()] },
            original with { Decision = "changed slot usability or procurement" }
        })
            check(!token.Matches(token.Id, changed), "any bound decision or object change invalidates the input");

        var after = original with { Belt = [null, other], Decision = "new HP and one opening" };
        check(original.GetSlotResult(after, 0) == "opened", "only the designated original slot opened");
        check(original.GetSlotResult(after, 1) == null, "a different empty slot cannot prove completion");
        check(original.GetSlotResult(after with { Belt = [null, new object()] }, 0) == null,
            "same-ID substitution in a second slot prevents completion");
        var refilled = original with { Belt = [new object(), other] };
        check(original.GetSlotResult(refilled, 0) == "refilled", "a new bottle in only the designated slot is a refill");
        check(original.GetSlotResult(refilled with { Belt = [new object(), new object()] }, 0) == null,
            "a refill cannot also replace a different slot");
        check(original.GetSlotResult(unchanged, 0) == null, "the original bottle must be removed");
        check(original.GetSlotResult(after with { List = "another row was consumed" }, 0) == null,
            "a changing reward list prevents completion");
        var completed = new RewardPotionInputToken(after);
        check(!completed.Matches(token.Id, after) && completed.Matches(completed.Id, after)
            && !completed.Matches(completed.Id, after with { Decision = "procurement became false" }),
            "claim requires the newly observed matching post-action input");
        check(!new RewardPotionInputToken(original).Matches(token.Id, original), "input cannot be replayed across epochs");
    }

    private static JsonElement Json(object? value) => JsonSerializer.SerializeToElement(value);
}
