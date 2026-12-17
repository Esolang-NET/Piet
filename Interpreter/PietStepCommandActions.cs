using Esolang.Piet.Interpreter.Step;
using Esolang.Piet.Parser;
using Esolang.Piet.Processor;
using System.Text.Json;

namespace Esolang.Piet.Interpreter;

// The `step` subcommand and the root command's limited
// (--state/--max-steps/--input/--json) form. Both run through the
// shared PietStepEngine core the MCP piet_step/piet_run tools use,
// so the result shape, state tokens, and execution semantics are
// identical across the CLI and MCP surfaces; the CLI differs only
// in its bounds (no step cap, timeout/output limits opt-in) and in
// presenting program output on stdout with the state summary on
// stderr (or the MCP JSON shape on stdout with --json).
static class PietStepCommandActions
{
    public static async Task<int> StepAsync(
        string? path,
        string? asciiPietText,
        int codelSize,
        bool pietPlusPlus,
        long? steps,
        long? advanceSteps,
        string? input,
        bool inputClosed,
        bool json,
        string? state,
        int? timeoutMs,
        long? maxOutputBytes,
        CancellationToken cancellationToken)
    {
        // requestedSteps for an early invalid_request mirrors the
        // MCP shallow-validation form: the steps total, or the
        // advance increment alone when resuming.
        var shallowRequested = Math.Max(
            0,
            steps is not null || state is null
                ? steps ?? PietStepEngine.DefaultSteps
                : advanceSteps ?? PietStepEngine.DefaultAdvanceSteps);
        PietStepResult? invalid = null;
        if (state is not null && steps is not null)
            invalid = PietStepEngine.InvalidStep(
                "--steps and --state are mutually exclusive: pass --steps to re-execute from the start, or --state with --advance-steps to resume.",
                shallowRequested);
        else if (state is null && advanceSteps is not null)
            invalid = PietStepEngine.InvalidStep(
                "--advance-steps is only valid together with --state.",
                shallowRequested);
        else if (steps is < 0 || advanceSteps is < 0
            || timeoutMs is <= 0 || maxOutputBytes is <= 0
            || codelSize <= 0)
            invalid = PietStepEngine.InvalidStep(
                "--steps and --advance-steps must not be negative, and --codel-size, --timeout-ms, and --max-output-bytes must be positive when specified.",
                shallowRequested);
        else if (!string.IsNullOrWhiteSpace(path) && asciiPietText is not null)
            invalid = PietStepEngine.InvalidStep(
                "path and --ascii-piet-text cannot be specified together.",
                shallowRequested);
        else if (string.IsNullOrWhiteSpace(path)
            && asciiPietText is null && state is null)
            invalid = PietStepEngine.InvalidStep(
                "Specify either path, --ascii-piet-text, or --state.",
                shallowRequested);
        if (invalid is not null)
            return WriteStepResult(invalid, json);

        // The token form caps the expanded program at the state
        // token's own codel limit (no valid token exceeds it), so a
        // hand-crafted token source cannot expand to an unbounded
        // rectangle during parsing; the source-only form executes
        // the already parsed program and stays uncapped.
        try
        {
            var (inputText, inputFromStdin) = await ResolveInputAsync(
                input, cancellationToken);
            // Standard input read in full is known-complete input,
            // so --input - implies --input-closed.
            var effectiveInputClosed = inputClosed || inputFromStdin;
            PietStepResult result;
            if (state is not null && asciiPietText is not null)
            {
                // Inline text supplied with a token goes to the
                // core as-is, without parsing it first: the token
                // is validated first (as in MCP), the format
                // inherits the token's language unless
                // --piet-plus-plus is given, and the source must
                // match the token exactly.
                result = await PietStepEngine.StepCore(
                    asciiPietText, pietPlusPlus ? true : null,
                    inputText, null, advanceSteps, state, null,
                    effectiveInputClosed, timeoutMs, maxOutputBytes,
                    null, PietStateToken.MaxProgramCodels,
                    cancellationToken);
            }
            else if (string.IsNullOrWhiteSpace(path) && asciiPietText is null)
            {
                result = await PietStepEngine.StepCore(
                    null, pietPlusPlus ? true : null, inputText, null,
                    advanceSteps, state, null, effectiveInputClosed,
                    timeoutMs, maxOutputBytes, null,
                    PietStateToken.MaxProgramCodels, cancellationToken);
            }
            else
            {
                var (program, language, source) = LoadSource(
                    path, asciiPietText, codelSize, pietPlusPlus,
                    cancellationToken);
                result = state is null
                    ? await PietStepEngine.StepProgramAsync(
                        program, source,
                        language == LanguageType.PietPlusPlus,
                        inputText,
                        steps ?? PietStepEngine.DefaultSteps,
                        effectiveInputClosed, timeoutMs, maxOutputBytes,
                        cancellationToken)
                    : await PietStepEngine.StepCore(
                        source, language == LanguageType.PietPlusPlus,
                        inputText, null, advanceSteps, state, null,
                        effectiveInputClosed, timeoutMs, maxOutputBytes,
                        null, PietStateToken.MaxProgramCodels,
                        cancellationToken);
            }
            return WriteStepResult(result, json);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            // Ctrl+C: exit quietly, as the root command does.
            return 0;
        }
        catch (Exception ex) when (IsLoadFailure(ex))
        {
            return WriteStepResult(
                new PietStepResult(
                    "parse_error", string.Empty, 0, shallowRequested,
                    false, 0, null, null, ex.Message, null, null),
                json);
        }
    }

