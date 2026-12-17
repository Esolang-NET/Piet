using Esolang.Piet.Parser;
using Esolang.Piet.Processor;
using Esolang.Processor;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Esolang.Piet.Interpreter.Step;

/// <summary>
/// The step/run execution core shared by the <c>dotnet-piet-mcp</c>
/// tools (<c>piet_run</c> / <c>piet_step</c>) and the
/// <c>dotnet-piet</c> CLI (<c>step</c> subcommand and the root
/// command's <c>--state</c> / <c>--max-steps</c> form), so both
/// surfaces share one result shape, one state-token form, and one
/// set of execution semantics. The hosts differ only in the bounds
/// they pass in: the MCP server caps steps, time, output, and
/// program size, while the CLI leaves steps uncapped and makes the
/// time/output bounds opt-in options. Internal to the two tool
/// packages; not a published API.
/// </summary>
static class PietStepEngine
{
    /// <summary>Default total step count for a step execution.</summary>
    internal const long DefaultSteps = 1_000;
    /// <summary>Default step increment when resuming from a state token.</summary>
    internal const long DefaultAdvanceSteps = 1_000;
    /// <summary>
    /// Maximum number of top-level stack elements included in a
    /// step state (the top of the stack is kept).
    /// </summary>
    internal const int MaxStackElements = 256;
    /// <summary>
    /// Maximum number of stack JSON nodes (numbers and nested arrays)
    /// included in a step state.
    /// </summary>
    internal const int MaxStackNodes = 1_024;
    /// <summary>
    /// Maximum nesting depth of stack values included in a step
    /// state (top-level values are depth 1); a nested stack at the
    /// limit appears as an empty array. This keeps the stack JSON
    /// far below the default JSON reader/writer depth limit of 64,
    /// so a deeply nested Piet++ stack cannot make building or
    /// serializing the result throw.
    /// </summary>
    internal const int MaxStackDepth = 32;

    // Saturating addition for cumulative counts: a token's counts
    // leave headroom for one bounded MCP advance, but the CLI
    // accepts unbounded budgets/input, so clamp at long.MaxValue
    // instead of overflowing. Both operands are non-negative.
    internal static long SaturatingAdd(long left, long right)
        => left > long.MaxValue - right ? long.MaxValue : left + right;

    // CLI entry point: step execution of an already parsed program
    // (from an image file, inline text, or an ascii-piet file),
    // where source is the text state tokens store for it (the
    // inline text as supplied, or the converted text of a file
    // program). No step cap; timeout/output bounds only when the
    // caller passes them.
    internal static async Task<PietStepResult> StepProgramAsync(
        PietProgram program,
        string source,
        bool pietPlusPlus,
        string input,
        long steps,
        bool inputClosed,
        int? timeoutMs,
        long? maxOutputBytes,
        CancellationToken cancellationToken)
    {
        using var scope = PietTimeoutScope.Start(
            timeoutMs, null, cancellationToken);
        return await ExecuteStepAsync(
            program, source, pietPlusPlus, input, steps, 0, 0,
            inputClosed, true, null, timeoutMs, maxOutputBytes,
            scope.Token, scope.TimeoutToken, cancellationToken);
    }

    // CLI entry point: piet_run-form execution of an already parsed
    // program, as StepProgramAsync. A null maxSteps runs to
    // completion (the CLI root command's default).
    internal static async Task<PietRunResult> RunProgramAsync(
        PietProgram program,
        string source,
        bool pietPlusPlus,
        string input,
        long? maxSteps,
        int? timeoutMs,
        long? maxOutputBytes,
        CancellationToken cancellationToken)
    {
        using var scope = PietTimeoutScope.Start(
            timeoutMs, null, cancellationToken);
        return await ExecuteRunAsync(
            program, source, pietPlusPlus, input, maxSteps, 0, 0,
            true, null, timeoutMs, maxOutputBytes,
            scope.Token, scope.TimeoutToken, cancellationToken);
    }

    internal static PietRunResult InvalidRun(
        string error, long steps = 0, long inputConsumed = 0)
        => new(
            "invalid_request", string.Empty, false, error, steps,
            inputConsumed, null, null);

    internal static PietStepResult InvalidStep(
        string error, long requestedSteps, long steps = 0, long inputConsumed = 0)
        => new(
            "invalid_request", string.Empty, steps, requestedSteps, false,
            inputConsumed, null, null, error, null, null);

    // The outcome of resolving a state token against the caller's
    // source/format/input arguments, shared by piet_run and
    // piet_step. On success Error is null and Source is the
    // effective converted source text; on failure Data still
    // carries the token's cumulative counts when decoding got that
    // far, so the caller can report them. TimedOut distinguishes a
    // timeout during decoding from an invalid_request rejection.
    sealed record TokenResolution(
        PietStateTokenData? Data,
        string? Source,
        bool PietPlusPlus,
        bool IncludeStateSource,
        string? Error,
        bool TimedOut);

