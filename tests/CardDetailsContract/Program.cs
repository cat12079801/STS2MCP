using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Enchantments;
using MegaCrit.Sts2.Core.Models.Afflictions;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Enchantments;

STS2_MCP.McpMod.RunCardDetailsContract();

namespace STS2_MCP
{
    public static partial class McpMod
    {
        private static int Checks;
        private static void Check(bool condition, string label)
        {
            Checks++;
            if (!condition) throw new Exception(label);
        }
        private static Dictionary<string, object?> Details(CardModel card)
        {
            var row = new Dictionary<string, object?> { ["uid"] = "card-1", ["name"] = "Test", ["cost"] = "1", ["description"] = "Description" };
            AttachCardDetails(row, card);
            return row;
        }
        private static Dictionary<string, object?> Object(Dictionary<string, object?> row, string key)
            => (Dictionary<string, object?>)row[key]!;
        private static Dictionary<string, string> Reasons(Dictionary<string, object?> row)
            => (Dictionary<string, string>)row["unavailable_reasons"]!;
        private static string Markdown(Dictionary<string, object?> row)
        {
            var sb = new StringBuilder();
            AppendCardDetailsMarkdown(sb, row);
            return sb.ToString();
        }
        private static IEnumerable<KeyValuePair<string, DynamicVar>> BrokenEnumeration()
        {
            yield return new("Damage", new DynamicVar(3m));
            throw new InvalidOperationException("enumeration failed");
        }
        private static IEnumerable<CardTag> BrokenTags()
        {
            yield return CardTag.Strike;
            throw new InvalidOperationException("tags enumeration failed");
        }
        // sts2#1019: single-turn Retain / Sly, replay counts, enchantment vars and the Mad Science rider.
        private static void RunCardTurnStateContract(JsonSerializerOptions options)
        {
            string[] turnKeys = { "retain_this_turn", "single_turn_retain", "sly_this_turn", "single_turn_sly",
                "base_replay_count", "extra_replay_this_turn", "enchanted_replay_count" };
            BeginStateWarnings();
            var card = new CardModel();
            var plain = Details(card);
            Check(turnKeys.All(plain.ContainsKey) && plain["retain_this_turn"] is false && plain["single_turn_retain"] is false
                && plain["sly_this_turn"] is false && plain["single_turn_sly"] is false, "every row carries the turn flags; false is a read value");
            Check(Equals(plain["base_replay_count"], 0) && Equals(plain["extra_replay_this_turn"], 0) && Equals(plain["enchanted_replay_count"], 0)
                && Reasons(plain).Count == 0 && _stateWarnings.Count == 0, "zero replays are read values without reasons");
            Check(!plain.ContainsKey("tinker_time_rider"), "only Mad Science rows carry tinker_time_rider");
            Check(!Markdown(plain).Contains("replays") && !Markdown(plain).Contains("this turn only"), "markdown omits default turn state");

            // Single-turn grants are the private flags, distinct from the keyword.
            card.GiveSingleTurnSly();
            card.GiveSingleTurnRetain();
            var granted = Details(card);
            Check(granted["sly_this_turn"] is true && granted["single_turn_sly"] is true && granted["retain_this_turn"] is true && granted["single_turn_retain"] is true,
                "GiveSingleTurnSly / GiveSingleTurnRetain set both the effective and the single-turn flag");
            Check(card.PeekSingleTurn() == (true, true), "reading leaves the flags as they are");
            Check(Markdown(granted).Contains("  - this turn only: retain, sly"), "markdown names the single-turn grants");
            card.EndOfTurnCleanup();
            var cleaned = Details(card);
            Check(cleaned["sly_this_turn"] is false && cleaned["single_turn_sly"] is false && cleaned["single_turn_retain"] is false,
                "EndOfTurnCleanup clears them; the next read follows");
            Check(granted["sly_this_turn"] is true, "earlier snapshot independent of the cleanup");
            card.LocalKeywordSet.Add(CardKeyword.Sly);
            card.GlobalKeywordSet.Add(CardKeyword.Retain);
            var keyword = Details(card);
            Check(keyword["sly_this_turn"] is true && keyword["single_turn_sly"] is false && keyword["retain_this_turn"] is true && keyword["single_turn_retain"] is false,
                "a keyword Sly / Retain is effective but not single-turn");
            card.LocalKeywordSet.Clear();
            card.GlobalKeywordSet.Clear();

            // Replays: BaseReplayCount + ExtraReplayThisTurn through the enchantment's EnchantPlayCount.
            card.BaseReplay = 2;
            card.Extra = 1;
            var replays = Details(card);
            Check(Equals(replays["base_replay_count"], 2) && Equals(replays["extra_replay_this_turn"], 1) && Equals(replays["enchanted_replay_count"], 3),
                "without an enchantment the enchanted count is the sum");
            Check(Markdown(replays).Contains("  - replays: base 2, extra this turn 1, with enchantment 3"), "markdown replay line");
            var spiral = new Spiral { Value = 1 };
            card.Enchanted = spiral;
            var spiralRow = Details(card);
            Check(Equals(spiralRow["enchanted_replay_count"], 4) && spiral.PlayCountCalls == 1, "Spiral adds Times through the game's EnchantPlayCount");
            Check(Object(spiralRow, "enchantment")["dynamic_vars"] is Dictionary<string, object?> spiralVars && spiralVars.Count == 1 && Equals(spiralVars["Times"], 1m),
                "enchantment dynamic_vars carry Times as BaseValue");
            Check(Markdown(spiralRow).Contains("enchantment SPIRAL (amount 1, Times 1)"), "markdown shows the enchantment's vars on its line");
            var glam = new Glam { Value = 1 };
            card.Enchanted = glam;
            card.BaseReplay = 0;
            card.Extra = 0;
            var glamRow = Details(card);
            Check(Equals(glamRow["enchanted_replay_count"], 1) && Equals(Object(glamRow, "enchantment")["status"], "Normal"), "Glam adds Times while Normal");
            glam.StatusValue = EnchantmentStatus.Disabled;
            var glamDisabled = Details(card);
            Check(Equals(glamDisabled["enchanted_replay_count"], 0) && Equals(Object(glamDisabled, "enchantment")["status"], "Disabled")
                && Equals(((Dictionary<string, object?>)Object(glamDisabled, "enchantment")["dynamic_vars"]!)["Times"], 1m),
                "a Disabled Glam keeps its Times but the count no longer includes it");
            using (var json = JsonDocument.Parse(JsonSerializer.Serialize(glamRow, options)))
            {
                Check(json.RootElement.GetProperty("enchanted_replay_count").GetInt32() == 1 && json.RootElement.GetProperty("single_turn_sly").ValueKind == JsonValueKind.False,
                    "wire counts are numbers and flags booleans");
                Check(json.RootElement.GetProperty("enchantment").GetProperty("dynamic_vars").GetProperty("Times").GetDecimal() == 1m, "wire keeps the var name casing");
            }
            var plainEnchant = new EnchantmentModel { ModelId = new("SHARP"), Value = 3 };
            card.Enchanted = plainEnchant;
            var noVars = Details(card);
            Check(Object(noVars, "enchantment")["dynamic_vars"] is Dictionary<string, object?> none && none.Count == 0 && Reasons(noVars).Count == 0,
                "an enchantment without vars has {} (a read value)");
            plainEnchant.SetVars(new DynamicVarSet(new DynamicVar(2m) { Name = "Block" }, new StringVar { Name = "Text" }, new DynamicVar(0m) { Name = "Broken", ThrowBase = true }));
            BeginStateWarnings();
            var partialVars = Details(card);
            var partialMap = (Dictionary<string, object?>)Object(partialVars, "enchantment")["dynamic_vars"]!;
            Check(Equals(partialMap["Block"], 2m) && !partialMap.ContainsKey("Text") && partialMap.ContainsKey("Broken") && partialMap["Broken"] == null
                && Reasons(partialVars).ContainsKey("enchantment.dynamic_vars.Broken"), "StringVar excluded; a single var failure keeps the others");
            plainEnchant.SetVars(new DynamicVarSet { ThrowEnumeration = true });
            var enumFailed = Details(card);
            Check(Object(enumFailed, "enchantment")["dynamic_vars"] == null && Reasons(enumFailed).ContainsKey("enchantment.dynamic_vars")
                && Equals(Object(enumFailed, "enchantment")["id"], "SHARP"), "unreadable var set is null with its reason; id/amount kept");
            Check(Markdown(enumFailed).Contains("vars null (InvalidOperationException: vars failed)"), "markdown shows the vars failure");

            // A null _dynamicVars is refused, not built by the getter.
            BeginStateWarnings();
            plainEnchant.SetVars(null);
            int getterReads = plainEnchant.GetterReads, playCountCalls = plainEnchant.PlayCountCalls;
            var uninitialized = Details(card);
            Check(Object(uninitialized, "enchantment")["dynamic_vars"] == null && Reasons(uninitialized).ContainsKey("enchantment.dynamic_vars")
                && uninitialized["enchanted_replay_count"] == null && Reasons(uninitialized).ContainsKey("enchanted_replay_count"),
                "uninitialized enchantment vars make both reads unavailable");
            Check(!plainEnchant.VarsInitialized && plainEnchant.GetterReads == getterReads && plainEnchant.PlayCountCalls == playCountCalls,
                "no read initialized the set or called EnchantPlayCount");
            Check(Equals(uninitialized["base_replay_count"], 0) && Equals(uninitialized["extra_replay_this_turn"], 0), "the other counts stay readable");
            var warned = new Dictionary<string, object?>();
            EndStateWarnings(warned);
            Check(warned["warnings"] is List<string> nullVarWarnings && nullVarWarnings.Any(w => w.StartsWith("card.enchanted_replay_count:"))
                && nullVarWarnings.Any(w => w.StartsWith("card.enchantment.dynamic_vars:")), "both failures reach warnings");
            card.Enchanted = null;

            // Each getter failure is null with its own reason; the rest of the row survives.
            foreach (string field in new[] { "retain_this_turn", "sly_this_turn", "base_replay_count", "extra_replay_this_turn", "enchanted_replay_count" })
            {
                BeginStateWarnings();
                card.ThrowOn.Add(field);
                var broken = Details(card);
                Check(broken.ContainsKey(field) && broken[field] == null && Reasons(broken)[field].Contains($"{field} failed"), $"{field} failure is null with reason");
                Check(broken["single_turn_sly"] is false && Equals(broken["type"], "Attack"), $"{field} failure keeps the other values");
                Check(Markdown(broken).Contains($"  - {field} null (InvalidOperationException: {field} failed)"), $"{field} failure reason in markdown");
                var response = new Dictionary<string, object?>();
                EndStateWarnings(response);
                Check(response["warnings"] is List<string> warnings && warnings.Any(w => w.StartsWith($"card.{field}:")), $"{field} failure warns");
                using var json = JsonDocument.Parse(JsonSerializer.Serialize(broken, options));
                Check(json.RootElement.GetProperty(field).ValueKind == JsonValueKind.Null && json.RootElement.GetProperty("unavailable_reasons").TryGetProperty(field, out _),
                    $"{field} wire null and reason");
                card.ThrowOn.Clear();
            }

            // Mad Science: the rider enum name, None included.
            BeginStateWarnings();
            var mad = new MadScience();
            Check(Equals(Details(mad)["tinker_time_rider"], "None") && Reasons(Details(mad)).Count == 0, "no rider is the real value None");
            foreach (var rider in Enum.GetValues<TinkerTime.RiderEffect>())
            {
                mad.Rider = rider;
                Check(Equals(Details(mad)["tinker_time_rider"], rider.ToString()), $"rider {rider} uses the game enum name");
            }
            mad.Rider = TinkerTime.RiderEffect.Violence;
            Check(Markdown(Details(mad)).Contains("  - tinker time rider Violence"), "markdown shows the rider");
            mad.ThrowRider = true;
            var madFailed = Details(mad);
            Check(madFailed.ContainsKey("tinker_time_rider") && madFailed["tinker_time_rider"] == null && Reasons(madFailed).ContainsKey("tinker_time_rider"),
                "rider failure is null with its reason");
            Check(Markdown(madFailed).Contains("  - tinker time rider null (InvalidOperationException: rider failed)"), "rider failure in markdown");
            using (var json = JsonDocument.Parse(JsonSerializer.Serialize(madFailed, options)))
                Check(json.RootElement.GetProperty("tinker_time_rider").ValueKind == JsonValueKind.Null, "wire rider null");
            BeginStateWarnings();
        }

