using System.Text.Json;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;

namespace STS2_MCP;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length > 1)
        {
            Console.Error.WriteLine("Usage: PlayCardResponseContract [capture-directory]");
            return 2;
        }

        try
        {
            if (args.Length == 1)
                CaptureChecks.Verify(args[0]);
            else
                McpMod.CheckResponses();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}

public static partial class McpMod
{
    internal static void CheckResponses()
    {
        var strike = new CardModel("STRIKE_IRONCLAD#0", "ストライク");
        var blocked = new CardModel("STRIKE_IRONCLAD#1", "封じられた一撃", UnplayableReason.BlockedByHook);
        var blockedByCard = new CardModel("STRIKE_IRONCLAD#2", "条件付きの一撃", UnplayableReason.BlockedByCardLogic);
        var enemy = new Creature(7, "CUBEX_CONSTRUCT_0", true, new Monster("キューベックス"));
        var secondEnemy = new Creature(8, "CUBEX_CONSTRUCT_1", true);
        var deadEnemy = new Creature(9, "CUBEX_CONSTRUCT_2", false);
        CardModel[] hand = [strike, blocked, blockedByCard];
        string[] handUids = hand.Select(card => card.Uid).ToArray();
        const string missingUid = "DEFEND_IRONCLAD#0";
        const string missingTarget = "ABSENT_E1758_TARGET";
        var requests = RunManager.Instance.ActionQueueSynchronizer.Requests;
        int cases = 0;

        void CardResponse(string name, object action, Action<JsonElement> verify,
            CardModel? enqueuedCard = null, Creature? enqueuedTarget = null, bool oneAlive = false, bool pretty = false)
        {
            requests.Clear();
            ICombatState combat = new CombatState(oneAlive ? [enemy, deadEnemy] : [enemy, secondEnemy, deadEnemy]);
            CombatManager.Instance.State = combat;
            var player = new Player(new Creature(1, "PLAYER", true) { CombatState = combat }, new(new(hand)));
            var data = JsonSerializer.SerializeToElement(action).Deserialize<Dictionary<string, JsonElement>>()!;
            using var response = new HttpListenerResponse();
            SendJson(response, EnsureStatus(ExecutePlayCard(player, data)), pretty);
            using var body = ReadResponse(response, 200, name);
            verify(body.RootElement);
            if (enqueuedCard == null)
                Contract.Check(requests.Count == 0, $"{name}: rejected before enqueue");
            else
                Contract.Check(requests.Count == 1 && ReferenceEquals(requests[0].Card, enqueuedCard)
                    && ReferenceEquals(requests[0].Target, enqueuedTarget), $"{name}: enqueue the selected card and target once");
            cases++;
        }

        CardResponse("UID takes precedence over a valid index",
            new { card_uid = missingUid, card_index = 0, target = enemy.EntityId },
            body => Contract.HandRejection(body, missingUid, handUids));
        CardResponse("index out of range", new { index = hand.Length, target = enemy.EntityId },
            body => Contract.ErrorText(body, $"card_index {hand.Length}", "out of range", $"hand has {hand.Length} cards"));
        CardResponse("selector missing", new { target = enemy.EntityId },
            body => Contract.ErrorText(body, "Missing card selector", "card_uid", "card_index"));
        CardResponse("CanPlay takes precedence over target resolution",
            new { uid = blocked.Uid, target = missingTarget },
            body =>
            {
                string error = Contract.ErrorText(body, blocked.Title, "cannot be played", blocked.Reason.ToString());
                Contract.Check(!error.Contains(missingTarget, StringComparison.Ordinal), "CanPlay reports its own reason");
            }, pretty: true);
        CardResponse("a different CanPlay reason", new { card_uid = blockedByCard.Uid, target = enemy.EntityId },
            body => Contract.ErrorText(body, blockedByCard.Title, "cannot be played", blockedByCard.Reason.ToString()));
        CardResponse("unknown entity target", new { card_uid = strike.Uid, target = missingTarget },
            body => Contract.TargetRejection(body, missingTarget));
        CardResponse("dead entity target", new { card_uid = strike.Uid, target = deadEnemy.EntityId },
            body => Contract.TargetRejection(body, deadEnemy.EntityId));
        CardResponse("target required with multiple living enemies", new { card_uid = strike.Uid },
            body => Contract.ErrorText(body, strike.Title, "requires a target", "2 enemies alive"));
        CardResponse("valid UID and entity target", new { card_uid = strike.Uid, target = enemy.EntityId },
            body => Contract.Acceptance(body, strike.Title), strike, enemy);
        CardResponse("valid index and numeric combat ID", new { card_index = 0, target = secondEnemy.CombatId },
            body => Contract.Acceptance(body, strike.Title), strike, secondEnemy);
        CardResponse("one living enemy with omitted target", new { card_uid = strike.Uid },
            body => Contract.Acceptance(body, strike.Title), strike, enemy, oneAlive: true);

        void HttpError(int statusCode, string reason, Action<HttpListenerResponse> send, bool retry = false)
        {
            using var response = new HttpListenerResponse();
            send(response);
            using var body = ReadResponse(response, statusCode, $"HTTP {statusCode}");
            string error = Contract.ErrorText(body.RootElement, reason);
            Contract.Check(error == reason, $"HTTP {statusCode}: preserve the supplied reason");
            if (retry)
                Contract.Check(body.RootElement.GetProperty("retry").GetBoolean(), $"HTTP {statusCode}: retry=true");
            else
                Contract.Check(!body.RootElement.TryGetProperty("retry", out var value) || value.ValueKind == JsonValueKind.False,
                    $"HTTP {statusCode}: no retry indication");
            cases++;
        }

        const string invalidJson = "Invalid JSON";
        const string actionFailure = "Action failed: 呼び出し失敗";
        const string unavailable = "main thread queue is full (32 pending); the game is not processing frames";
        HttpError(400, invalidJson, response => SendError(response, 400, invalidJson));
        HttpError(500, actionFailure, response => SendError(response, 500, actionFailure, pretty: true));
        HttpError(503, unavailable, response => SendUnavailable(response, unavailable), retry: true);
        Console.WriteLine($"play_card HTTP 応答の契約試験 {cases} 件成功");
    }

