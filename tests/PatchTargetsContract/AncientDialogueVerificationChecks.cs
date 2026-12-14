using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Ancients;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;

static class AncientDialogueVerificationChecks
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
    private const BindingFlags DeclaredInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private const string HarmonyId = "com.sts2mcp.ancient_dialogue_verification";

    internal static void Run(Type mod, Action<bool, string> check, bool verification)
    {
        var layout = typeof(NAncientEventLayout);
        check(layout.GetField("_currentDialogueLine", DeclaredInstance)?.FieldType == typeof(int),
            "NAncientEventLayout declares _currentDialogueLine as int");
        check(layout.GetField("_dialogue", DeclaredInstance)?.FieldType == typeof(List<AncientDialogueLine>),
            "NAncientEventLayout declares _dialogue as List<AncientDialogueLine>");
        check(typeof(NEventOptionButton).GetProperty("Index", DeclaredInstance)?.PropertyType == typeof(int),
            "NEventOptionButton declares Index as int");

        var start = mod.GetMethod("StartAncientDialogueScenario", Static);
        var capabilities = (Dictionary<string, object?>)mod.GetMethod("BuildScenarioCapabilities", Static)!.Invoke(null, null)!;
        check(Equals(capabilities.GetValueOrDefault("ancient_dialogue_setup"), verification ? (object)1 : null),
            "only the verification build advertises ancient dialogue setup");
        check((start != null) == verification && (mod.GetMethod("InstallAncientDialogueScenario", Static) != null) == verification,
            "only the verification build includes the entry handler and patch installer");

        var setup = AccessTools.DeclaredMethod(typeof(NEventRoom), "SetupLayout", Type.EmptyTypes);
        var getDialogues = AccessTools.DeclaredMethod(typeof(AncientDialogueSet), nameof(AncientDialogueSet.GetValidDialogues),
            [typeof(ModelId), typeof(int), typeof(int), typeof(bool)]);
        check(setup != null && getDialogues != null, "dialogue setup targets exist in the game assembly");
        check((Harmony.GetPatchInfo(setup)?.Prefixes.Any(p => p.owner == HarmonyId && p.PatchMethod.Name == "BindAncientDialogueScenario") == true) == verification &&
            (Harmony.GetPatchInfo(setup)?.Postfixes.Any(p => p.owner == HarmonyId && p.PatchMethod.Name == "TrackAncientDialogueSetup") == true) == verification,
            "only the verification build binds and tracks the exact room setup");
        check((Harmony.GetPatchInfo(getDialogues)?.Prefixes.Any(p => p.owner == HarmonyId && p.PatchMethod.Name == "ApplyAncientDialogueScenario") == true) == verification,
            "only the verification build patches the visit-count call");

        if (start != null)
        {
            check(mod.GetField("_ancientDialogueScenarioAvailable", Static)!.GetValue(null) is true, "both verification patches installed");
            var data = new Dictionary<string, JsonElement> { ["event_id"] = JsonSerializer.SerializeToElement("NEOW") };
            var refused = (Dictionary<string, object?>)start.Invoke(null, [null, null, data])!;
            check(refused["status"] is "error" && refused["error"] is string error && error.Contains("dev_console_enabled"),
                "console-disabled verification refuses before accessing the run or scene");
        }

        foreach (var type in new[] { typeof(Ironclad), typeof(Silent), typeof(Regent), typeof(Necrobinder), typeof(Defect) })
            ModelDb.Inject(type);
        var character = ModelDb.Character<Ironclad>().Id;
        foreach (var type in new[] { typeof(Darv), typeof(Neow), typeof(Tanx), typeof(Vakuu) })
        {
            ModelDb.Inject(type);
            var ancient = ModelDb.GetById<EventModel>(ModelDb.GetId(type));
            var define = AccessTools.DeclaredMethod(type, "DefineDialogues");
            var dialogues = (AncientDialogueSet)define.Invoke(ancient, null)!;
            var first = dialogues.GetValidDialogues(character, 0, 0, true).Single();
            var visitFour = dialogues.GetValidDialogues(character, 4, 4, true).Single();
            check(first.Lines.Count == 1, $"{type.Name}: ordinary first encounter remains one line with no invocation");
            check(visitFour.VisitIndex == 4 && visitFour.Lines.Count == 3, $"{type.Name}: the game defines three lines for Ironclad visit four");
        }
    }
}
