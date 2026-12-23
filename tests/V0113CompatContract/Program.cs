using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Entities.Creatures;

await STS2_MCP.McpMod.RunCompatContract();

namespace STS2_MCP
{
    public static partial class McpMod
    {
        private const string Version = "test-mod";
        private const string BuildCommit = "test-mod-commit";
        private const int StateSchemaVersion = 12;
        private const string StateSchema = "3.17.0";
        private static readonly List<string> ShopWarnings = [];
        // The live rest site observer is exercised by CardSelectContract.
        private sealed class RoomInputObservation { internal NProceedButton? Proceed => throw new InvalidOperationException(); }
        private static RoomInputObservation? ObserveRoomInput(RunState run, RestSiteRoom? room, Player player) => null;
        private static Dictionary<string, object?> RoomInputUnavailable(RoomInputObservation input) => throw new InvalidOperationException();
        private static int Checks;
        private static void Check(bool condition, string message)
        {
            Checks++;
            if (!condition) throw new Exception(message);
        }
        private static string? SafeGetText(Func<string?> read) => read();
        private static string Flatten(string text) => text.Replace('\n', ' ').Replace('\r', ' ');
        private static void Warn(string context, Exception ex)
        {
            if (!context.StartsWith("shop.", StringComparison.Ordinal)
                && !context.StartsWith("fake_merchant.shop.", StringComparison.Ordinal)
                && !context.StartsWith("treasure.", StringComparison.Ordinal)) throw new Exception(context, ex);
            ShopWarnings.Add($"{context}: {ex.Message}");
        }
        private static void Warn(string context, string message) => Warn(context, new InvalidOperationException(message));
        private static Dictionary<string, object?> Error(string message)
            => new() { ["status"] = "error", ["message"] = message };

        // The published `schema` is semver: MAJOR.MINOR.PATCH, digits only, no leading zeros.
        // The integer schema_version stays frozen at 12 beside it.
        private static void CheckSemverSchema(string sources)
        {
            var semver = new System.Text.RegularExpressions.Regex(@"^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$");
            foreach (var bad in new[] { "12", "1.0", "1.0.0.0", "01.0.0", "1.0.0-beta", "v1.0.0", " 1.0.0", "1.a.0", "" })
                Check(!semver.IsMatch(bad), "semver check rejects " + bad);
            string mod = File.ReadAllText(Path.Combine(sources, "McpMod.cs"));
            var declared = System.Text.RegularExpressions.Regex.Match(mod, @"public const string StateSchema = ""([^""]*)"";");
            Check(declared.Success, "McpMod.cs declares StateSchema");
            string published = declared.Groups[1].Value;
            Check(semver.IsMatch(published), "published schema is well-formed semver: " + published);
            Check(published == StateSchema, "test stub matches the published schema");
            Check(semver.IsMatch((string)NewStateResult()["schema"]!), "stamped schema is well-formed semver");
            // GET / and the Markdown header carry the same constant.
            Check(mod.Contains("[\"schema\"] = StateSchema,") && mod.Contains("[\"schema_version\"] = StateSchemaVersion,"),
                "GET / hello carries schema and the deprecated schema_version");
            // The Markdown header line, built by the production helper from a stamped state.
            Check(FormatStampLine(NewStateResult("menu")) == $"mod {Version}+{BuildCommit} · schema {StateSchema} (schema_version 12)",
                "Markdown header line shows the semver and the deprecated integer");
            Check(FormatStampLine(new() { ["mod_version"] = "0.4.0", ["schema"] = "1.2.3" }) == "mod 0.4.0 · schema 1.2.3",
                "Markdown header without the integer or commit");
            Check(FormatStampLine(new() { ["mod_version"] = "0.4.0", ["schema_version"] = 12 }) == "mod 0.4.0 · schema_version 12",
                "Markdown header never labels the integer as the semver schema");
            string formatting = File.ReadAllText(Path.Combine(sources, "McpMod.Formatting.cs"));
            Check(formatting.Contains("sb.AppendLine(FormatStampLine(state));"), "FormatAsMarkdown writes the stamp line");
            string recorder = File.ReadAllText(Path.Combine(sources, "CombatRecorder.cs"));
            Check(recorder.Contains("[\"state_schema_semver\"] = McpMod.StateSchema,")
                && recorder.Contains("[\"state_schema\"] = McpMod.StateSchemaVersion,"),
                "record_open.mod carries state_schema_semver beside the deprecated state_schema");
        }