    static TokenResolution ResolveStateToken(
        string state,
        string? source,
        bool? formatPietPlusPlus,
        string input,
        bool? includeStateSource,
        CancellationToken token,
        CancellationToken timeoutToken,
        CancellationToken cancellationToken)
    {
        PietStateTokenData tokenData;
        try
        {
            tokenData = PietStateToken.Decode(state, token);
        }
        catch (PietStateTokenException ex)
        {
            return new TokenResolution(
                null, null, false, true, ex.Message, false);
        }
        catch (OperationCanceledException)
            when (timeoutToken.IsCancellationRequested
                && !cancellationToken.IsCancellationRequested)
        {
            return new TokenResolution(
                null, null, false, true, null, true);
        }

        // Omitted includeStateSource inherits the incoming token's
        // form, so a hash-only workflow stays hash-only.
        var effectiveIncludeStateSource =
            includeStateSource ?? tokenData.Source is not null;
        var pietPlusPlus = tokenData.Language == LanguageType.PietPlusPlus;
        TokenResolution Failure(string error) => new(
            tokenData, null, pietPlusPlus, effectiveIncludeStateSource,
            error, false);

        if (formatPietPlusPlus is { } passedFormat
            && passedFormat != pietPlusPlus)
            return Failure("format does not match the state token's format.");

        string effectiveSource;
        if (tokenData.Source is { } embeddedSource)
        {
            if (source is not null && source != embeddedSource)
                return Failure(
                    "source does not match the source embedded in the state token.");
            effectiveSource = embeddedSource;
        }
        else
        {
            if (source is null)
                return Failure(
                    "source is required to resume from this state token, which embeds only a source hash. Pass the same source the token was issued for.");
            var hash = PietStateToken.ComputeSourceHash(
                source, tokenData.Language);
            if (!hash.AsSpan().SequenceEqual(tokenData.SourceHash))
                return Failure(
                    "source does not match the state token's source hash. Pass the same source and format the token was issued for.");
            effectiveSource = source;
        }

        // inputClosed is part of the token state: once the input
        // was declared complete (and EOF may already have been
        // delivered), a resume cannot reopen it or append more
        // input.
        if (tokenData.InputClosed && input.Length > 0)
            return Failure(
                "input cannot be appended because the state token was issued with inputClosed.");

        return new TokenResolution(
            tokenData, effectiveSource, pietPlusPlus,
            effectiveIncludeStateSource, null, false);
    }

    // Pads a parsed program to the token's stored dimensions with
    // black codels (the converted source text may trim trailing
    // black columns). False when the parsed program is wider or
    // taller than the token dimensions, which no issued token can
    // produce: the source text and the dimensions disagree.
    static bool TryExpandToTokenDimensions(
        PietProgram program, PietStateTokenData tokenData,
        out PietProgram expanded)
    {
        if (program.Width > tokenData.Width
            || program.Height > tokenData.Height)
        {
            expanded = program;
            return false;
        }
        expanded = PietStateToken.ExpandProgram(
            program, tokenData.Width, tokenData.Height);
        return true;
    }

    // Internal so tests can pass a pre-cancelled timeout token and
    // exercise the parse-timeout path deterministically instead of
    // racing a 1 ms budget against the parser. Shallow argument
    // validation (length caps, format spelling, source presence)
    // has already happened in RunAsync; this core resolves the
    // effective source/format/state (decoding the token when
    // resuming), parses, executes, and issues the result's state
    // token, all inside the timeout budget. maxSteps is this
    // call's step budget (from the start, or additional steps when
    // resuming); the reported steps/inputConsumed are cumulative,
    // and outputText is this call's increment when resuming. The
    // input is always declared complete for the call; an issued
    // token stores that declaration only once the supplied input
    // was fully consumed (see Result).
    internal static async Task<PietRunResult> RunCore(
        string? source,
        bool? formatPietPlusPlus,
        string input,
        long? maxSteps,
        int? timeoutMs,
        long? maxOutputBytes,
        string? state,
        bool? includeStateSource,
        int maxCodels,
        CancellationToken cancellationToken,
        CancellationToken? timeoutTokenOverride = null)
    {
        // Start the timeout budget before token decoding and parsing
        // so both count against timeoutMs. The parsers check the
        // token per character; the dimension cap bounds the
        // uninterruptible padding step.
        using var scope = PietTimeoutScope.Start(
            timeoutMs, timeoutTokenOverride, cancellationToken);
        var timeoutToken = scope.TimeoutToken;
        var token = scope.Token;

        string effectiveSource;
        bool pietPlusPlus;
        // Omitted includeStateSource embeds the source from the
        // start and inherits the incoming token's form when
        // resuming, so a hash-only workflow stays hash-only.
        var effectiveIncludeStateSource = includeStateSource ?? true;
        PietStateTokenData? tokenData = null;
        long baseSteps = 0;
        long baseInputConsumed = 0;
        if (state is null)
        {
            effectiveSource = source!;
            pietPlusPlus = formatPietPlusPlus ?? false;
        }
        else
        {
            var resolution = ResolveStateToken(
                state, source, formatPietPlusPlus, input,
                includeStateSource, token, timeoutToken,
                cancellationToken);
            if (resolution.TimedOut)
            {
                return new PietRunResult(
                    "timeout", string.Empty, false,
                    $"Execution timed out after {timeoutMs} ms.",
                    0, 0, null, null);
            }
            tokenData = resolution.Data;
            baseSteps = tokenData?.Resume.Steps ?? 0;
            baseInputConsumed = tokenData?.InputConsumed ?? 0;
            if (resolution.Error is { } resolutionError)
                return InvalidRun(
                    resolutionError, baseSteps, baseInputConsumed);
            effectiveSource = resolution.Source!;
            pietPlusPlus = resolution.PietPlusPlus;
            effectiveIncludeStateSource = resolution.IncludeStateSource;
        }
        if (!HasAcceptableDimensions(effectiveSource, pietPlusPlus, maxCodels))
        {
            return InvalidRun(
                $"source expands to more than {maxCodels} codels (width x height after row padding).",
                baseSteps, baseInputConsumed);
        }

        var (parsedProgram, parseStatus, parseError) = TryParseProgram(
            effectiveSource, pietPlusPlus, token, timeoutToken,
            cancellationToken, timeoutMs);
        if (parsedProgram is null)
        {
            // No execution started, so there is no state to continue
            // from; the cumulative counts are the token's base.
            return new PietRunResult(
                parseStatus!, string.Empty, false, parseError,
                baseSteps, baseInputConsumed, null, null);
        }
        var program = parsedProgram;
        if (tokenData is not null
            && !TryExpandToTokenDimensions(
                parsedProgram, tokenData, out program))
        {
            return InvalidRun(
                "The state token dimensions do not match the source.",
                baseSteps, baseInputConsumed);
        }

        return await ExecuteRunAsync(
            program, effectiveSource, pietPlusPlus, input, maxSteps,
            baseSteps, baseInputConsumed, effectiveIncludeStateSource,
            tokenData?.Resume, timeoutMs, maxOutputBytes, token,
            timeoutToken, cancellationToken);
    }

