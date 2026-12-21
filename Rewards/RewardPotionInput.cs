using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace STS2_MCP.Rewards;

internal sealed record RewardPotionRequest(string Mode, string InputId, string RewardId, string Revision,
    string OfferId, int Slot, string HeldId, string? Target, string? SessionId)
{
    internal const string InputKey = "expected_input_id";
    internal const string SessionKey = "expected_reward_session_id";

    internal static string? ReadString(Dictionary<string, JsonElement> data, string key) =>
        data.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;

    internal static bool TryRead(Dictionary<string, JsonElement> data, out RewardPotionRequest? request)
    {
        request = null;
        if (data.Keys.Any(key => key is not ("action" or "wait" or "wait_timeout_ms" or "mode" or InputKey
                or "reward_id" or "screen_revision" or "potion_id" or "slot" or "expected_potion_id" or "target" or SessionKey)))
            return false;
        if (data.TryGetValue("wait", out var wait) && wait.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || data.TryGetValue("wait_timeout_ms", out var timeout)
                && (timeout.ValueKind != JsonValueKind.Number || !timeout.TryGetInt32(out _)))
            return false;

        var mode = ReadString(data, "mode");
        var target = ReadString(data, "target");
        var session = ReadString(data, SessionKey);
        if (mode is not ("use" or "discard")
            || (mode == "use" ? target == null : data.ContainsKey("target"))
            || (data.ContainsKey(SessionKey) && session == null)
            || ReadString(data, InputKey) is not { } input
            || ReadString(data, "reward_id") is not { } reward
            || ReadString(data, "screen_revision") is not { } revision
            || ReadString(data, "potion_id") is not { } offer
            || ReadString(data, "expected_potion_id") is not { } held
            || !data.TryGetValue("slot", out var number) || number.ValueKind != JsonValueKind.Number
            || !number.TryGetInt32(out int slot) || slot < 0)
            return false;
        request = new RewardPotionRequest(mode, input, reward, revision, offer, slot, held, target, session);
        return true;
    }
}

internal sealed record RewardPotionInputStamp(object Run, object Room, object Player, object Screen,
    string List, object?[] RewardObjects, string Decision, object?[] Belt)
{
    internal bool SameList(RewardPotionInputStamp other) =>
        ReferenceEquals(Run, other.Run) && ReferenceEquals(Room, other.Room)
        && ReferenceEquals(Player, other.Player) && ReferenceEquals(Screen, other.Screen)
        && List == other.List && RewardObjects.SequenceEqual(other.RewardObjects, ReferenceEqualityComparer.Instance);

    internal bool Matches(RewardPotionInputStamp other) =>
        SameList(other) && Decision == other.Decision && Belt.SequenceEqual(other.Belt, ReferenceEqualityComparer.Instance);

    internal string? GetSlotResult(RewardPotionInputStamp after, int slot)
    {
        if (!SameList(after) || Belt.Length != after.Belt.Length || slot < 0 || slot >= Belt.Length
            || Belt[slot] == null || ReferenceEquals(Belt[slot], after.Belt[slot]))
            return null;
        for (int index = 0; index < Belt.Length; index++)
            if (index != slot && !ReferenceEquals(Belt[index], after.Belt[index]))
                return null;
        return after.Belt[slot] == null ? "opened" : "refilled";
    }
}

// A token identifies one observed input. Its value carries no model data or object identity.
internal sealed class RewardPotionInputToken(RewardPotionInputStamp stamp)
{
    internal string Id { get; } = Guid.NewGuid().ToString("N");
    internal RewardPotionInputStamp Stamp { get; } = stamp;
    internal bool Matches(string? expected, RewardPotionInputStamp current) => Id == expected && Stamp.Matches(current);
}
