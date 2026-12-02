using System;
using System.Collections.Generic;
using System.Text.Json;

namespace STS2_MCP;

internal sealed record OverlayUpdate(
    string Phase, string? PhaseId, double ElapsedS, int? BudgetS, string? Title,
    IReadOnlyList<string> Steps, int? CurrentStep, double StaleAfterS);

internal sealed record OverlayState(OverlayUpdate Update, double ReceivedAt, double ElapsedAtReceipt);

internal readonly record struct OverlayTiming(bool IsStale, long Seconds);

internal sealed record OverlayStep(string Text, string Style);

internal sealed record OverlayDisplay(
    string Phase, string PhaseId, long ElapsedS, int? BudgetS, string Heading, string? Title,
    int? CurrentStep, int StepCount, IReadOnlyList<OverlayStep> Steps, string? OmittedSteps);

internal static class OverlayContract
{
    internal const int MaxBodyBytes = 64 * 1024;
    internal const int MaxVisibleSteps = 4;
    private const int MaxPhaseIdLength = 64;
    private const int MaxTextLength = 160;
    private const int MaxSeconds = 86400;
    private const double DefaultStaleAfterS = 5;

    internal static OverlayUpdate? Parse(ReadOnlyMemory<byte> body, out string error)
    {
        if (body.Length > MaxBodyBytes)
        {
            error = $"Body exceeds {MaxBodyBytes} bytes";
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var update = ReadUpdate(document.RootElement);
            error = "";
            return update;
        }
        catch (JsonException)
        {
            error = "Invalid JSON";
        }
        catch (InvalidOperationException)
        {
            error = "Invalid JSON string";
        }
        catch (FormatException ex)
        {
            error = ex.Message;
        }
        return null;
    }

    private static OverlayUpdate ReadUpdate(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException("Overlay body must be a JSON object");

        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
        {
            if (property.Name is not ("phase" or "phase_id" or "elapsed_s" or "budget_s"
                or "title" or "steps" or "current_step" or "stale_after_s"))
                throw new FormatException("Unknown overlay field");
            if (!fields.TryAdd(property.Name, property.Value))
                throw new FormatException($"Duplicate overlay field '{property.Name}'");
        }

        string? phase = ReadText(fields.GetValueOrDefault("phase"), "phase", MaxPhaseIdLength);
        if (phase is not ("searching" or "executing" or "waiting" or "clear"))
            throw new FormatException("'phase' must be searching, executing, waiting, or clear");

        string? phaseId = ReadText(fields.GetValueOrDefault("phase_id"), "phase_id", MaxPhaseIdLength);
        if (phase != "clear" && phaseId == null)
            throw new FormatException("'phase_id' is required");

        double elapsed = ReadSeconds(fields.GetValueOrDefault("elapsed_s"), "elapsed_s", allowZero: true) ?? 0;
        double staleAfter = ReadSeconds(fields.GetValueOrDefault("stale_after_s"), "stale_after_s", allowZero: false)
            ?? DefaultStaleAfterS;
        int? budget = ReadInteger(fields.GetValueOrDefault("budget_s"), "budget_s", 1, MaxSeconds);
        string? title = ReadText(fields.GetValueOrDefault("title"), "title", MaxTextLength);
        var steps = ReadSteps(fields.GetValueOrDefault("steps"));
        int? currentStep = ReadInteger(fields.GetValueOrDefault("current_step"), "current_step", 0, steps.Count - 1);
        if (phase == "executing" && steps.Count == 0)
            throw new FormatException("'executing' requires at least one step");
        if (phase == "executing")
            currentStep ??= 0;

        return new OverlayUpdate(phase, phaseId, elapsed, budget, title, steps, currentStep, staleAfter);
    }

    private static string? ReadText(JsonElement element, string field, int maxLength)
    {
        if (element.ValueKind == JsonValueKind.Undefined)
            return null;
        if (element.ValueKind == JsonValueKind.String)
        {
            string text = element.GetString()!;
            if (text.Length <= maxLength && !string.IsNullOrWhiteSpace(text))
            {
                foreach (char character in text)
                {
                    if (char.IsControl(character) || character is '\u2028' or '\u2029')
                        throw new FormatException($"'{field}' must be a single line");
                }
                return text;
            }
        }
        throw new FormatException($"'{field}' must be a nonblank string of at most {maxLength} UTF-16 code units");
    }