        public static void RunCardDetailsContract()
        {
            BeginStateWarnings();
            var card = new CardModel();
            var plain = Details(card);
            Check(plain["affliction"] == null && plain["enchantment"] == null, "known absence is null");
            Check(Object(plain, "dynamic_vars").Count == 0 && Reasons(plain).Count == 0 && _stateWarnings.Count == 0, "known empty values have no failure reasons or warnings");
            Check(Markdown(plain) == "", "plain details omit empty values and leave shape in main row");
            Check(plain["is_upgraded"] is false && plain["is_upgradable"] is true, "unupgraded card reads game upgrade flags");
            Check(plain["tags"] is List<string> noTags && noTags.Count == 0, "known untagged card is an empty list, not null");
            card.UpgradeLevel = 1;
            Check(Details(card)["is_upgraded"] is true && Details(card)["is_upgradable"] is false, "single-level card at max is upgraded and not upgradable");
            card.MaxLevel = 2;
            Check(Details(card)["is_upgraded"] is true && Details(card)["is_upgradable"] is true, "multi-level card keeps both flags true below its max");
            card.UpgradeLevel = 0;
            card.MaxLevel = 1;
            card.TagSet = new HashSet<CardTag> { CardTag.Defend, CardTag.Strike };
            var tagged = Details(card);
            Check(tagged["tags"] is List<string> tagList && tagList.SequenceEqual(new[] { "Strike", "Defend" }), "tags use game enum names in enum order");
            Check(Markdown(tagged) == "  - tags Strike, Defend\n".Replace("\n", Environment.NewLine), "markdown tags share one line");
            card.TagSet = new HashSet<CardTag>();
            foreach (var type in Enum.GetValues<CardType>())
            {
                card.CardType = type;
                Check(Equals(Details(card)["type"], type.ToString()), $"type {type} uses game enum name");
            }
            foreach (var target in Enum.GetValues<TargetType>())
            {
                card.Target = target;
                Check(Equals(Details(card)["target_type"], target.ToString()), $"target {target} uses game enum name");
            }
            card.CardType = CardType.Attack;
            card.Target = TargetType.AnyEnemy;
            var damage = new DynamicVar(12.75m);
            card.Vars = new Dictionary<string, DynamicVar>
            {
                ["Damage"] = damage, ["Zero"] = new(0m), ["Negative"] = new(-2m), ["Text"] = new StringVar()
            };
            card.Afflicted = new() { ModelId = new("WEAK"), Value = 0 };
            card.Enchanted = new() { ModelId = new("SHARP"), Value = 3 };
            var snapshot = Details(card);
            Check(Equals(Object(snapshot, "affliction")["id"], "WEAK") && Equals(Object(snapshot, "affliction")["amount"], 0), "affliction ID and real zero amount");
            Check(Equals(Object(snapshot, "enchantment")["id"], "SHARP") && Equals(Object(snapshot, "enchantment")["amount"], 3), "enchantment ID and amount");
            Check(Equals(Object(snapshot, "enchantment")["status"], "Normal") && !Object(snapshot, "affliction").ContainsKey("status"), "status is the game enum name on enchantments only");
            var values = Object(snapshot, "dynamic_vars");
            Check(Equals(values["Damage"], 12.75m) && Equals(values["Zero"], 0m) && Equals(values["Negative"], -2m), "BaseValue decimals, zero and negative retained");
            Check(values.Count == 3 && !values.ContainsKey("Text"), "StringVar dummy numeric value omitted");
            Check(damage.PreviewValue == 999m && damage.EnchantedValue == 888m, "reading base does not change preview or enchanted values");
            Check(Markdown(snapshot).Contains("affliction WEAK (amount 0)") && Markdown(snapshot).Contains("enchantment SHARP (amount 3)"), "markdown attachments");
            Check(Markdown(snapshot).Contains("  - base Damage 12.75, Zero 0, Negative -2") && Markdown(snapshot).Split('\n').Count(line => line.StartsWith("  - base ")) == 1, "all base values share one labeled line");

            var options = new JsonSerializerOptions
            {
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };
            using (var json = JsonDocument.Parse(JsonSerializer.Serialize(snapshot, options)))
            {
                Check(json.RootElement.GetProperty("dynamic_vars").GetProperty("Damage").GetDecimal() == 12.75m, "wire retains decimal and game variable key casing");
                Check(json.RootElement.GetProperty("affliction").GetProperty("amount").GetInt32() == 0, "wire amount is numeric zero");
                Check(json.RootElement.GetProperty("enchantment").GetProperty("status").GetString() == "Normal", "wire status is an enum name string");
                Check(json.RootElement.GetProperty("is_upgraded").ValueKind == JsonValueKind.False && json.RootElement.GetProperty("is_upgradable").ValueKind == JsonValueKind.True, "wire upgrade flags are booleans");
            }
            using (var json = JsonDocument.Parse(JsonSerializer.Serialize(tagged, options)))
                Check(json.RootElement.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()).SequenceEqual(new[] { "Strike", "Defend" }), "wire tags are a string array");
            using (var json = JsonDocument.Parse(JsonSerializer.Serialize(plain, options)))
                Check(json.RootElement.GetProperty("affliction").ValueKind == JsonValueKind.Null && json.RootElement.GetProperty("dynamic_vars").EnumerateObject().Count() == 0 && json.RootElement.GetProperty("tags").GetArrayLength() == 0, "dictionary null and empty tags survive production JSON settings");

