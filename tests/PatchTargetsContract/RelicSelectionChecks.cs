using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

static class RelicSelectionChecks
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static TaskCompletionSource<RelicModel?>? _selection;
    private static TaskCompletionSource<RelicModel>? _acquisition;
    private static List<(RelicModel Relic, Player Player)> _obtained = new();

    internal static void Run(Type mod, Action<bool, string> check, RunState run, Player owner)
    {
        // Reflecting RelicModel._dynamicVars initializes RelicModel's native shader StringNames.
        // Intercept just that native boundary; the production reflection and model values still execute.
        var native = new Harmony("test.relic-shader-names");
        native.Patch(typeof(Godot.StringName).GetConstructor([typeof(string)])!,
            prefix: new HarmonyMethod(typeof(RelicSelectionChecks), nameof(SkipNativeStringName)));
        try { RuntimeHelpers.RunClassConstructor(typeof(RelicModel).TypeHandle); }
        finally { native.UnpatchAll(native.Id); }

        var read = mod.GetMethod("AttachRelicCandidateVars", Static)!;
        var field = typeof(RelicModel).GetField("_dynamicVars", Instance)!;
        var canonicalPear = ModelDb.Relic<Pear>();
        CheckCanonicalPear(mod, check, canonicalPear, field);
        var strawberry = ModelDb.Relic<Strawberry>().ToMutable();
        var pear = canonicalPear.ToMutable();
        var maxHpRelics = new (RelicModel Relic, decimal Amount)[]
        {
            (strawberry, 7), (pear, 10), (ModelDb.Relic<Mango>().ToMutable(), 14),
            (ModelDb.Relic<NutritiousOyster>().ToMutable(), 11), (ModelDb.Relic<LoomingFruit>().ToMutable(), 31)
        };
        Dictionary<string, object?> Vars(RelicModel relic, string section)
        {
            var row = new Dictionary<string, object?>();
            read.Invoke(null, [row, relic, relic.Id.Entry, section]);
            return row;
        }

        foreach (var (relic, amount) in maxHpRelics)
        {
            foreach (string section in new[] { "relic_select", "treasure" })
            {
                check(Vars(relic, section)["vars"] is Dictionary<string, object?> values && values.Count == 1
                    && Equals(values["MaxHp"], amount), section + " uses the real " + relic.Id.Entry + " model amount");
            }
        }
        var changed = new DynamicVarSet([new MaxHpVar(26)]);
        field.SetValue(pear, changed);
        check(Vars(pear, "relic_select")["vars"] is Dictionary<string, object?> custom && Equals(custom["MaxHp"], 26m)
            && ReferenceEquals(field.GetValue(pear), changed), "candidate amount comes from the displayed instance");
        field.SetValue(pear, new DynamicVarSet([new DynamicVar("MaxHp", 3)]));
        var wrongType = Vars(pear, "treasure");
        check(wrongType["vars"] is Dictionary<string, object?> bad && bad["MaxHp"] == null
            && wrongType["unavailable_reasons"] is Dictionary<string, string> wrong && wrong.ContainsKey("vars.MaxHp"),
            "an unusable MaxHp produces a field-level reason");
        field.SetValue(pear, null);
        var uninitialized = Vars(pear, "relic_select");
        check(uninitialized["vars"] == null && uninitialized["unavailable_reasons"] is Dictionary<string, string> missing
            && missing.ContainsKey("vars") && field.GetValue(pear) == null, "observation never initializes a mutable candidate's vars");
        var circlet = ModelDb.Relic<Circlet>().ToMutable();
        field.SetValue(circlet, changed);
        check(!Vars(circlet, "treasure").ContainsKey("vars"), "an unrelated ID has no candidate vars");

        var start = mod.GetMethod("StartRelicSelectScenario", Static);
        bool verification = Environment.GetEnvironmentVariable("EXPECT_RELIC_SELECT_VERIFICATION") == "1";
        var capabilities = (Dictionary<string, object?>)mod.GetMethod("BuildScenarioCapabilities", Static)!.Invoke(null, null)!;
        check(Equals(capabilities.GetValueOrDefault("relic_select_setup"), verification ? (object)1 : null),
            "only a verification build advertises the setup capability");
        check((start != null) == verification && (mod.GetNestedType("RelicSelectScenarioInvocation", BindingFlags.NonPublic) != null) == verification,
            "only a verification build includes the setup handler and invocation scope");
        var data = new Dictionary<string, JsonElement> { ["case"] = JsonSerializer.SerializeToElement("A") };
        if (start != null)
        {
            var disabled = (Dictionary<string, object?>)start.Invoke(null, [run, owner, data])!;
            check(Equals(disabled["status"], "error") && disabled["error"]!.ToString()!.Contains("dev_console_enabled"),
                "verification build refuses setup with dev_console disabled before touching the game scene");
        }

        var originalNetId = LocalContext.NetId;
        LocalContext.NetId = owner.NetId;
        try
        {
            var selector = typeof(RelicSelectCmd).GetMethod(nameof(RelicSelectCmd.FromChooseARelicScreen))!;
            var prefix = mod.GetMethod("DecisionSelectionOpened", Static)!;
            var postfix = mod.GetMethod("DecisionSelectionTaskRelic", Static)!;
            var decision = mod.GetMethod("BuildDecisionContext", Static)!;
            var inputType = mod.GetNestedType("RelicSelectionInput", BindingFlags.NonPublic)!;
            var offered = new RelicModel[] { strawberry, pear };
            object?[] args = [selector, new object[] { owner, offered }, null];
            run.PushRoom(new EventRoom(ModelDb.Event<Neow>()));
            try
            {
                var scopeField = mod.GetField("_relicSelectInvocation", Static);
                if (scopeField != null)
                    scopeField.SetValue(null, Activator.CreateInstance(scopeField.FieldType, ["A", owner, offered]));
                try { prefix.Invoke(null, args); }
                finally { scopeField?.SetValue(null, null); }
            }
            finally { run.PopCurrentRoom(); }
            var pending = new TaskCompletionSource<RelicModel?>();
            postfix.Invoke(null, [pending.Task, args[2]]);
            Dictionary<string, object?> Context(IReadOnlyList<object?> shown) =>
                (Dictionary<string, object?>)decision.Invoke(null, ["relic", shown, run, null, null, null, Activator.CreateInstance(inputType, nonPublic: true)])!;
            run.PushRoom(new RestSiteRoom());
            try
            {
                var ctx = Context(offered);
                check(Equals(ctx["selector"], selector.Name) && Equals(ctx["chooser_player_id"], owner.NetId.ToString())
                    && Equals(ctx["in_combat"], false), "the production prefix records the actual arguments and local chooser");
                check(ctx["origin_room"] is Dictionary<string, object?> eventOrigin && Equals(eventOrigin["room_type"], "event")
                    && Equals(eventOrigin["event_id"], ModelDb.Event<Neow>().Id.Entry),
                    "the event origin is captured when the command starts, before the room changes");
                check(Equals(ctx["known"], verification) && ctx["opener"] is Dictionary<string, object?> opener
                    && (verification ? Equals(opener["kind"], "verification_scenario") && Equals(opener["case"], "A") : opener["kind"] == null),
                    "only the active verification invocation identifies the opener");
                check(!Context([pear, strawberry]).ContainsKey("origin_room"), "reordered references do not borrow an origin");
                pending.SetCanceled();
                check(Equals(Context(offered)["known"], false) && !Context(offered).ContainsKey("selector"),
                    "cancelled task no longer matches");

                prefix.Invoke(null, args);
                var restTask = new TaskCompletionSource<RelicModel?>();
                postfix.Invoke(null, [restTask.Task, args[2]]);
                ctx = Context(offered);
                check(ctx["origin_room"] is Dictionary<string, object?> restOrigin && Equals(restOrigin["room_type"], "rest_site")
                    && !restOrigin.ContainsKey("event_id"), "the real RestSiteRoom supplies its own room type");
                check(ctx["opener"] is Dictionary<string, object?> ordinary && ordinary["kind"] == null,
                    "a later call does not inherit the verification opener");
                restTask.SetResult(null);
                check(!Context(offered).ContainsKey("selector"), "completed task no longer matches");
            }
            finally { run.PopCurrentRoom(); }

            if (verification) CheckHarnessAwait(mod, check, owner, offered);
        }
        finally { LocalContext.NetId = originalNetId; }
    }

    private static void CheckCanonicalPear(Type mod, Action<bool, string> check, Pear pear, FieldInfo field)
    {
        check(pear.IsCanonical && field.GetValue(pear) == null, "ModelDb Pear starts with an uninitialized canonical set");

        // Supply a local text table and bypass the global pool lookup in this partial ModelDb.
        // The row builder, model values and game text formatter are all real.
        var locType = typeof(LocManager);
        var locator = (LocManager)RuntimeHelpers.GetUninitializedObject(locType);
        locType.GetField("_tables", Instance)!.SetValue(locator, new Dictionary<string, LocTable>
        {
            ["relics"] = new("relics", new()
            {
                ["PEAR.title"] = "Pear",
                ["PEAR.description"] = "Gain {MaxHp} Max HP."
            })
        });
        locType.GetProperty(nameof(LocManager.CultureInfo))!.SetValue(locator, CultureInfo.InvariantCulture);
        locType.GetMethod("LoadLocFormatters", Instance)!.Invoke(locator, null);
        var instance = locType.GetProperty(nameof(LocManager.Instance))!;
        var previousLocator = LocManager.Instance;
        var pool = new Harmony("test.relic-candidate-pool");
        pool.Patch(typeof(RelicModel).GetProperty(nameof(RelicModel.Pool))!.GetMethod!,
            prefix: new HarmonyMethod(typeof(RelicSelectionChecks), nameof(UseSharedRelicPool)));
        try
        {
            instance.SetValue(null, locator);
            var build = mod.GetMethod("BuildRelicCandidate", Static)!;
            foreach (string section in new[] { "treasure", "relic_select" })
            {
                var row = (Dictionary<string, object?>)build.Invoke(null, [pear, 0, section])!;
                check(row["vars"] is Dictionary<string, object?> values && Equals(values["MaxHp"], 10m)
                    && Equals(row["description"], "Gain 10 Max HP."), section + " renders the canonical Pear's amount and description");
                check(field.GetValue(pear) == null, section + " leaves the canonical Pear's cache empty");
            }
        }
        finally
        {
            instance.SetValue(null, previousLocator);
            pool.UnpatchAll(pool.Id);
        }
    }

    private static bool UseSharedRelicPool(RelicModel __instance, ref RelicPoolModel __result)
    {
        if (__instance is not Pear) return true;
        __result = new SharedRelicPool();
        return false;
    }

    private static void CheckHarnessAwait(Type mod, Action<bool, string> check, Player owner, RelicModel[] offered)
    {
        var commands = new Harmony("test.relic-scenario-commands");
        var invoke = mod.GetMethod("RunRelicSelectScenario", Static)!;
        var scope = mod.GetField("_relicSelectInvocation", Static)!;
        var begin = new HarmonyMethod(typeof(RelicSelectionChecks), nameof(InterceptSelection)) { priority = Priority.Last };
        try
        {
            commands.Patch(typeof(RelicSelectCmd).GetMethod(nameof(RelicSelectCmd.FromChooseARelicScreen))!, prefix: begin);
            commands.Patch(typeof(RelicCmd).GetMethod(nameof(RelicCmd.Obtain), [typeof(RelicModel), typeof(Player), typeof(int)])!,
                prefix: new HarmonyMethod(typeof(RelicSelectionChecks), nameof(InterceptObtain)));

            Task Start(string scenarioCase, IReadOnlyList<RelicModel> candidates)
            {
                _selection = new();
                _acquisition = new();
                _obtained.Clear();
                var invocation = Activator.CreateInstance(scope.FieldType, [scenarioCase, owner, candidates])!;
                var task = (Task)invoke.Invoke(null, [invocation])!;
                check(!task.IsCompleted && scope.GetValue(null) == null && _obtained.Count == 0,
                    "the scenario suspends while awaiting a choice and releases its synchronous opener scope");
                return task;
            }

            var select = Start("A", offered);
            _selection!.SetResult(offered[1]);
            check(!select.IsCompleted && _obtained.Count == 1 && ReferenceEquals(_obtained[0].Relic, offered[1])
                && ReferenceEquals(_obtained[0].Player, owner), "a result hands the same relic and player to Obtain and awaits the effect");
            _acquisition!.SetResult(offered[1]);
            select.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();

            var skip = Start("B", [ModelDb.Relic<Circlet>().ToMutable(), ModelDb.Relic<JeweledMask>().ToMutable()]);
            _selection!.SetResult(null);
            skip.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            check(_obtained.Count == 0, "a skipped scenario completes without invoking Obtain");
        }
        finally { commands.UnpatchAll(commands.Id); }
    }

    private static bool InterceptSelection(ref Task<RelicModel?> __result)
    {
        __result = _selection!.Task;
        return false;
    }

    private static bool InterceptObtain(RelicModel relic, Player player, ref Task<RelicModel> __result)
    {
        _obtained.Add((relic, player));
        __result = _acquisition!.Task;
        return false;
    }

    private static bool SkipNativeStringName() => false;
}