    private static JsonDocument ReadResponse(HttpListenerResponse response, int statusCode, string name)
    {
        byte[] bytes = response.OutputStream.ToArray();
        Contract.Check(response.StatusCode == statusCode, $"{name}: HTTP {statusCode}");
        Contract.Check(response.ContentType == "application/json; charset=utf-8", $"{name}: JSON with UTF-8 charset");
        Contract.Check(response.ContentLength64 == bytes.LongLength && bytes.Length > 0, $"{name}: byte length");
        Contract.Check(response.Closed, $"{name}: response closed");
        return JsonDocument.Parse(bytes);
    }
}

internal static class Contract
{
    internal static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    internal static string Text(JsonElement value, string key)
    {
        string? text = value.GetProperty(key).GetString();
        return !string.IsNullOrWhiteSpace(text) ? text : throw new InvalidOperationException($"{key}: missing text");
    }

    internal static string ErrorText(JsonElement body, params string[] fragments)
    {
        Check(Text(body, "status") == "error", "response status=error");
        string error = Text(body, "error");
        foreach (string fragment in fragments)
            Check(error.Contains(fragment, StringComparison.Ordinal), $"error must contain '{fragment}': {error}");
        return error;
    }

    internal static void HandRejection(JsonElement body, string uid, string[] hand)
    {
        ErrorText(body, uid, "is not in hand", string.Join(", ", hand));
    }

    internal static void TargetRejection(JsonElement body, string target)
    {
        ErrorText(body, target, "not found among alive enemies");
    }

    internal static void Acceptance(JsonElement body, string title)
    {
        Check(Text(body, "status") == "ok", "response status=ok");
        string message = Text(body, "message");
        Check(message.Contains("Playing", StringComparison.Ordinal) && message.Contains(title, StringComparison.Ordinal),
            $"acceptance message for '{title}': {message}");
    }
}