            foreach (var status in Enum.GetValues<EnchantmentStatus>())
            {
                card.Enchanted.StatusValue = status;
                var statusRow = Details(card);
                Check(Equals(Object(statusRow, "enchantment")["status"], status.ToString()) && Reasons(statusRow).Count == 0, $"status {status} is read from game");
                Check(Markdown(statusRow).Contains("(disabled)") == (status == EnchantmentStatus.Disabled), "only Disabled adds a markdown marker");
                using var json = JsonDocument.Parse(JsonSerializer.Serialize(statusRow, options));
                Check(json.RootElement.GetProperty("enchantment").GetProperty("status").GetString() == status.ToString(), "status wire name follows game value");
            }
            Check(Equals(Object(snapshot, "enchantment")["status"], "Normal"), "status snapshot independent of game-owned status changes");
            BeginStateWarnings();
            card.Enchanted.ThrowStatus = true;
            var failedStatus = Details(card);
            var failedEnchantment = Object(failedStatus, "enchantment");
            Check(failedEnchantment["status"] == null && Reasons(failedStatus).Count == 1 && Reasons(failedStatus)["enchantment.status"].Contains("status failed"), "status read failure is null with its own reason");
            Check(Equals(failedEnchantment["id"], "SHARP") && Equals(failedEnchantment["amount"], 3) && Equals(Object(failedStatus, "dynamic_vars")["Damage"], 12.75m), "status failure preserves attachment and other card values");
            Check(Markdown(failedStatus).Contains("enchantment status null (InvalidOperationException: status failed)") && !Markdown(failedStatus).Contains("(disabled)"), "unknown status shows its reason");
            var statusResponse = new Dictionary<string, object?> { ["enchantment"] = failedEnchantment };
            EndStateWarnings(statusResponse);
            Check(statusResponse["warnings"] is List<string> statusWarnings && statusWarnings.Any(warning => warning.StartsWith("card.enchantment.status:")), "status read failure is attached to surviving state warnings");
            using (var json = JsonDocument.Parse(JsonSerializer.Serialize(failedStatus, options)))
                Check(json.RootElement.GetProperty("enchantment").GetProperty("status").ValueKind == JsonValueKind.Null && json.RootElement.GetProperty("unavailable_reasons").TryGetProperty("enchantment.status", out _), "status null and reason survive wire serialization");
            BeginStateWarnings();
            card.Enchanted.ThrowStatus = false;
            card.Enchanted.StatusValue = EnchantmentStatus.Normal;
            Check(Equals(Object(Details(card), "enchantment")["status"], "Normal") && _stateWarnings.Count == 0, "status recovers without stale warnings");