        public static async Task RunCompatContract()
        {
            static Dictionary<string, object?> Preview(int damage, int? hits, string key = "HitCount", Power? power = null,
                bool repeat = false, string? cardId = null, bool vulnerable = false, bool lostHp = false)
            {
                var values = new Dictionary<string, object?> { ["Damage"] = damage };
                if (hits != null) values[key] = hits.Value;
                if (repeat) values["Repeat"] = 1;
                var target = new Creature();
                if (power != null) target.Powers.Add(power);
                var preview = new Dictionary<string, object?>();
                AddCardPreviewValues(preview, values, target, cardId, vulnerable, lostHp);
                return preview;
            }
            static Dictionary<string, object?> Cap(Dictionary<string, object?> preview)
                => (Dictionary<string, object?>)preview["damage_cap"]!;

            // Supply previewed values directly to exercise the MOD projection.
            foreach (var (damage, hits, key, total, label) in new[]
            {
                (5, 2, "HitCount", 10, "TwinStrike"),
                (3, 3, "HitCount", 9, "SwordBoomerang"),
                (3, 4, "HitCount", 12, "SwordBoomerang+"),
                (5, 4, "CalculatedHits", 20, "TearAsunder with Repeat=1"),
                (5, 3, "CalculatedHits", 15, "Flechettes"),
                (5, 0, "CalculatedHits", 0, "Flechettes with no skills"),
                (5, 1, "CalculatedHits", 5, "one computed hit")
            })
            {
                var preview = Preview(damage, hits, key, repeat: key == "CalculatedHits");
                Check(Equals(preview["hits"], hits) && Equals(preview["total_damage"], total), label);
                Check(!preview.ContainsKey("damage_cap"), "uncapped target");
                var intangible = Preview(1, hits, key, new IntangiblePower());
                Check(Equals(intangible["total_damage"], hits) && Equals(Cap(intangible)["per_hit_max"], 1),
                    label + " retains the already capped preview");
            }
            foreach (int repeat in new[] { 1, 3 })
            {
                var preview = Preview(19, repeat, "Repeat", new SlipperyPower(1));
                Check(!preview.ContainsKey("hits") && !preview.ContainsKey("total_damage"), "Repeat alone is not a hit count");
                Check(Equals(preview["damage"], 19) && !Cap(preview).ContainsKey("effective_damage"),
                    "Repeat and Slippery do not cause a second cap calculation");
            }
            foreach (string cardId in new[] { "DISMANTLE", "SPITE" })
            foreach (bool condition in new[] { false, true })
            foreach (int previewHits in new[] { 2, 3, 4 }) // base, Thumbscrew / Spite+, Spite+ with Thumbscrew
            {
                bool vulnerable = cardId == "DISMANTLE" && condition;
                bool lostHp = cardId == "SPITE" && condition;
                int expectedHits = condition ? previewHits : 1;
                var values = new Dictionary<string, object?> { ["HitCount"] = previewHits };
                Check(ResolveCardPreviewHitCount(values, cardId, vulnerable, lostHp) == expectedHits,
                    $"{cardId}: pure conditional hit count, preview={previewHits}, condition={condition}");
                int damage = cardId == "DISMANTLE" ? 8 : 5;
                var preview = Preview(damage, previewHits, cardId: cardId, vulnerable: vulnerable, lostHp: lostHp);
                Check(Equals(preview["hits"], expectedHits) && Equals(preview["total_damage"], damage * expectedHits),
                    $"{cardId}: corrected count drives total damage");
                var slippery = Preview(5, previewHits, power: new SlipperyPower(1), cardId: cardId,
                    vulnerable: vulnerable, lostHp: lostHp);
                Check(Equals(slippery["total_damage"], 5 * expectedHits) && !Cap(slippery).ContainsKey("effective_damage"),
                    $"{cardId}: corrected hit count multiplies the observed value, including Block");
            }
            Check(Equals(Preview(8, 2, cardId: "DISMANTLE", lostHp: true)["hits"], 1), "Dismantle ignores owner HP loss");
            Check(Equals(Preview(5, 2, cardId: "SPITE", vulnerable: true)["hits"], 1), "Spite ignores target Vulnerable");
            Check(ResolveCardPreviewHitCount(new() { ["Repeat"] = 3 }, "DISMANTLE", false, false) == null,
                "conditional correction does not invent a missing attack count");
            var hardToKill = Preview(8, 4, "CalculatedHits", new HardToKillPower(3), true);
            Check(Equals(hardToKill["damage"], 8) && Equals(hardToKill["total_damage"], 32)
                && Equals(Cap(hardToKill)["per_hit_max"], 3) && ((string)Cap(hardToKill)["note"]!).Contains("after Block"),
                "HardToKill caps HP loss, so a preview including Block may be above per_hit_max");
            var intangibleCap = Cap(Preview(1, null, power: new IntangiblePower()));
            Check(Equals(intangibleCap["per_hit_max"], 1)
                && (string?)intangibleCap["note"] == "damage before Block and HP loss after Osty each capped at 1",
                "Intangible cap metadata describes both ModifyDamageCap and ModifyHpLostAfterOsty");
            Check(!Preview(5, null).ContainsKey("hits"), "single hit without count keeps old shape");
            var both = new Dictionary<string, object?> { ["Damage"] = 5, ["HitCount"] = 2, ["CalculatedHits"] = 4, ["Repeat"] = 1 };
            var result = new Dictionary<string, object?>();
            AddCardPreviewValues(result, both, new Creature());
            Check(Equals(result["hits"], 2) && Equals(result["total_damage"], 10), "HitCount wins all three");
            var shell = (Dictionary<string, object?>)Preview(5, 4, power: new HardenedShellPower(7))["damage_cap"]!;
            Check(Equals(shell["per_turn_max"], 7) && !shell.ContainsKey("effective_damage"), "per-turn cap unchanged");

            ReleaseInfoManager.Instance.ReleaseInfo = new("v0.114.0", "a7b9a9c0");
            foreach (var type in new[] { "unknown", "menu", "shop", "monster" })
            {
                var state = NewStateResult(type);
                Check(Equals(state["game_version"], "v0.114.0") && Equals(state["game_commit"], "a7b9a9c0"), "release stamp " + type);
                Check(Equals(state["mod_version"], Version) && Equals(state["mod_commit"], BuildCommit)
                    && Equals(state["schema_version"], 12), "independent mod/schema stamp");
                Check(Equals(state["schema"], StateSchema), "every stamped state carries the semver schema " + type);
                Check(state["scenario_capabilities"] is Dictionary<string, object?> caps && Equals(caps["setup_guard"], 1)
                    && Equals(caps["selection_uid"], 1) && Equals(caps["potion_availability"], 1), "every stamped state carries scenario_capabilities (sts2#1037, potion_availability sts2#1012)");
            }
            ReleaseInfoManager.Instance.ReleaseInfo = null;
            Check(NewStateResult()["game_version"] == null && NewStateResult()["game_commit"] == null, "missing release info");

            foreach (bool failInstance in new[] { true, false })
            {
                ReleaseInfoManager.FailInstance = failInstance;
                ReleaseInfoManager.FailReleaseInfo = !failInstance;
                var state = NewStateResult("menu");
                Check(state["game_version"] == null && state["game_commit"] == null,
                    "release exception leaves nullable metadata");
                Check(Equals(state["state_type"], "menu") && Equals(state["mod_version"], Version)
                    && Equals(state["schema_version"], 12) && Equals(state["schema"], StateSchema),
                    "release exception preserves state response");
                ReleaseInfoManager.FailInstance = ReleaseInfoManager.FailReleaseInfo = false;
            }
            ReleaseInfoManager.Instance.ReleaseInfo = new("v0.114.0", "a7b9a9c0");
            Check(Equals(NewStateResult()["game_version"], "v0.114.0"), "release metadata recovers after failure");

            var success = BuildShopPurchaseResult(Task.FromResult(true), 75);
            Check(Equals(success["purchase_success"], true) && Equals(success["purchase_completed"], true), "purchase completed");
            Check(Equals(BuildShopPurchaseResult(Task.FromResult(false), 75)["status"], "error"), "purchase refused");
            Check(Equals(BuildShopPurchaseResult(Task.FromException<bool>(new InvalidOperationException("bad id")), 75)["status"], "error"), "purchase fault");
            Check(Equals(BuildShopPurchaseResult(Task.FromCanceled<bool>(new CancellationToken(true)), 75)["status"], "error"), "purchase cancelled");
            var selection = new TaskCompletionSource<bool>();
            var pending = BuildShopPurchaseResult(selection.Task, 75);
            Check(Equals(pending["status"], "ok") && Equals(pending["purchase_completed"], false)
                && !pending.ContainsKey("purchase_success") && !selection.Task.IsCompleted, "selection remains interactive");
            selection.SetResult(true);
            await ObserveShopPurchase(Task.FromResult(false));
            Check(Godot.GD.Warnings.Count == 1, "eventual failure observed");
            await ObserveShopPurchase(Task.FromException<bool>(new InvalidOperationException("async failure")));
            Check(Godot.GD.Errors.Count == 1, "eventual exception observed");

            var sources = Path.Combine(AppContext.BaseDirectory, "Sources");
            var stateSource = File.ReadAllText(Path.Combine(sources, "McpMod.StateBuilder.cs"));
            var actionSource = File.ReadAllText(Path.Combine(sources, "McpMod.Actions.cs"));
            Check(stateSource.Contains("AddCardPreviewValues(preview, values, enemy, card.Id.Entry,"), "production previews use linked calculation");
            Check(stateSource.Contains("RunManager.Instance.MerchantSynchronizer.GetLocalInventory()")
                && actionSource.Contains("RunManager.Instance.MerchantSynchronizer.PurchaseLocalEntry(entry)"), "new merchant API wired");
            const string proceedDispatch = "\"proceed\" => ExecuteProceed(player, data),";
            Check(actionSource.Contains(proceedDispatch) &&
                File.ReadAllText(Path.Combine(sources, "McpMod.MultiplayerActions.cs")).Contains(proceedDispatch),
                "solo and multiplayer proceed dispatch to the same tested handler");
            Check(stateSource.Contains("var result = NewStateResult();") &&
                File.ReadAllText(Path.Combine(sources, "McpMod.MultiplayerState.cs")).Contains("var result = NewStateResult();"), "both state builders stamped");
            Check(File.ReadAllText(Path.Combine(sources, "McpMod.cs")).Contains("public const int StateSchemaVersion = 12;"), "published schema is 12 (sts2#1020)");
            Check(File.ReadAllText(Path.Combine(sources, "McpMod.cs")).Contains($"public const string StateSchema = \"{StateSchema}\";"), $"published schema is semver {StateSchema} (schema_version 12 is frozen)");
            CheckSemverSchema(sources);
            CheckShopCardState();
            CheckShopTransactions();
            CheckFakeMerchant();
            CheckHeadlessFakeMerchant();
            CheckShopPickupDeck();
            CheckTreasure();

            var sphere = new Dictionary<string, object?> { ["sphere_id"] = "sphere", ["input_id"] = "big" };
            var sphereState = new Dictionary<string, object?> { ["state_type"] = "crystal_sphere", ["crystal_sphere"] = sphere };
            var beforeToolChange = StateFingerprint(sphereState);
            sphere["divinations_left_text"] = "localized label";
            Check(StateFingerprint(sphereState) == beforeToolChange, "sphere display-only changes do not advance the wait fingerprint");
            sphere["input_id"] = "small";
            Check(StateFingerprint(sphereState) != beforeToolChange, "sphere tool-only change advances the wait fingerprint");

            Console.WriteLine($"Compatibility contract: {Checks} checks passed");
        }
    }
}