    // Executes a parsed program in piet_run form (input declared
    // complete for the call) and builds the result, issuing a state
    // token for continuable stops. Shared by RunCore (source text /
    // state token form) and the CLI, which supplies an already parsed
    // program (for example from an image) plus the converted source
    // text its state tokens store.
    internal static async Task<PietRunResult> ExecuteRunAsync(
        PietProgram program,
        string effectiveSource,
        bool pietPlusPlus,
        string input,
        long? maxSteps,
        long baseSteps,
        long baseInputConsumed,
        bool effectiveIncludeStateSource,
        PietResumeState? resume,
        int? timeoutMs,
        long? maxOutputBytes,
        CancellationToken token,
        CancellationToken timeoutToken,
        CancellationToken cancellationToken)
    {
        // maxSteps is this call's budget on top of the cumulative
        // base (null is unlimited, the CLI default); the saturating
        // addition keeps an unbounded CLI budget from overflowing
        // past the token's cumulative count.
        var context = resume is null
            ? new PietContext(
                program,
                pietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet)
                {
                    MaxSteps = maxSteps is null
                        ? null
                        : SaturatingAdd(baseSteps, maxSteps.Value),
                }
            : new PietContext(
                program,
                pietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet,
                resume)
                {
                    MaxSteps = maxSteps is null
                        ? null
                        : SaturatingAdd(baseSteps, maxSteps.Value),
                };

        var inputIndex = 0;

        // Builds a result at a stop point, issuing a state token
        // for continuable statuses. Completed and pre-execution
        // stops carry no token and no unavailable reason;
        // output_limit carries the reason instead of a token (see
        // OutputLimitTokenReason).
        PietRunResult Result(
            string status,
            StringBuilder output,
            bool truncated,
            long inputConsumed,
            string? error)
        {
            var stateToken = (string?)null;
            var unavailableReason = (string?)null;
            if (status is "step_limit" or "timeout" or "runtime_error")
            {
                // The input is declared complete for this call, but
                // the token only stores that declaration once the
                // supplied input was fully consumed: with input
                // still unconsumed at the stop point, the token
                // stays open so the caller can re-supply the
                // remainder beyond inputConsumed when resuming
                // (the token does not retain it). Once fully
                // consumed, no remainder exists to lose, and EOF
                // may already have been delivered.
                (stateToken, unavailableReason) = IssueStateTokenCore(
                    context, effectiveSource, pietPlusPlus,
                    effectiveIncludeStateSource, inputConsumed,
                    // Judged by this call's index, not the
                    // cumulative count, whose saturating addition
                    // could hide full consumption near long.MaxValue.
                    inputClosed: inputIndex >= input.Length,
                    program.Width, program.Height,
                    cancellationToken);
            }
            else if (status is "output_limit")
            {
                unavailableReason = OutputLimitTokenReason;
            }
            return new PietRunResult(
                status, output.ToString(), truncated, error,
                context.Steps, inputConsumed,
                stateToken, unavailableReason);
        }

        var output = new StringBuilder();
        var outputBytes = 0L;
        var truncated = false;
        string status;
        string? error = null;

        try
        {
            var processor = new PietProcessor(context);
            await foreach (var ioEvent in processor.RunAsyncEnumerable(cancellationToken: token).ConfigureAwait(false))
            {
                switch (ioEvent)
                {
                    case IOEvent.InputCharEvent inputChar:
                        if (inputIndex < input.Length)
                            inputChar.Write(input[inputIndex++]);
                        break;
                    case IOEvent.InputIntEvent inputInt:
                        if (TryReadInputInt(input, ref inputIndex, out var value))
                            inputInt.Write(value);
                        break;
                    case IOEvent.OutputCharEvent outputChar:
                        if (!TryAppend(output, outputChar.Output.ToString(), maxOutputBytes, ref outputBytes))
                        {
                            truncated = true;
                            return Result(
                                "output_limit", output, truncated,
                                SaturatingAdd(baseInputConsumed, inputIndex),
                                $"Output limit of {maxOutputBytes} bytes reached.");
                        }
                        break;
                    case IOEvent.OutputIntEvent outputInt:
                        var text = outputInt.Output.ToString(CultureInfo.InvariantCulture) + "\n";
                        if (!TryAppend(output, text, maxOutputBytes, ref outputBytes))
                        {
                            truncated = true;
                            return Result(
                                "output_limit", output, truncated,
                                SaturatingAdd(baseInputConsumed, inputIndex),
                                $"Output limit of {maxOutputBytes} bytes reached.");
                        }
                        break;
                    case IOEvent.EndEvent:
                        break;
                }
            }

            // The processor yields a normal End event even when cancelled, so
            // distinguish timeout by our own cancellation state.
            if (timeoutToken.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                status = "timeout";
                error = $"Execution timed out after {timeoutMs} ms.";
            }
            else if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
            else
            {
                status = "completed";
            }
        }
        catch (PietStepLimitException)
        {
            status = "step_limit";
            error = $"Step limit of {maxSteps} reached.";
        }
        // The processor exits gracefully on cancellation, which is
        // distinguished after the loop above; the filter keeps the
        // caller-cancellation throw from becoming a runtime_error.
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            status = "runtime_error";
            error = ex.Message;
        }