            // Model changes are game-owned. Each state reads them again, irrespective of pile/history.
            damage.Value = 20m;
            card.Enchanted.Value = 4;
            var moved = Details(card);
            Check(Equals(moved["uid"], snapshot["uid"]) && Equals(Object(moved, "dynamic_vars")["Damage"], 20m), "same row uid keeps current growth after movement");
            Check(Equals(values["Damage"], 12.75m) && Equals(Object(snapshot, "enchantment")["amount"], 3), "previous snapshot independent of game changes");
            card.Afflicted = null;
            Check(Details(card)["affliction"] == null && Reasons(Details(card)).Count == 0, "game-owned removal is known absence");

            var playable = Details(card);
            AttachCardPlayability(playable, card);
            Check(playable["can_play"] is true && playable["unplayable_reason"] == null, "known playable keeps normal reason semantics");
            card.PlayReason = UnplayableReason.BlockedByCardLogic;
            AttachCardPlayability(playable, card);
            Check(playable["can_play"] is false && Equals(playable["unplayable_reason"], "BlockedByCardLogic"), "known unplayable retains game enum name");
            card.PlayReason = UnplayableReason.None;
            var okRow = Details(card);
            AttachCardPlayability(okRow, card);
            card.PlayReason = UnplayableReason.HasUnplayableKeyword | UnplayableReason.EnergyCostTooHigh;
            var pileRow = Details(card);
            AttachCardPlayability(pileRow, card);
            Check(pileRow["can_play"] is false && Equals(pileRow["unplayable_reason"], "HasUnplayableKeyword, EnergyCostTooHigh"), "combined flags keep the game Flags enum name");
            Check(!Markdown(pileRow).Contains("can_play"), "shared details markdown leaves known playability to the row owner");
            {
                var player = new Dictionary<string, object?> { ["draw_pile_count"] = 1, ["discard_pile_count"] = 0, ["exhaust_pile_count"] = 0, ["play_pile_count"] = 0,
                    ["draw_pile"] = new List<Dictionary<string, object?>> { pileRow, okRow } };
                var sb = new StringBuilder();
                FormatDeckPilesMarkdown(sb, player);
                Check(sb.ToString().Split('\n').Count(line => line.TrimEnd('\r') == "  - can_play false (HasUnplayableKeyword, EnergyCostTooHigh)") == 1
                    && sb.ToString().Split('\n').Count(line => line.StartsWith("  - can_play")) == 1, "pile markdown shows unplayable reason once and omits playable rows");
            }
            card.PlayReason = UnplayableReason.None;
            foreach (string field in new[] { "target_type", "can_play" })
            {
                card.ThrowOn.Add(field);
                var failedPlayable = Details(card);
                AttachCardPlayability(failedPlayable, card);
                Check(failedPlayable["can_play"] == null && failedPlayable["unplayable_reason"] == null && Reasons(failedPlayable).ContainsKey("can_play") && Reasons(failedPlayable).ContainsKey("unplayable_reason"), "CanPlay failure caused by target/card logic is unknown and preserves row");
                Check(Markdown(failedPlayable).Contains("can_play null (InvalidOperationException"), "playability failure reason shown in hand markdown");
                card.ThrowOn.Clear();
            }