    private static IReadOnlyList<string> ReadSteps(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Undefined)
            return Array.Empty<string>();
        if (element.ValueKind != JsonValueKind.Array)
            throw new FormatException("'steps' must be an array");

        var steps = new string[element.GetArrayLength()];
        int index = 0;
        foreach (var step in element.EnumerateArray())
            steps[index++] = ReadText(step, "steps[]", MaxTextLength)!;
        return Array.AsReadOnly(steps);
    }

    private static double? ReadSeconds(JsonElement element, string field, bool allowZero)
    {
        if (element.ValueKind == JsonValueKind.Undefined)
            return null;
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out double value)
            && value <= MaxSeconds && (allowZero ? value >= 0 : value > 0))
            return value;
        string range = allowZero ? $"0 to {MaxSeconds}" : $"greater than 0 and at most {MaxSeconds}";
        throw new FormatException($"'{field}' must be a number {range}");
    }

    private static int? ReadInteger(JsonElement element, string field, int min, int max)
    {
        if (element.ValueKind == JsonValueKind.Undefined)
            return null;
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out int value)
            && value >= min && value <= max)
            return value;
        if (max < min)
            throw new FormatException($"'{field}' requires at least one step");
        throw new FormatException($"'{field}' must be an integer from {min} to {max}");
    }

    internal static OverlayState? Apply(OverlayState? previous, OverlayUpdate update, double now)
    {
        if (update.Phase == "clear")
            return null;
        double elapsed = update.ElapsedS;
        if (previous != null && previous.Update.PhaseId == update.PhaseId)
            elapsed = Math.Max(elapsed, previous.ElapsedAtReceipt + Math.Max(0, now - previous.ReceivedAt));
        return new OverlayState(update, now, elapsed);
    }

    internal static OverlayTiming GetTiming(OverlayState state, double now)
    {
        double age = Math.Max(0, now - state.ReceivedAt);
        double overdue = age - state.Update.StaleAfterS;
        bool stale = overdue >= 0;
        double seconds = stale ? overdue : state.ElapsedAtReceipt + age;
        return new OverlayTiming(stale, (long)Math.Floor(seconds));
    }

    internal static OverlayDisplay Describe(OverlayState state, OverlayTiming timing)
    {
        OverlayUpdate update = state.Update;
        string phase = timing.IsStale ? "stale" : update.Phase;
        bool executing = update.Phase == "executing";
        int? current = executing ? update.CurrentStep : null;
        var budget = phase == "searching" ? update.BudgetS : null;
        string heading = phase switch
        {
            "searching" when budget.HasValue => FormattableString.Invariant($"探索中 {timing.Seconds} 秒 / {budget}"),
            "searching" => FormattableString.Invariant($"探索中 {timing.Seconds} 秒"),
            "executing" => FormattableString.Invariant($"実行中 {current + 1}/{update.Steps.Count}（{timing.Seconds} 秒）"),
            "waiting" => FormattableString.Invariant($"判断待ち {timing.Seconds} 秒"),
            _ => FormattableString.Invariant($"応答なし {timing.Seconds} 秒")
        };
        string? title = phase switch
        {
            "searching" => "暫定の推奨",
            "waiting" => update.Title ?? "端末で入力",
            _ => null
        };

        int count = Math.Min(update.Steps.Count, MaxVisibleSteps);
        int start = Math.Max(0, current.GetValueOrDefault() - count + 1);
        var steps = new OverlayStep[count];
        for (int row = 0; row < count; row++)
        {
            int index = start + row;
            string style = timing.IsStale ? "dimmed"
                : index == current ? "current"
                : index < current ? "completed"
                : "pending";
            steps[row] = new OverlayStep(update.Steps[index], style);
        }

        int omitted = update.Steps.Count - count;
        string? omittedSteps = omitted > 0 ? FormattableString.Invariant($"…ほか {omitted} 手") : null;
        return new OverlayDisplay(phase, update.PhaseId!, timing.Seconds, budget, heading, title,
            phase == "executing" ? current : null, update.Steps.Count, Array.AsReadOnly(steps), omittedSteps);
    }
}
