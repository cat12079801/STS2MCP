using System.Reflection;
using System.Text.Json;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using Row = System.Collections.Generic.Dictionary<string, object?>;

internal static class GridSelectionLogChecks
{
    internal static void Run(Type mod, Action<bool, string> check, Player player)
    {
        const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
        object? Call(string method, params object?[] args) => mod.GetMethod(method, Static)!.Invoke(null, args);

        var combat = new CombatState(runState: player.RunState);
        object attempt = Activator.CreateInstance(mod.Assembly.GetType("STS2_MCP.CombatAttempt")!, combat, 2477, "grid-test")!;
        var store = mod.Assembly.GetType("STS2_MCP.CombatLogStore")!;
        store.GetMethod("Bind", Static)!.Invoke(null, [attempt]);
        Call("RefreshCardUidRegistry", combat);

        var definition = ModelDb.Card<StrikeIronclad>();
        var first = definition.ToMutable();
        var second = definition.ToMutable();
        var outside = definition.ToMutable();
        // Register in reverse argument order, as when a grid displays its cards in a different order.
        var secondUid = (string)Call("GetStableCardUid", second)!;
        var firstUid = (string)Call("GetStableCardUid", first)!;
        var outsideUid = (string)Call("GetStableCardUid", outside)!;
        check(firstUid != secondUid && outsideUid != secondUid && first.Id == second.Id && second.Id == outside.Id
            && first.Pile == null && second.Pile == null && second.CombatState == null, "同名の格子候補が山の外で別々の UID を持つ");

        JsonElement LogSelection(CardModel[]? offered, params CardModel[] chosen)
        {
            var type = mod.Assembly.GetType("STS2_MCP.OpenCardSelection")!;
            object record = Activator.CreateInstance(type)!;
            type.GetProperty("Selector")!.SetValue(record, "FromSimpleGrid");
            type.GetProperty("Candidates")!.SetValue(record, offered);
            Call("LogSelectionResult", record, attempt, Task.FromResult<IEnumerable<CardModel>>(chosen));
            var log = (Row)Call("BuildCombatLogState", attempt, null)!;
            check(log["known"] is true, "格子の UID の欠測はログ全体の欠測にならない");
            var row = ((IEnumerable<Row>)log["rows"]!).Last();
            var options = (JsonSerializerOptions)mod.GetField("_jsonOptions", Static)!.GetValue(null)!;
            return JsonSerializer.SerializeToElement(row, options);
        }

        var selected = LogSelection([first, second], second, first);
        check(selected.GetProperty("offered").EnumerateArray().Select(Uid).SequenceEqual([firstUid, secondUid])
            && selected.GetProperty("chosen").EnumerateArray().Select(Uid).SequenceEqual([secondUid, firstUid])
            && selected.GetProperty("chosen")[0].GetProperty("pile").ValueKind == JsonValueKind.Null
            && !selected.GetProperty("skipped").GetBoolean() && !selected.TryGetProperty("unavailable_reasons", out _),
            "格子の提示と結果は、登録順や同名札の位置に依存せず登録済み UID を公開する");

        var rejected = LogSelection([first, second], outside);
        check(rejected.GetProperty("chosen")[0].GetProperty("uid").ValueKind == JsonValueKind.Null
            && rejected.GetProperty("unavailable_reasons").GetArrayLength() == 1
            && !rejected.GetProperty("skipped").GetBoolean(), "登録済みでも候補外の札は UID が null になり、理由が付く");

        var unseen = definition.ToMutable();
        unseen.Owner = player;
        var previousPiles = player.PlayerCombatState;
        player.ResetCombatState();
        try
        {
            player.PlayerCombatState!.Hand.AddInternal(unseen, silent: true);
            var unregistered = LogSelection([first, unseen], unseen);
            check(unregistered.GetProperty("offered")[1].GetProperty("uid").ValueKind == JsonValueKind.Null
                && unregistered.GetProperty("chosen")[0].GetProperty("uid").ValueKind == JsonValueKind.Null
                && unregistered.GetProperty("chosen")[0].GetProperty("pile").GetString() == nameof(PileType.Hand)
                && unregistered.GetProperty("unavailable_reasons").GetArrayLength() == 1
                && Call("TryGetRegisteredCardUid", unseen, null) is false,
                "戦闘の山にある未登録の札にも、発番せず提示と結果に null と理由を出す");
        }
        finally { typeof(Player).GetProperty(nameof(Player.PlayerCombatState))!.SetValue(player, previousPiles); }

        var skipped = LogSelection([first, second]);
        check(skipped.GetProperty("skipped").GetBoolean() && skipped.GetProperty("chosen").GetArrayLength() == 0
            && !skipped.TryGetProperty("unavailable_reasons", out _), "空結果は空列、候補の UID が揃っていれば理由は無い");
        var missing = LogSelection(null);
        check(missing.GetProperty("skipped").GetBoolean() && missing.GetProperty("chosen").GetArrayLength() == 0
            && missing.GetProperty("offered").ValueKind == JsonValueKind.Null
            && missing.GetProperty("unavailable_reasons").GetArrayLength() == 1, "候補の記録が無い空結果には欠測理由を付ける");

        static string? Uid(JsonElement card) => card.TryGetProperty("uid", out var uid) ? uid.GetString() : null;
    }
}