            foreach (string field in new[] { "type", "target_type", "is_upgraded", "is_upgradable", "tags", "affliction", "enchantment", "dynamic_vars" })
            {
                BeginStateWarnings();
                card.ThrowOn.Add(field);
                var broken = Details(card);
                Check(broken[field] == null && Reasons(broken)[field].Contains($"{field} failed"), $"{field} failure is null with reason");
                Check(Equals(broken["uid"], "card-1") && Equals(broken["name"], "Test"), "failure preserves other row fields");
                Check(Markdown(broken).Contains("null (InvalidOperationException"), "markdown read failure remains visible");
                var response = new Dictionary<string, object?> { ["state_type"] = "combat", ["hand"] = new[] { broken } };
                EndStateWarnings(response);
                Check(response["warnings"] is List<string> warnings && warnings.Any(w => w.Contains($"card.{field}:")), "warning collector attaches surviving field failure");
                using (var json = JsonDocument.Parse(JsonSerializer.Serialize(broken, options)))
                    Check(json.RootElement.GetProperty(field).ValueKind == JsonValueKind.Null && json.RootElement.GetProperty("unavailable_reasons").TryGetProperty(field, out _), "wire null and reason both present");
                card.ThrowOn.Clear();
            }

            card.Afflicted = new() { ModelId = new("WEAK"), Value = 2, ThrowAmount = true };
            card.Enchanted.ThrowId = true;
            damage.ThrowBase = true;
            var partial = Details(card);
            Check(Object(partial, "affliction")["amount"] == null && Equals(Object(partial, "affliction")["id"], "WEAK") && Reasons(partial).ContainsKey("affliction.amount"), "affliction amount failure preserves ID");
            Check(Object(partial, "enchantment")["id"] == null && Equals(Object(partial, "enchantment")["amount"], 4) && Reasons(partial).ContainsKey("enchantment.id"), "enchantment ID failure preserves amount");
            Check(Object(partial, "dynamic_vars")["Damage"] == null && Equals(Object(partial, "dynamic_vars")["Zero"], 0m) && Reasons(partial).ContainsKey("dynamic_vars.Damage"), "single variable failure preserves other values");
            Check(Markdown(partial).Contains("amount null (InvalidOperationException: amount failed)") && Markdown(partial).Contains("base Damage null (InvalidOperationException: base failed), Zero 0"), "nested markdown reasons remain on a single base line");
            card.Afflicted.ThrowAmount = false;
            card.Afflicted.ThrowId = true;
            card.Enchanted.ThrowId = false;
            card.Enchanted.ThrowAmount = true;
            var otherPartial = Details(card);
            Check(Object(otherPartial, "affliction")["id"] == null && Reasons(otherPartial).ContainsKey("affliction.id"), "affliction ID failure");
            Check(Object(otherPartial, "enchantment")["amount"] == null && Reasons(otherPartial).ContainsKey("enchantment.amount"), "enchantment amount failure");

            card.TagSet = BrokenTags();
            var brokenTags = Details(card);
            Check(brokenTags["tags"] == null && Reasons(brokenTags)["tags"].Contains("tags enumeration failed") && brokenTags["is_upgraded"] is false, "incomplete tag enumeration cannot claim a complete list");
            card.TagSet = new HashSet<CardTag>();
            card.Vars = BrokenEnumeration();
            var enumeration = Details(card);
            Check(enumeration["dynamic_vars"] == null && Reasons(enumeration)["dynamic_vars"].Contains("enumeration failed"), "incomplete enumeration cannot claim a complete value map");
            card.Vars = null!;
            Check(Details(card)["dynamic_vars"] == null && Reasons(Details(card)).ContainsKey("dynamic_vars"), "null collection is unavailable");
            card.Vars = new Dictionary<string, DynamicVar> { ["Broken"] = null!, ["Valid"] = new(1m) };
            var nullVar = Details(card);
            Check(Object(nullVar, "dynamic_vars")["Broken"] == null && Equals(Object(nullVar, "dynamic_vars")["Valid"], 1m) && Reasons(nullVar).ContainsKey("dynamic_vars.Broken"), "null entry preserves other entries");