    // The root command's limited form: piet_run semantics (input
    // declared complete for the call) from the start or resuming
    // from a state token, bounded only by the options given.
    public static async Task<int> RunLimitedAsync(
        string? path,
        string? asciiPietText,
        int codelSize,
        bool pietPlusPlus,
        string? state,
        long? maxSteps,
        string? input,
        bool json,
        int? timeoutMs,
        long? maxOutputBytes,
        CancellationToken cancellationToken)
    {
        PietRunResult? invalid = null;
        if (maxSteps is <= 0 || timeoutMs is <= 0
            || maxOutputBytes is <= 0 || codelSize <= 0)
            invalid = PietStepEngine.InvalidRun(
                "--max-steps, --codel-size, --timeout-ms, and --max-output-bytes must be positive when specified.");
        else if (!string.IsNullOrWhiteSpace(path)
            && asciiPietText is not null)
            invalid = PietStepEngine.InvalidRun(
                "path and --ascii-piet-text cannot be specified together.");
        else if (string.IsNullOrWhiteSpace(path)
            && asciiPietText is null && state is null)
            invalid = PietStepEngine.InvalidRun(
                "Specify either path, --ascii-piet-text, or --state.");
        if (invalid is not null)
            return WriteRunResult(invalid, json);

        try
        {
            var (inputText, _) = await ResolveInputAsync(
                input, cancellationToken);
            PietRunResult result;
            if (state is not null && asciiPietText is not null)
            {
                // As in StepAsync: inline text with a token goes
                // to the core as-is (token validated first, format
                // inherited unless --piet-plus-plus is given).
                result = await PietStepEngine.RunCore(
                    asciiPietText, pietPlusPlus ? true : null,
                    inputText, maxSteps, timeoutMs, maxOutputBytes,
                    state, null, PietStateToken.MaxProgramCodels,
                    cancellationToken);
            }
            else if (string.IsNullOrWhiteSpace(path) && asciiPietText is null)
            {
                result = await PietStepEngine.RunCore(
                    null, pietPlusPlus ? true : null, inputText,
                    maxSteps, timeoutMs, maxOutputBytes, state, null,
                    PietStateToken.MaxProgramCodels, cancellationToken);
            }
            else
            {
                var (program, language, source) = LoadSource(
                    path, asciiPietText, codelSize, pietPlusPlus,
                    cancellationToken);
                result = state is null
                    ? await PietStepEngine.RunProgramAsync(
                        program, source,
                        language == LanguageType.PietPlusPlus,
                        inputText, maxSteps, timeoutMs, maxOutputBytes,
                        cancellationToken)
                    : await PietStepEngine.RunCore(
                        source, language == LanguageType.PietPlusPlus,
                        inputText, maxSteps, timeoutMs, maxOutputBytes,
                        state, null, PietStateToken.MaxProgramCodels,
                        cancellationToken);
            }
            return WriteRunResult(result, json);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception ex) when (IsLoadFailure(ex))
        {
            return WriteRunResult(
                new PietRunResult(
                    "parse_error", string.Empty, false, ex.Message,
                    0, 0, null, null),
                json);
        }
    }

    // Loads the program with the root command's language
    // determination and reports the source text state tokens store
    // for it: inline or text-file source as supplied at codel size
    // 1 (so a token issued by MCP from the same text matches, and
    // resuming with the same file matches), or the converted
    // ascii-piet/ascii-piet++ text of the parsed program otherwise
    // (an image, or a program sampled at another codel size, whose
    // original form does not represent the executed program; the
    // token also stores the program dimensions, so an
    // image-origin token resumes without the image).
    static (PietProgram Program, LanguageType Language, string Source)
        LoadSource(
            string? path,
            string? asciiPietText,
            int codelSize,
            bool pietPlusPlus,
            CancellationToken cancellationToken)
    {
        var (program, language) = PietCommandActions.LoadProgram(
            path, asciiPietText, codelSize, pietPlusPlus,
            interpretImageAsPietPlusPlus: false, cancellationToken);
        string source;
        if (codelSize == 1 && asciiPietText is not null)
            source = asciiPietText;
        else if (codelSize == 1 && IsTextFile(path!))
            source = File.ReadAllText(path!);
        else
            source = PietStateToken.FormatSource(program, language);
        return (program, language, source);
    }