        return Result(
            status, output, truncated,
            SaturatingAdd(baseInputConsumed, inputIndex), error);
    }

    // piet_run's output_limit keeps the fitting prefix of the
    // incomplete step's output, so a token for the previous step
    // boundary would re-produce that prefix on resume and duplicate
    // it. piet_step rolls the incomplete output back instead, so
    // its output_limit token is resumable.
    const string OutputLimitTokenReason =
        "No state token is issued for an output_limit stop in a " +
        "run-form execution (piet_run / dotnet-piet root), because " +
        "outputText already contains a prefix of the incomplete " +
        "step's output and resuming would duplicate it. Re-run " +
        "with a larger output limit, or use a step-form execution " +
        "(piet_step / dotnet-piet step), whose output_limit state " +
        "token is resumable.";

    // Parses the source, reporting parse_error / timeout (during
    // parsing) as a status instead of throwing. Caller cancellation
    // propagates.
    internal static (PietProgram? Program, string? Status, string? Error) TryParseProgram(
        string source,
        bool pietPlusPlus,
        CancellationToken token,
        CancellationToken timeoutToken,
        CancellationToken cancellationToken,
        int? timeoutMs)
    {
        try
        {
            if (source.Any(static c => c > 0x7F))
                return (null, "parse_error",
                    "source must be ASCII text (one character per codel).");
            var bytes = Encoding.ASCII.GetBytes(source);
            var program = pietPlusPlus
                ? AsciiPietPlusPlusParser.Parse(bytes, codelSize: 1, token)
                : AsciiPietParser.Parse(bytes, codelSize: 1, token);
            return (program, null, null);
        }
        catch (OperationCanceledException) when (timeoutToken.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return (null, "timeout", $"Execution timed out after {timeoutMs} ms.");
        }
        // Caller cancellation matches neither filter and propagates.
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
        {
            return (null, "parse_error", ex.Message);
        }
    }

    // Internal so tests can pass a pre-cancelled timeout token, as
    // with RunCore. Shallow argument validation (mutual exclusion,
    // length caps, format spelling) has already happened in StepAsync;
    // this core resolves the effective source/format/state (decoding
    // the token when resuming), parses, executes, and issues the
    // result's state token, all inside the timeout budget.
    internal static async Task<PietStepResult> StepCore(
        string? source,
        bool? formatPietPlusPlus,
        string input,
        long? steps,
        long? advanceSteps,
        string? state,
        bool? includeStateSource,
        bool inputClosed,
        int? timeoutMs,
        long? maxOutputBytes,
        long? stepsCap,
        int maxCodels,
        CancellationToken cancellationToken,
        CancellationToken? timeoutTokenOverride = null)
    {
        // Start the timeout budget before token decoding and parsing
        // so both count against timeoutMs.
        using var scope = PietTimeoutScope.Start(
            timeoutMs, timeoutTokenOverride, cancellationToken);
        var timeoutToken = scope.TimeoutToken;
        var token = scope.Token;

        // Resolve the execution form. Re-execution targets a clamped
        // total from the start; resuming targets the token's
        // cumulative steps plus the clamped increment, and reports
        // cumulative steps/input from the token's base counts.
        string effectiveSource;
        bool pietPlusPlus;
        // Omitted includeStateSource embeds the source for
        // re-execution and inherits the incoming token's form when
        // resuming, so a hash-only workflow stays hash-only.
        var effectiveIncludeStateSource = includeStateSource ?? true;
        // The inputClosed declaration is part of the token state:
        // resuming a token issued with it keeps the input closed
        // even when this call does not repeat the declaration.
        var effectiveInputClosed = inputClosed;
        PietStateTokenData? tokenData = null;
        long baseSteps = 0;
        long baseInputConsumed = 0;
        long requestedSteps;
        if (state is null)
        {
            effectiveSource = source!;
            pietPlusPlus = formatPietPlusPlus ?? false;
            requestedSteps = Math.Clamp(
                steps ?? DefaultSteps, 0, stepsCap ?? long.MaxValue);
        }
        else
        {
            var advance = Math.Clamp(
                advanceSteps ?? DefaultAdvanceSteps, 0,
                stepsCap ?? long.MaxValue);
            var resolution = ResolveStateToken(
                state, source, formatPietPlusPlus, input,
                includeStateSource, token, timeoutToken,
                cancellationToken);
            if (resolution.TimedOut)
            {
                // The token's cumulative counts are unknown, so
                // requestedSteps is the clamped increment alone.
                return new PietStepResult(
                    "timeout", string.Empty, 0, advance, false, 0, null,
                    null, $"Execution timed out after {timeoutMs} ms.",
                    null, null);
            }
            tokenData = resolution.Data;
            baseSteps = tokenData?.Resume.Steps ?? 0;
            baseInputConsumed = tokenData?.InputConsumed ?? 0;
            requestedSteps = SaturatingAdd(baseSteps, advance);
            if (resolution.Error is { } resolutionError)
            {
                return InvalidStep(
                    resolutionError, requestedSteps,
                    baseSteps, baseInputConsumed);
            }
            effectiveSource = resolution.Source!;
            pietPlusPlus = resolution.PietPlusPlus;
            effectiveIncludeStateSource = resolution.IncludeStateSource;
            effectiveInputClosed = tokenData!.InputClosed || inputClosed;
        }
        if (!HasAcceptableDimensions(effectiveSource, pietPlusPlus, maxCodels))
        {
            return InvalidStep(
                $"source expands to more than {maxCodels} codels (width x height after row padding).",
                requestedSteps, baseSteps, baseInputConsumed);
        }

        var (parsedProgram, parseStatus, parseError) = TryParseProgram(
            effectiveSource, pietPlusPlus, token, timeoutToken,
            cancellationToken, timeoutMs);
        if (parsedProgram is null)
        {
            // No execution started, so there is no state to report.
            return new PietStepResult(
                parseStatus!, string.Empty, baseSteps, requestedSteps,
                false, baseInputConsumed, null, null, parseError,
                null, null);
        }
        var program = parsedProgram;
        if (tokenData is not null
            && !TryExpandToTokenDimensions(
                parsedProgram, tokenData, out program))
        {
            return InvalidStep(
                "The state token dimensions do not match the source.",
                requestedSteps, baseSteps, baseInputConsumed);
        }

        return await ExecuteStepAsync(
            program, effectiveSource, pietPlusPlus, input,
            requestedSteps, baseSteps, baseInputConsumed,
            effectiveInputClosed, effectiveIncludeStateSource,
            tokenData?.Resume, timeoutMs, maxOutputBytes, token,
            timeoutToken, cancellationToken);
    }

    // Executes a parsed program in piet_step form up to the
    // cumulative requestedSteps total and builds the result with the
    // boundary state and a fresh state token. Shared by StepCore
    // (source text / state token form) and the CLI, which supplies an
    // already parsed program plus the converted source text its state
    // tokens store.
    internal static async Task<PietStepResult> ExecuteStepAsync(
        PietProgram program,
        string effectiveSource,
        bool pietPlusPlus,
        string input,
        long requestedSteps,
        long baseSteps,
        long baseInputConsumed,
        bool effectiveInputClosed,
        bool effectiveIncludeStateSource,
        PietResumeState? resume,
        int? timeoutMs,
        long? maxOutputBytes,
        CancellationToken token,
        CancellationToken timeoutToken,
        CancellationToken cancellationToken)
    {
        var context = resume is null
            ? new PietContext(
                program,
                pietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet)
            : new PietContext(
                program,
                pietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet,
                resume);

        var inputIndex = 0;

        // Builds a result at a stop point, issuing a state token for
        // resumable statuses. Completed and pre-execution stops carry
        // no token and no unavailable reason.
        PietStepResult Result(
            string status,
            StringBuilder output,
            long completedSteps,
            bool truncated,
            long inputConsumed,
            PietStepWaitingForInput? waitingForInput,
            string? error)
        {
            var state = BuildState(context, pietPlusPlus);
            var stateToken = (string?)null;
            var unavailableReason = (string?)null;
            if (status is "paused" or "waiting_input" or "timeout"
                or "output_limit" or "runtime_error")
            {
                // The inputClosed declaration is stored only once
                // the supplied input was fully consumed: with input
                // still unconsumed at the stop point, the token
                // stays open so the caller can re-supply the
                // remainder beyond inputConsumed when resuming (the
                // token does not retain it) and declare it complete
                // again there. A token resumed from an already
                // closed token took no appended input, so it stays
                // closed.
                (stateToken, unavailableReason) = IssueStateToken(
                    context, state, effectiveSource, pietPlusPlus,
                    effectiveIncludeStateSource, inputConsumed,
                    // This call's index, as in ExecuteRunAsync:
                    // the cumulative count saturates near
                    // long.MaxValue and could hide full consumption.
                    effectiveInputClosed
                        && inputIndex >= input.Length,
                    program.Width, program.Height,
                    cancellationToken);
            }
            return new PietStepResult(
                status, output.ToString(), completedSteps,
                requestedSteps, truncated, inputConsumed,
                waitingForInput, state,
                error, stateToken, unavailableReason);
        }

        if (requestedSteps == baseSteps)
        {
            // Observing the initial or resumed state; the program is
            // not executed even if it would terminate immediately, and
            // no input is consumed.
            return Result(
                "paused", new StringBuilder(), baseSteps, false,
                baseInputConsumed, null, null);
        }

        var output = new StringBuilder();
        var outputBytes = 0L;
        var truncated = false;
        var completedSteps = baseSteps;
        string status;
        var error = (string?)null;

        try
        {
            var processor = new PietProcessor(context);
            await foreach (var ioEvent in processor
                .RunAsyncEnumerable(emitStepEvents: true, cancellationToken: token)
                .ConfigureAwait(false))
            {
                if (ioEvent is IOEvent.StepEvent stepEvent)
                {
                    completedSteps = stepEvent.Steps;
                    if (completedSteps >= requestedSteps)
                    {
                        return Result(
                            "paused", output, completedSteps, truncated,
                            SaturatingAdd(baseInputConsumed, inputIndex), null, null);
                    }
                }

                // Timeout / caller cancellation is checked at every
                // event boundary (after a step event has been counted,
                // before an I/O event is acted on), so it surfaces as
                // OperationCanceledException here instead of only
                // being visible after a graceful End event; the catch
                // below reports the timeout case with the boundary
                // state, and an I/O step stopped this way contributes
                // neither input consumption nor output.
                token.ThrowIfCancellationRequested();

                switch (ioEvent)
                {
                    case IOEvent.InputCharEvent inputChar:
                        if (inputIndex < input.Length)
                            inputChar.Write(input[inputIndex++]);
                        else if (!effectiveInputClosed)
                        {
                            // Stop with the input step unexecuted; the
                            // captured state is the previous boundary.
                            return Result(
                                "waiting_input", output, completedSteps,
                                truncated, SaturatingAdd(baseInputConsumed, inputIndex),
                                new PietStepWaitingForInput("char"), null);
                        }
                        // Input closed: write nothing (EOF pushes nothing).
                        break;
                    case IOEvent.InputIntEvent inputInt:
                        if (inputIndex >= input.Length)
                        {
                            if (!effectiveInputClosed)
                            {
                                return Result(
                                    "waiting_input", output, completedSteps,
                                    truncated, SaturatingAdd(baseInputConsumed, inputIndex),
                                    new PietStepWaitingForInput("int"), null);
                            }
                            // Input closed: write nothing (EOF pushes nothing).
                        }
                        else if (input.IndexOf('\n', inputIndex) < 0 && !effectiveInputClosed)
                        {
                            // The final line is not newline-terminated
                            // yet, so it is not consumed: appending the
                            // rest of the line and re-executing (or
                            // re-supplying it when resuming) reads it
                            // whole.
                            return Result(
                                "waiting_input", output, completedSteps,
                                truncated, SaturatingAdd(baseInputConsumed, inputIndex),
                                new PietStepWaitingForInput("int"), null);
                        }
                        else if (TryReadInputInt(input, ref inputIndex, out var value))
                        {
                            inputInt.Write(value);
                        }
                        // An unparsable line is consumed and pushes
                        // nothing, as in piet_run.
                        break;
                    case IOEvent.OutputCharEvent outputChar:
                        if (!TryAppendStepOutput(output, outputChar.Output.ToString(),
                                maxOutputBytes, ref outputBytes))
                        {
                            truncated = true;
                            return Result(
                                "output_limit", output, completedSteps,
                                truncated, SaturatingAdd(baseInputConsumed, inputIndex),
                                null,
                                $"Output limit of {maxOutputBytes} bytes reached.");
                        }
                        break;
                    case IOEvent.OutputIntEvent outputInt:
                        var text = outputInt.Output.ToString(CultureInfo.InvariantCulture) + "\n";
                        if (!TryAppendStepOutput(output, text, maxOutputBytes, ref outputBytes))
                        {
                            truncated = true;
                            return Result(
                                "output_limit", output, completedSteps,
                                truncated, SaturatingAdd(baseInputConsumed, inputIndex),
                                null,
                                $"Output limit of {maxOutputBytes} bytes reached.");
                        }
                        break;
                    case IOEvent.EndEvent:
                        break;
                }
            }

            // Cancellation that struck after the program ended but
            // before this point is reported the same way.
            token.ThrowIfCancellationRequested();
            status = "completed";
        }
        catch (OperationCanceledException)
            when (timeoutToken.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // Timeout struck during execution (surfaced by the
            // event-boundary check above): report it with the last
            // completed boundary state. Caller cancellation matches
            // neither this filter nor the runtime_error one and
            // propagates.
            status = "timeout";
            error = $"Execution timed out after {timeoutMs} ms.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            status = "runtime_error";
            error = ex.Message;
        }

        return Result(
            status, output, completedSteps, truncated,
            SaturatingAdd(baseInputConsumed, inputIndex), null, error);
    }

    // Issues a state token for the context's current boundary state,
    // or reports why issuance was given up: a Piet++ stack that
    // contains itself (CaptureResumeState refuses it), a state over
    // the restore limits, or a compressed form too large to encode
    // as a practical token.
    internal static (string? Token, string? UnavailableReason) IssueStateToken(
        PietContext context,
        PietStepState state,
        string source,
        bool pietPlusPlus,
        bool includeStateSource,
        long inputConsumed,
        bool inputClosed,
        int width,
        int height,
        CancellationToken cancellationToken = default)
    {
        // Cheap pre-checks from the bounded display snapshot, so a
        // stack already known to exceed the token limits is not
        // copied in full only to be rejected by the encoder.
        if (state.ParentStackDepth > PietStateToken.MaxParentDepth
            || state.StackDepth > PietStateToken.MaxStackElements)
        {
            return (null, StateTokenTooLargeReason);
        }
        return IssueStateTokenCore(
            context, source, pietPlusPlus, includeStateSource,
            inputConsumed, inputClosed, width, height,
            cancellationToken);
    }

    // IssueStateToken without a caller-supplied display snapshot,
    // for piet_run, which builds none: the same cheap pre-checks
    // run on a zero-limit capture (full depth counts, no stack
    // copy), so a stack already known to exceed the token limits
    // is not copied in full only to be rejected by the encoder.
    static (string? Token, string? UnavailableReason) IssueStateTokenCore(
        PietContext context,
        string source,
        bool pietPlusPlus,
        bool includeStateSource,
        long inputConsumed,
        bool inputClosed,
        int width,
        int height,
        CancellationToken cancellationToken)
    {
        var snapshot = context.CaptureState(
            maxTopLevelElements: 0, maxNodes: 0, maxDepth: 0);
        if (snapshot.ParentStackDepth > PietStateToken.MaxParentDepth
            || snapshot.StackDepth > PietStateToken.MaxStackElements)
        {
            return (null, StateTokenTooLargeReason);
        }
        var resume = context.CaptureResumeState();
        if (resume is null)
        {
            return (null,
                "The Piet++ stack contains itself, so no state token can be " +
                "issued for this state. Continue by re-executing from " +
                "the source with a larger step count instead.");
        }
        var stateToken = PietStateToken.Encode(
            source,
            pietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet,
            includeStateSource, resume, inputConsumed, inputClosed,
            width, height,
            out var unavailableReason, cancellationToken);
        return (stateToken, unavailableReason);
    }

    const string StateTokenTooLargeReason =
        "The interpreter state is too large to issue as a state token. " +
        "Continue by re-executing from the source with a larger " +
        "step count, or retry with a hash-only token " +
        "(includeStateSource: false in the MCP tools) if the " +
        "source is large.";

    // Appends output for piet_step. Unlike piet_run, which keeps the
    // fitting prefix of the output that hit the limit, piet_step rolls
    // the incomplete step's output back entirely so outputText only
    // ever contains output of completed steps.
    static bool TryAppendStepOutput(
        StringBuilder output, string text, long? maxOutputBytes, ref long outputBytes)
    {
        var length = output.Length;
        var bytes = outputBytes;
        if (TryAppend(output, text, maxOutputBytes, ref outputBytes))
            return true;
        output.Length = length;
        outputBytes = bytes;
        return false;
    }

    static readonly string[] DirectionPointerNames = ["right", "down", "left", "up"];

    // Standard Piet color names by PietColor value.
    static readonly string[] StandardColorNames =
    [
        "black", "white",
        "light-red", "red", "dark-red",
        "light-yellow", "yellow", "dark-yellow",
        "light-green", "green", "dark-green",
        "light-cyan", "cyan", "dark-cyan",
        "light-blue", "blue", "dark-blue",
        "light-magenta", "magenta", "dark-magenta",
    ];

    static string ColorName(PietColor color, bool pietPlusPlus)
    {
        if (!pietPlusPlus)
            return StandardColorNames[(byte)color];
        var value = (byte)color;
        if (value == 0)
            return "black";
        if (value == 63)
            return "white";
        return $"r{(value >> 4) & 3}g{(value >> 2) & 3}b{value & 3}";
    }

    static PietStepState BuildState(PietContext context, bool pietPlusPlus)
    {
        // Bounded capture: the limits are applied while converting,
        // so a huge or deeply nested stack is never copied in full
        // only to be truncated here.
        var snapshot = context.CaptureState(
            MaxStackElements, MaxStackNodes, MaxStackDepth);
        return new PietStepState(
            new PietStepPosition(snapshot.X, snapshot.Y),
            DirectionPointerNames[snapshot.DirectionPointer],
            snapshot.CodelChooser == 0 ? "left" : "right",
            ColorName(snapshot.BlockColor, pietPlusPlus),
            snapshot.BlockSize,
            snapshot.LastStep?.Command,
            snapshot.LastStep is null
                ? null
                : new PietStepLastStep(
                    snapshot.LastStep.Command,
                    ColorName(snapshot.LastStep.FromColor, pietPlusPlus),
                    ColorName(snapshot.LastStep.ToColor, pietPlusPlus),
                    snapshot.LastStep.BlockSize,
                    new PietStepPosition(snapshot.LastStep.FromX, snapshot.LastStep.FromY),
                    new PietStepPosition(snapshot.LastStep.ToX, snapshot.LastStep.ToY)),
            BuildStackJson(snapshot.Stack),
            snapshot.StackDepth,
            snapshot.ParentStackDepth,
            snapshot.StackTruncated);
    }

    // Builds the recursive stack JSON: integers as numbers, nested
    // stacks as arrays. The element/node limits are already applied
    // by the bounded CaptureState in BuildState; the nesting depth is
    // capped here as well (a nested stack at MaxStackDepth is written
    // as an empty array), so the JSON stays far below the default
    // reader/writer depth limit of 64 and neither parsing it here nor
    // serializing the result can throw JsonException on a deeply
    // nested Piet++ stack. Internal so tests can feed it a directly
    // constructed, deeply nested stack.
    internal static JsonElement BuildStackJson(IReadOnlyList<PietStackValue> stack)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            WriteStackArray(writer, stack, elementDepth: 1);
        using var document = JsonDocument.Parse(stream.ToArray());
        return document.RootElement.Clone();
    }

    static void WriteStackArray(
        Utf8JsonWriter writer, IReadOnlyList<PietStackValue> stack, int elementDepth)
    {
        writer.WriteStartArray();
        foreach (var value in stack)
        {
            if (!value.IsStack)
                writer.WriteNumberValue(value.IntValue);
            else if (elementDepth >= MaxStackDepth)
            {
                writer.WriteStartArray();
                writer.WriteEndArray();
            }
            else
                WriteStackArray(writer, value.Stack!, elementDepth + 1);
        }
        writer.WriteEndArray();
    }

    // Validates the expanded rectangle size (widest row x row count) before
    // parsing. Both parsers pad every row to the widest row, so a source
    // well under the character cap could otherwise expand to billions of
    // codels. Row splitting mirrors the parsers exactly: actual newlines are
    // ignored and rows end at embedded end-of-line marker characters
    // (uppercase color letters / '@' / '_' for ascii-piet, where the marker
    // is itself a codel; '|' / '@' for ascii-piet++, where it is not and
    // consecutive markers produce no empty rows). Unknown characters defer
    // to the parser's parse_error: it throws before padding, so deferring
    // cannot reintroduce the expansion.
    internal static bool HasAcceptableDimensions(
        string source, bool pietPlusPlus, int maxCodels)
    {
        long width = 0;
        long height = 0;
        long current = 0;
        foreach (var ch in source)
        {
            if (ch is '\r' or '\n')
                continue;
            if (pietPlusPlus)
            {
                if (ch is '|' or '@')
                {
                    if (current > 0)
                    {
                        height++;
                        width = Math.Max(width, current);
                        current = 0;
                    }
                    continue;
                }
                if (!IsAsciiPietPlusPlusCodel(ch))
                    return true;
                current++;
            }
            else
            {
                if (!IsAsciiPietCodel(ch, out var isEndOfLine))
                    return true;
                if (current == 0)
                    height++;
                current++;
                width = Math.Max(width, current);
                if (isEndOfLine)
                    current = 0;
            }
        }
        if (pietPlusPlus && current > 0)
        {
            height++;
            width = Math.Max(width, current);
        }
        return width * height <= maxCodels;
    }

    static bool IsAsciiPietCodel(char ch, out bool isEndOfLine)
    {
        // Mirrors AsciiPietParser's character table.
        isEndOfLine = ch is '@' or '_' or >= 'A' and <= 'F' or >= 'I' and <= 'N' or >= 'Q' and <= 'V';
        return isEndOfLine
            || ch is ' ' or '?' or >= 'a' and <= 'f' or >= 'i' and <= 'n' or >= 'q' and <= 'v';
    }

    static bool IsAsciiPietPlusPlusCodel(char ch)
        // Mirrors AsciiPietPlusPlusParser's character table.
        => ch is ' ' or '~' or >= '0' and <= '9' or >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    // Consumes one line from the input and parses it as an integer, matching the
    // console interpreter's ReadLine + int.TryParse behavior. Returns false at
    // end of input or when the line does not parse; nothing is pushed then.
    static bool TryReadInputInt(string input, ref int inputIndex, out int value)
    {
        value = 0;
        if (inputIndex >= input.Length)
            return false;
        var lineEnd = input.IndexOf('\n', inputIndex);
        var line = lineEnd < 0
            ? input[inputIndex..]
            : input[inputIndex..lineEnd];
        inputIndex = lineEnd < 0 ? input.Length : lineEnd + 1;
        return int.TryParse(line.TrimEnd('\r'), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    // Appends as much of text as fits within the UTF-8 byte limit. Returns
    // false when text did not fit entirely (output limit reached).
    static bool TryAppend(StringBuilder output, string text, long? maxOutputBytes, ref long outputBytes)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            var runeBytes = rune.Utf8SequenceLength;
            if (maxOutputBytes is { } limit
                && outputBytes + runeBytes > limit)
                return false;
            output.Append(rune.ToString());
            outputBytes += runeBytes;
        }
        return true;
    }

}