            // Momentum: the private _extraDamage that EnchantDamageAdditive returns.
            Check(!Object(snapshot, "enchantment").ContainsKey("extra_damage") && !Object(snapshot, "affliction").ContainsKey("extra_damage"), "extra_damage only on Momentum");
            BeginStateWarnings();
            var momentum = new Momentum { ModelId = new("MOMENTUM"), Value = 5 };
            var momentumCard = new CardModel { Enchanted = momentum };
            var freshMomentum = Details(momentumCard);
            Check(Equals(Object(freshMomentum, "enchantment")["extra_damage"], 0) && Reasons(freshMomentum).Count == 0 && _stateWarnings.Count == 0, "unplayed Momentum reads real zero without reasons");
            Check(Markdown(freshMomentum).Contains("enchantment MOMENTUM (amount 5, extra damage 0)"), "markdown shows Momentum extra damage with amount");
            momentum.SimulateOnPlay();
            momentum.SimulateOnPlay();
            var grownMomentum = Details(momentumCard);
            Check(Equals(Object(grownMomentum, "enchantment")["extra_damage"], 10) && Equals(Object(grownMomentum, "enchantment")["amount"], 5), "extra damage follows OnPlay growth separately from Amount");
            Check(momentum.PeekExtraDamage() == 10 && momentum.Amount == 5, "reading extra damage does not change the enchantment");
            Check(Equals(Object(freshMomentum, "enchantment")["extra_damage"], 0), "previous Momentum snapshot independent of later plays");
            using (var json = JsonDocument.Parse(JsonSerializer.Serialize(grownMomentum, options)))
                Check(json.RootElement.GetProperty("enchantment").GetProperty("extra_damage").GetInt32() == 10, "wire extra_damage is numeric");
            momentum.StatusValue = EnchantmentStatus.Disabled;
            Check(Markdown(Details(momentumCard)).Contains("(amount 5, extra damage 10) (disabled)"), "disabled Momentum keeps extra damage visible");
            momentum.StatusValue = EnchantmentStatus.Normal;
            momentum.ThrowAmount = true;
            var momentumAmountFailed = Details(momentumCard);
            Check(Object(momentumAmountFailed, "enchantment")["amount"] == null && Equals(Object(momentumAmountFailed, "enchantment")["extra_damage"], 10), "amount failure preserves extra damage");
            momentum.ThrowAmount = false;
            foreach (var broken in new Momentum[] { new MissingMomentumField(), new WrongMomentumField() })
            {
                BeginStateWarnings();
                broken.ModelId = new("MOMENTUM");
                broken.Value = 5;
                var row = Details(new CardModel { Enchanted = broken });
                var attachment = Object(row, "enchantment");
                Check(attachment.ContainsKey("extra_damage") && attachment["extra_damage"] == null && Reasons(row).Count == 1 && Reasons(row).ContainsKey("enchantment.extra_damage"), $"{broken.GetType().Name} is null with its own reason");
                Check(Equals(attachment["id"], "MOMENTUM") && Equals(attachment["amount"], 5) && Equals(attachment["status"], "Normal"), $"{broken.GetType().Name} preserves other enchantment values");
                Check(broken.PeekExtraDamage() == 0, $"{broken.GetType().Name} read leaves the enchantment unchanged");
                Check(Markdown(row).Contains("extra damage null (") && Markdown(row).Contains("Exception"), "unreadable extra damage shows its reason");
                var response = new Dictionary<string, object?> { ["hand"] = new[] { row } };
                EndStateWarnings(response);
                Check(response["warnings"] is List<string> warnings && warnings.Any(w => w.StartsWith("card.enchantment.extra_damage:")), "extra damage failure is attached to warnings");
                using var json = JsonDocument.Parse(JsonSerializer.Serialize(row, options));
                Check(json.RootElement.GetProperty("enchantment").GetProperty("extra_damage").ValueKind == JsonValueKind.Null && json.RootElement.GetProperty("unavailable_reasons").TryGetProperty("enchantment.extra_damage", out _), "wire null and reason for extra damage");
            }