    static bool IsTextFile(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Equals(".txt", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".ap", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".ascii-piet", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".appp", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".txt2", StringComparison.OrdinalIgnoreCase);
    }

    static bool IsLoadFailure(Exception ex)
        => ex is IOException or InvalidDataException
            or ArgumentException or UnauthorizedAccessException;

    static async Task<(string Text, bool FromStdin)> ResolveInputAsync(
        string? input, CancellationToken cancellationToken)
    {
        if (input is null)
            return (string.Empty, false);
        if (input != "-")
            return (input, false);
        return (await Console.In.ReadToEndAsync(cancellationToken), true);
    }

    internal static int WriteStepResult(PietStepResult result, bool json)
    {
        if (json)
        {
            Console.Out.WriteLine(JsonSerializer.Serialize(
                result, PietStepJsonContext.Default.PietStepResult));
            return ExitCodeFor(result.Status);
        }
        Console.Out.Write(result.OutputText);
        Console.Error.WriteLine(
            $"status: {result.Status} (steps {result.Steps}/{result.RequestedSteps})");
        if (result.WaitingForInput is not null)
            Console.Error.WriteLine(
                $"waiting for input: {result.WaitingForInput.Kind}");
        if (result.State is { } state)
        {
            Console.Error.WriteLine(
                $"position: ({state.Position.X}, {state.Position.Y})  dp: {state.Dp}  cc: {state.Cc}");
            Console.Error.WriteLine(
                $"block: {state.BlockColor} (size {state.BlockSize})");
            Console.Error.WriteLine(state.LastStep is null
                ? "last: (none)"
                : $"last: {state.LastStep.Command ?? "(no command)"} ({state.LastStep.FromColor} -> {state.LastStep.ToColor}, block size {state.LastStep.BlockSize})");
            Console.Error.WriteLine(
                $"stack (depth {state.StackDepth}): {state.Stack.GetRawText()}"
                + (state.StackTruncated ? " (truncated)" : string.Empty)
                + (state.ParentStackDepth > 0
                    ? $" (parent stack depth {state.ParentStackDepth})"
                    : string.Empty));
        }
        Console.Error.WriteLine(
            $"input consumed: {result.InputConsumed}");
        if (result.Truncated)
            Console.Error.WriteLine("output truncated: true");
        if (result.Error is not null)
            Console.Error.WriteLine($"error: {result.Error}");
        WriteStateToken(result.StateToken, result.StateTokenUnavailableReason);
        return ExitCodeFor(result.Status);
    }

    internal static int WriteRunResult(PietRunResult result, bool json)
    {
        if (json)
        {
            Console.Out.WriteLine(JsonSerializer.Serialize(
                result, PietStepJsonContext.Default.PietRunResult));
            return ExitCodeFor(result.Status);
        }
        Console.Out.Write(result.OutputText);
        Console.Error.WriteLine(
            $"status: {result.Status} (steps {result.Steps})");
        Console.Error.WriteLine(
            $"input consumed: {result.InputConsumed}");
        if (result.Truncated)
            Console.Error.WriteLine("output truncated: true");
        if (result.Error is not null)
            Console.Error.WriteLine($"error: {result.Error}");
        WriteStateToken(result.StateToken, result.StateTokenUnavailableReason);
        return ExitCodeFor(result.Status);
    }

    static void WriteStateToken(string? stateToken, string? unavailableReason)
    {
        Console.Error.WriteLine(stateToken is not null
            ? $"stateToken: {stateToken}"
            : "stateToken: (none)");
        if (unavailableReason is not null)
            Console.Error.WriteLine(
                $"stateToken unavailable: {unavailableReason}");
    }

    // completed/paused/step_limit/output_limit are normal stops;
    // waiting_input and timeout get dedicated codes so scripts can
    // loop on them; invalid_request/parse_error/runtime_error are
    // errors.
    internal static int ExitCodeFor(string status) => status switch
    {
        "completed" or "paused" or "step_limit" or "output_limit" => 0,
        "waiting_input" => 3,
        "timeout" => 124,
        _ => 1,
    };
}