/// <summary>
/// A timeout budget linked with the caller's cancellation token:
/// <see cref="Token"/> cancels on either, <see cref="TimeoutToken"/>
/// only on the timeout, so hosts can tell a timeout apart from
/// caller cancellation. A null timeout (the CLI default) never
/// times out; tests may inject a pre-cancelled timeout token
/// instead of racing a short budget.
/// </summary>
readonly struct PietTimeoutScope : IDisposable
{
    readonly CancellationTokenSource? timeoutSource;
    readonly CancellationTokenSource linkedSource;

    PietTimeoutScope(
        CancellationTokenSource? timeoutSource,
        CancellationTokenSource linkedSource,
        CancellationToken timeoutToken)
    {
        this.timeoutSource = timeoutSource;
        this.linkedSource = linkedSource;
        TimeoutToken = timeoutToken;
    }

    internal CancellationToken TimeoutToken { get; }

    internal CancellationToken Token => linkedSource.Token;

    internal static PietTimeoutScope Start(
        int? timeoutMs,
        CancellationToken? timeoutTokenOverride,
        CancellationToken cancellationToken)
    {
        var timeoutSource = timeoutTokenOverride is null
            && timeoutMs is not null
            ? new CancellationTokenSource(timeoutMs.Value)
            : null;
        var timeoutToken = timeoutTokenOverride
            ?? timeoutSource?.Token
            ?? CancellationToken.None;
        var linkedSource = CancellationTokenSource
            .CreateLinkedTokenSource(cancellationToken, timeoutToken);
        return new PietTimeoutScope(
            timeoutSource, linkedSource, timeoutToken);
    }

    public void Dispose()
    {
        linkedSource.Dispose();
        timeoutSource?.Dispose();
    }
}