            // Hexed: the card's own (Local) Ethereal, separate from HexPower's Global Ethereal.
            BeginStateWarnings();
            var hexedCard = new CardModel { Afflicted = new Hexed { ModelId = new("HEXED"), Value = 2 } };
            hexedCard.GlobalKeywordSet.Add(CardKeyword.Ethereal);
            var hexedPlain = Details(hexedCard);
            Check(hexedPlain["local_ethereal"] is false && Reasons(hexedPlain).Count == 0 && _stateWarnings.Count == 0, "Hexed card without its own Ethereal is local_ethereal=false despite the Global Ethereal");
            Check(hexedCard.KeywordReads.Count == 1 && hexedCard.KeywordReads[0] == KeywordSources.Local, "local_ethereal reads Local keywords only (no Global hook)");
            Check(Markdown(hexedPlain).Contains("affliction HEXED (amount 2, local ethereal no)"), "markdown shows local ethereal no on the Hexed line");
            hexedCard.LocalKeywordSet.Add(CardKeyword.Ethereal);
            hexedCard.LocalKeywordSet.Add(CardKeyword.Unplayable);
            var hexedEthereal = Details(hexedCard);
            Check(hexedEthereal["local_ethereal"] is true && Reasons(hexedEthereal).Count == 0, "Hexed card with its own Ethereal is local_ethereal=true");
            Check(Markdown(hexedEthereal).Contains("affliction HEXED (amount 2, local ethereal yes)"), "markdown shows local ethereal yes");
            Check(hexedCard.LocalKeywordSet.SetEquals(new[] { CardKeyword.Ethereal, CardKeyword.Unplayable }) && hexedCard.GlobalKeywordSet.SetEquals(new[] { CardKeyword.Ethereal }),
                "reading local_ethereal does not add or remove keywords");
            Check(hexedPlain["local_ethereal"] is false, "local_ethereal snapshot independent of later keyword changes");
            foreach (var other in new AfflictionModel?[] { null, new() { ModelId = new("BOUND"), Value = 1 } })
            {
                var otherCard = new CardModel { Afflicted = other };
                otherCard.LocalKeywordSet.Add(CardKeyword.Ethereal);
                var otherRow = Details(otherCard);
                Check(!otherRow.ContainsKey("local_ethereal") && otherCard.KeywordReads.Count == 0 && !Markdown(otherRow).Contains("local ethereal"),
                    $"{other?.Id.Entry ?? "no"} affliction omits local_ethereal and reads no keywords");
            }
            var unknownAffliction = new CardModel { Afflicted = new Hexed { ModelId = new("HEXED") } };
            unknownAffliction.ThrowOn.Add("affliction");
            var unknownRow = Details(unknownAffliction);
            Check(unknownRow["affliction"] == null && Reasons(unknownRow).ContainsKey("affliction") && !unknownRow.ContainsKey("local_ethereal"),
                "unreadable affliction leaves local_ethereal absent (affliction itself is unknown)");
            BeginStateWarnings();
            hexedCard.Afflicted.ThrowAmount = true;
            var hexedAmountFailed = Details(hexedCard);
            Check(hexedAmountFailed["local_ethereal"] is true && Object(hexedAmountFailed, "affliction")["amount"] == null, "Hexed amount failure keeps local_ethereal");
            hexedCard.Afflicted.ThrowAmount = false;
            BeginStateWarnings();
            hexedCard.ThrowOn.Add("local_ethereal");
            var hexedFailed = Details(hexedCard);
            Check(hexedFailed.ContainsKey("local_ethereal") && hexedFailed["local_ethereal"] == null && Reasons(hexedFailed).Count == 1
                && Reasons(hexedFailed)["local_ethereal"].Contains("local_ethereal failed"), "local_ethereal read failure is null with its own reason");
            Check(Equals(Object(hexedFailed, "affliction")["id"], "HEXED") && Equals(Object(hexedFailed, "affliction")["amount"], 2), "local_ethereal failure keeps the affliction");
            Check(Markdown(hexedFailed).Contains("affliction HEXED (amount 2, local ethereal null (InvalidOperationException: local_ethereal failed))"), "markdown shows the local_ethereal failure reason");
            {
                var response = new Dictionary<string, object?> { ["hand"] = new[] { hexedFailed } };
                EndStateWarnings(response);
                Check(response["warnings"] is List<string> warnings && warnings.Any(w => w.StartsWith("card.local_ethereal:")), "local_ethereal failure is attached to warnings");
            }
            using (var json = JsonDocument.Parse(JsonSerializer.Serialize(hexedPlain, options)))
                Check(json.RootElement.GetProperty("local_ethereal").ValueKind == JsonValueKind.False && json.RootElement.GetProperty("affliction").GetProperty("id").GetString() == "HEXED",
                    "wire local_ethereal false is a boolean");
            using (var json = JsonDocument.Parse(JsonSerializer.Serialize(hexedFailed, options)))
                Check(json.RootElement.GetProperty("local_ethereal").ValueKind == JsonValueKind.Null && json.RootElement.GetProperty("unavailable_reasons").TryGetProperty("local_ethereal", out _),
                    "wire local_ethereal null and reason");
            using (var json = JsonDocument.Parse(JsonSerializer.Serialize(plain, options)))
                Check(!json.RootElement.TryGetProperty("local_ethereal", out _), "wire omits local_ethereal without Hexed");

            RunCardTurnStateContract(options);
            RunScenarioCardIdsContract(options);

            BeginStateWarnings();
            var recovered = Details(new());
            Check(Reasons(recovered).Count == 0 && _stateWarnings.Count == 0, "later clean snapshot has no stale errors");
            Check(Markdown(new()).Length == 0, "legacy row without new fields still formats");
            foreach (string pile in new[] { "draw", "discard", "exhaust", "play" })
            {
                var player = new Dictionary<string, object?> { ["draw_pile_count"] = 0, ["discard_pile_count"] = 0, ["exhaust_pile_count"] = 0, ["play_pile_count"] = 0 };
                player[$"{pile}_pile_count"] = 1;
                player[$"{pile}_pile"] = new List<Dictionary<string, object?>> { snapshot };
                var sb = new StringBuilder();
                string before = JsonSerializer.Serialize(player, options);
                FormatDeckPilesMarkdown(sb, player);
                Check(sb.ToString().Contains("display order, ties hide draw order"), "draw pile heading explains intentional tie concealment");
                Check(sb.ToString().Split('\n').Any(line => line.TrimEnd('\r') == "- Test (1): Description [Attack/AnyEnemy]") && sb.ToString().Contains("base Damage 12.75, Zero 0, Negative -2"), $"{pile} pile puts shape at row end and consolidates base values");
                Check(!sb.ToString().Contains("  - type ") && sb.ToString().Split('\n').Count(line => line.StartsWith("  - base ")) == 1, "pile details add one base line and no shape child line");
                Check(JsonSerializer.Serialize(player, options) == before, "formatting does not modify JSON");
            }

