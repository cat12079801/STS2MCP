using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private sealed class EnchantScreen(NCardGrid grid, EnchantmentModel? enchantment, int amount)
        : NDeckEnchantSelectScreen(grid)
    {
        private readonly EnchantmentModel? _enchantment = enchantment;
        private readonly int _enchantmentAmount = amount;
    }

    private sealed class WrongFieldsScreen(NCardGrid grid, object id, long amount) : NDeckEnchantSelectScreen(grid)
    {
        private readonly object _enchantment = id;
        private readonly long _enchantmentAmount = amount;
    }

    private static void CheckEnchantSelection()
    {
        var local = new Player { NetId = 1 };
        var other = new Player { NetId = 2 };
        var run = new RunState { Players = [local, other] };
        LocalContext.NetId = 1;
        CombatManager.Instance = new();
        var first = new CardModel("TWIN_STRIKE") { Owner = local, CurrentUpgradeLevel = 1 };
        var second = new CardModel("TWIN_STRIKE") { Owner = local };
        var curse = new CardModel("DECAY") { Owner = local };
        // The deck can have changed after the opening event, e.g. CONFRONT adds Decay.
        var deck = new CardPile(PileType.Deck) { Cards = [first, curse, second] };
        local.Deck = deck;
        first.Pile = curse.Pile = second.Pile = deck;
        var grid = new NCardGrid(new[] { second, first });
        var wireOptions = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

        (JsonElement CardSelect, JsonElement Warnings, string Markdown) Read(NCardGridSelectionScreen screen)
        {
            Warnings.Clear();
            NOverlayStack.Instance!.Top = screen;
            var state = BuildCardSelectState(screen, run, LocalContext.GetMe(run));
            var markdown = new StringBuilder();
            FormatCardSelectMarkdown(markdown, state);
            return (JsonSerializer.SerializeToElement(state, wireOptions), JsonSerializer.SerializeToElement(Warnings), markdown.ToString());
        }

        JsonElement? opener = null;
        foreach (var (id, amount, count) in new[] { ("SHARP", 2, 1), ("NIMBLE", 2, 1), ("SWIFT", 2, 1),
            ("STEADY", 1, 2), ("VIGOROUS", 8, 1) })
        {
            var screen = new EnchantScreen(grid, new(new(id), Amount: 99), amount) { PreviewAtLimit = true };
            screen.SetPrefs(count, count);
            var read = Read(screen);
            var before = read.CardSelect;
            Check(before.GetProperty("screen_type").GetString() == "enchant"
                && before.GetProperty("enchantment_id").GetString() == id
                && before.GetProperty("enchantment_amount").GetInt32() == amount
                && before.GetProperty("required_count").GetInt32() == count, $"{id} values come from the current screen and prefs");
            var decision = before.GetProperty("decision_context");
            opener ??= decision.GetProperty("opener");
            Check(JsonElement.DeepEquals(opener.Value, decision.GetProperty("opener"))
                && decision.GetProperty("chooser_player_id").GetString() == "1", "same opener and chooser across enchantment screens");
            var rows = before.GetProperty("cards");
            Check(rows[0].GetProperty("id").GetString() == "TWIN_STRIKE"
                && rows[1].GetProperty("id").GetString() == "TWIN_STRIKE"
                && rows[0].GetProperty("index").GetInt32() == 0 && rows[0].GetProperty("deck_index").GetInt32() == 2
                && rows[1].GetProperty("index").GetInt32() == 1 && rows[1].GetProperty("deck_index").GetInt32() == 0,
                "same-ID candidates retain both action and current deck positions");
            Check(read.Markdown.Contains($"Enchantment: {id} | Amount per card: {amount}")
                && read.Markdown.Contains($"Selected: 0 of {count} required")
                && read.Markdown.Contains("Deck index: 2") && read.Markdown.Contains("Deck index: 0"),
                "Markdown displays the same amount, count and positions");
            Check(read.Warnings.GetArrayLength() == 0 && JsonElement.DeepEquals(before, Read(screen).CardSelect)
                && screen.Calls == 0 && ReferenceEquals(local.Deck, deck), "reading a new overlay twice is passive");

            for (int i = 0; i < count; i++)
            {
                Check(Equals(ExecuteSelectGridCard(screen, i)["status"], "ok")
                    && ReferenceEquals(screen.LastCard, i == 0 ? second : first), "action uses the grid index");
                var selection = Read(screen).CardSelect;
                Check(selection.GetProperty("selected_count").GetInt32() == i + 1
                    && selection.GetProperty("preview_showing").GetBoolean() == (i + 1 == count),
                    "selected count and preview follow the screen");
            }
            var preview = Read(screen).CardSelect;
            var previewRows = preview.GetProperty("cards");
            Check(preview.GetProperty("enchantment_id").GetString() == id
                && preview.GetProperty("enchantment_amount").GetInt32() == amount
                && previewRows[0].GetProperty("selected").GetBoolean()
                && previewRows[0].GetProperty("deck_index").GetInt32() == 2
                && !preview.GetProperty("preview_cards")[0].TryGetProperty("deck_index", out _),
                "preview observes the same screen fields and original candidates, with no position on the preview copy");
        }

        var kifuda = new EnchantScreen(grid, new(new("ADROIT"), Amount: 0), 3);
        kifuda.SetPrefs(0, 3);
        kifuda.Confirm = new() { OnReleased = () => kifuda.Preview = true };
        kifuda.PreviewConfirm = new()
        {
            OnReleased = () =>
            {
                // NDeckEnchantSelectScreen.ConfirmSelection leaves an empty preview open.
                if (GetCardSelectSelection(kifuda) is { Count: > 0 })
                    NOverlayStack.Instance!.Top = null;
            }
        };
        var kifudaBefore = Read(kifuda).CardSelect;
        Check(kifudaBefore.GetProperty("min_select").GetInt32() == 0
            && kifudaBefore.GetProperty("max_select").GetInt32() == 3, "Kifuda reports the zero-to-three range");
        Check(ExecuteConfirmSelection().GetValueOrDefault("preview_showing") is true, "first empty confirm opens the preview");
        var rejected = ExecuteConfirmSelection();
        Check(Equals(rejected["status"], "error") && rejected["error"] is string error && error.Contains("preview is empty")
            && ReferenceEquals(NOverlayStack.Instance!.Top, kifuda), "empty preview is rejected and the same screen stays open");
        kifuda.Preview = false; // The game's preview Cancel returns to the grid.
        Check(Equals(ExecuteSelectGridCard(kifuda, 0)["status"], "ok") && ReferenceEquals(kifuda.LastCard, second),
            "the same grid still accepts a position after the rejected preview");
        Check(ExecuteConfirmSelection().GetValueOrDefault("preview_showing") is true, "one selected card opens a new preview");
        Check(Equals(ExecuteConfirmSelection()["status"], "ok") && NOverlayStack.Instance?.Top == null,
            "a nonempty preview can complete");

        void CheckFieldFailure(NCardGridSelectionScreen screen, string key, string markdown)
        {
            var read = Read(screen);
            Check(read.CardSelect.GetProperty(key).ValueKind == JsonValueKind.Null
                && read.CardSelect.GetProperty("unavailable_reasons").TryGetProperty(key, out _)
                && read.Warnings.EnumerateArray().Any(w => w.GetString()!.StartsWith($"card_select.{key}:"))
                && read.Markdown.Contains(markdown) && read.Markdown.Contains(key), $"{key} reports the read failure in JSON and Markdown");
        }

        var missing = new NDeckEnchantSelectScreen(grid);
        CheckFieldFailure(missing, "enchantment_id", "Enchantment: unknown");
        CheckFieldFailure(missing, "enchantment_amount", "Amount per card: unknown");
        var invalid = new WrongFieldsScreen(grid, "SHARP", 2L);
        CheckFieldFailure(invalid, "enchantment_id", "Enchantment: unknown");
        CheckFieldFailure(invalid, "enchantment_amount", "Amount per card: unknown");
        var nullModel = new EnchantScreen(grid, null, 8);
        CheckFieldFailure(nullModel, "enchantment_id", "Amount per card: 8");
        var wrongAmount = new WrongFieldsScreen(grid, new EnchantmentModel(new("SHARP"), 0), 2L);
        CheckFieldFailure(wrongAmount, "enchantment_amount", "Enchantment: SHARP");

        var detached = new CardModel("TWIN_STRIKE") { Owner = local, Pile = deck };
        var foreign = new CardModel("TWIN_STRIKE") { Owner = other, Pile = deck };
        var wrongPile = new CardModel("TWIN_STRIKE") { Owner = local, Pile = new(PileType.Draw) };
        var ambiguous = new CardModel("TWIN_STRIKE") { Owner = local };
        var changedDeck = new CardPile(PileType.Deck) { Cards = [foreign, wrongPile, ambiguous, ambiguous, second] };
        local.Deck = changedDeck;
        detached.Pile = foreign.Pile = ambiguous.Pile = second.Pile = changedDeck;
        var invalidCandidates = new EnchantScreen(new NCardGrid(new[] { detached, foreign, wrongPile, ambiguous, second }),
            new(new("SHARP"), 0), 2);
        var failed = Read(invalidCandidates);
        for (int i = 0; i < 4; i++)
        {
            var row = failed.CardSelect.GetProperty("cards")[i];
            Check(row.GetProperty("deck_index").ValueKind == JsonValueKind.Null
                && row.GetProperty("unavailable_reasons").TryGetProperty("deck_index", out _)
                && failed.Warnings[i].GetString()!.StartsWith($"card_select.cards[{i}].deck_index:"),
                $"unresolved candidate {i} reports its position failure");
        }
        Check(failed.Markdown.Contains("Deck index unavailable (deck_index)")
            && failed.CardSelect.GetProperty("cards")[4].GetProperty("deck_index").GetInt32() == 4,
            "position failures preserve uniquely mapped rows and are shown in Markdown");

        LocalContext.NetId = null;
        var noPlayer = Read(invalidCandidates);
        Check(noPlayer.CardSelect.GetProperty("enchantment_id").GetString() == "SHARP"
            && noPlayer.CardSelect.GetProperty("cards").EnumerateArray().All(row =>
                row.GetProperty("unavailable_reasons").GetProperty("deck_index").GetString()!.Contains("Local player is unavailable")),
            "missing local player only invalidates deck positions");
        LocalContext.NetId = 1;
        foreach (var screen in new NCardGridSelectionScreen[] { new NDeckUpgradeSelectScreen(grid), new NDeckTransformSelectScreen(grid) })
        {
            var state = Read(screen).CardSelect;
            Check(!state.TryGetProperty("enchantment_id", out _) && !state.TryGetProperty("enchantment_amount", out _)
                && !state.GetProperty("cards")[0].TryGetProperty("deck_index", out _), "other screen types omit enchantment fields");
        }
        run.GameMode = GameMode.Blitz;
        var blitz = Read(invalidCandidates).CardSelect;
        Check(!blitz.TryGetProperty("enchantment_id", out _) && !blitz.TryGetProperty("enchantment_amount", out _)
            && !blitz.GetProperty("cards")[0].TryGetProperty("deck_index", out _), "Blitz omits the new enchantment fields");
        LocalContext.NetId = null;
    }
}