            string sources = Path.Combine(AppContext.BaseDirectory, "Sources");
            string builder = File.ReadAllText(Path.Combine(sources, "McpMod.StateBuilder.cs"));
            string Slice(string start, string end) => builder[builder.IndexOf(start, StringComparison.Ordinal)..builder.IndexOf(end, builder.IndexOf(start, StringComparison.Ordinal), StringComparison.Ordinal)];
            string hand = Slice("private static Dictionary<string, object?> BuildCardState", "private static List<Dictionary<string, object?>> BuildCardTargetPreviews");
            Check(hand.Contains("BuildCardInfo(card, includeType: false)") && hand.Contains("AttachCardDetails(state, card)"), "hand shares safe detail reader and avoids earlier unsafe type read");
            Check(!hand.Contains("card.TargetType.ToString()") && hand.Contains("state[\"target_type\"] != null ? BuildCardTargetPreviews(card) : []"), "failed target getter skips target preview");
            Check(Slice("private static List<Dictionary<string, object?>> BuildPileCardList", "private static List<Dictionary<string, object?>> BuildEnemyList").Contains("AttachCardDetails(state, card)"), "all pile rows share detail reader");
            string pileBuilder = Slice("private static List<Dictionary<string, object?>> BuildPileCardList", "private static List<Dictionary<string, object?>> BuildEnemyList");
            Check(pileBuilder.Contains("AttachCardDetails(state, card);\n            AttachScenarioCardId(state, card);"),
                "the ordered builder for all four piles adds the ID after initializing row details and reasons");
            Check(Slice("private static Dictionary<string, object?> BuildCardInfo", "private static Dictionary<string, object?>? BuildUpgradePreviewInfo").Contains("[\"id\"] = card.Id.Entry"),
                "hand card info continues to publish its own ID");
            int pileDetails = pileBuilder.IndexOf("AttachCardDetails(state, card)", StringComparison.Ordinal);
            Check(pileDetails >= 0 && pileBuilder.IndexOf("AttachCardPlayability(state, card)", StringComparison.Ordinal) > pileDetails, "all pile rows share hand playability reader after the reasons dictionary exists");
            // sts2#1133 (schema 1.12.0): pile rows carry the hand's rarity (CardModel.Rarity enum name) through the
            // per-field reader, after the reasons dictionary exists; the row order stays the display order.
            int pileRarity = pileBuilder.IndexOf("ReadCardDetailValue(state, (Dictionary<string, string>)state[\"unavailable_reasons\"]!, \"rarity\",", StringComparison.Ordinal);
            Check(pileRarity > pileDetails && pileBuilder.IndexOf("() => card.Rarity.ToString());", pileRarity, StringComparison.Ordinal) > pileRarity,
                "all pile rows read rarity with the per-field reader after the details");
            Check(Slice("private static Dictionary<string, object?> BuildCardInfo", "private static Dictionary<string, object?>? BuildUpgradePreviewInfo").Contains("[\"rarity\"] = card.Rarity.ToString()"),
                "hand rows keep the shared rarity (same enum name)");
            var rarityRow = new Dictionary<string, object?>();
            var rarityReasons = new Dictionary<string, string>();
            ReadCardDetailValue(rarityRow, rarityReasons, "rarity", () => throw new InvalidOperationException("rarity boom"));
            Check(rarityRow.ContainsKey("rarity") && rarityRow["rarity"] == null && rarityReasons["rarity"].Contains("rarity boom"),
                "a failed rarity read is null with its reason");
            foreach (string pile in new[] { "Draw", "Discard", "Exhaust", "Play" })
                Check(builder.Contains($"BuildPileCardList(combatState.{pile}Pile.Cards, PileType.{pile},"), $"{pile} wiring");
            Check(Slice("private static List<Dictionary<string, object?>> BuildPileCardList", "private static List<Dictionary<string, object?>> BuildEnemyList").Contains("OrderPileCardsForDisplay(cards, pile)"), "pile details use display ordering covered by CardIdentityContract");
            Check(!Slice("private static Dictionary<string, object?> BuildCardInfo", "private static Dictionary<string, object?>? BuildUpgradePreviewInfo").Contains("AttachCardDetails"), "noncombat deck and previews omit added combat fields");
            Check(File.ReadAllText(Path.Combine(sources, "McpMod.Formatting.cs")).Contains("AppendCardDetailsMarkdown(sb, card)"), "hand markdown wiring");
            Check(File.ReadAllText(Path.Combine(sources, "McpMod.MultiplayerState.cs")).Contains("AttachLocalPlayerState(result, runState, localPlayer);"), "multiplayer shares player builder");
            Check(File.ReadAllText(Path.Combine(sources, "McpMod.cs")).Contains("public const int StateSchemaVersion = 12;"), "current schema is 12 (sts2#1020)");
            Check(System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(Path.Combine(sources, "McpMod.cs")), @"public const string StateSchema = ""3\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)"";"), "published schema MAJOR is 3 (the exact version is checked in V0113CompatContract)");
            string details = File.ReadAllText(Path.Combine(sources, "McpMod.CardDetails.cs"));
            Check(details.Contains("AttachCardTurnState(state, card, reasons);") && details.Contains("ReadEnchantmentDynamicVarSet(enchantment)"),
                "every detail row (hand, piles, ready clone, choose rows) reads the turn state; enchantment vars come from the field");
            Check(!details.Contains("enchantment.DynamicVars") && !details.Contains(".GiveSingleTurn") && !details.Contains(".EndOfTurnCleanup("),
                "the reader never uses the lazily-building getter or a setter");
            Console.WriteLine($"CardDetailsContract: {Checks} checks passed");
        }
    }
}
