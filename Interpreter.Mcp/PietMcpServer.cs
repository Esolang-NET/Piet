using Esolang.Piet.Interpreter.Step;
using Esolang.Piet.Parser;
using Esolang.Piet.Processor;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Esolang.Piet.Interpreter.Mcp;

/// <summary>
/// Source-generated JSON metadata for the MCP tool surface (Native AOT safe).
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PietRunResult))]
[JsonSerializable(typeof(PietStepResult))]
[JsonSerializable(typeof(PietStepState))]
[JsonSerializable(typeof(PietStepPosition))]
[JsonSerializable(typeof(PietStepLastStep))]
[JsonSerializable(typeof(PietStepWaitingForInput))]
[JsonSerializable(typeof(PietStateResult))]
[JsonSerializable(typeof(PietParseResult))]
[JsonSerializable(typeof(PietParseColorEntry))]
[JsonSerializable(typeof(PietParseColorEntry[]))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(int?))]
[JsonSerializable(typeof(long?))]
[JsonSerializable(typeof(bool?))]
sealed partial class PietMcpJsonContext : JsonSerializerContext;

/// <summary>
/// MCP tools exposed by <c>dotnet-piet-mcp</c>.
/// </summary>
[McpServerToolType]
public static class PietMcpTools
{
    /// <summary>Default maximum number of executed steps.</summary>
    public const long DefaultMaxSteps = 10_000_000;
    /// <summary>Server-side cap for the maximum number of executed steps.</summary>
    public const long MaxStepsCap = 100_000_000;
    /// <summary>Default execution timeout in milliseconds.</summary>
    public const int DefaultTimeoutMs = 5_000;
    /// <summary>Server-side cap for the execution timeout in milliseconds.</summary>
    public const int TimeoutMsCap = 30_000;
    /// <summary>Default maximum number of output bytes returned.</summary>
    public const int DefaultMaxOutputBytes = 65_536;
    /// <summary>Server-side cap for the maximum number of output bytes returned.</summary>
    public const int MaxOutputBytesCap = 1_048_576;
    /// <summary>Maximum accepted source length in characters.</summary>
    public const int MaxSourceLength = 1_000_000;
    /// <summary>
    /// Maximum accepted expanded program size in codels (width x height after
    /// the parser pads every row to the widest row). Aligned with
    /// <see cref="MaxSourceLength"/>: without it, a short source with one long
    /// row and many short rows would expand to a far larger rectangle than
    /// the source length suggests.
    /// </summary>
    public const int MaxCodels = 1_000_000;
    /// <summary>Maximum accepted input length in characters.</summary>
    public const int MaxInputLength = 65_536;
    /// <summary>Default total step count for <c>piet_step</c>.</summary>
    public const long DefaultSteps = PietStepEngine.DefaultSteps;
    /// <summary>Default step increment when resuming from a state token.</summary>
    public const long DefaultAdvanceSteps = PietStepEngine.DefaultAdvanceSteps;
    /// <summary>Maximum accepted state token length in characters.</summary>
    public const int MaxStateTokenLength = PietStateToken.MaxTokenLength;
    /// <summary>
    /// Maximum number of top-level stack elements included in a
    /// <c>piet_step</c> state (the top of the stack is kept).
    /// </summary>
    public const int MaxStackElements = PietStepEngine.MaxStackElements;
    /// <summary>
    /// Maximum number of stack JSON nodes (numbers and nested arrays)
    /// included in a <c>piet_step</c> state.
    /// </summary>
    public const int MaxStackNodes = PietStepEngine.MaxStackNodes;
    /// <summary>
    /// Maximum nesting depth of stack values included in a
    /// <c>piet_step</c> state (top-level values are depth 1); a nested
    /// stack at the limit appears as an empty array. This keeps the
    /// stack JSON far below the default JSON reader/writer depth
    /// limit of 64, so a deeply nested Piet++ stack cannot make
    /// building or serializing the result throw.
    /// </summary>
    public const int MaxStackDepth = PietStepEngine.MaxStackDepth;

    /// <summary>Format name for ascii-piet text source (standard Piet).</summary>
    public const string AsciiPietFormat = "ascii-piet";
    /// <summary>Format name for ascii-piet++ text source (Piet++ language).</summary>
    public const string AsciiPietPlusPlusFormat = "ascii-piet++";

    /// <summary>
    /// Runs a Piet program and returns its output. Without
    /// <paramref name="state"/> it runs from the start; with
    /// <paramref name="state"/> (a <c>stateToken</c> from a previous
    /// <c>piet_run</c> or <c>piet_step</c> call) it resumes from that
    /// state for up to <paramref name="maxSteps"/> more steps. A
    /// stop that can be continued (<c>step_limit</c>,
    /// <c>timeout</c>, <c>runtime_error</c>) carries a fresh
    /// <c>stateToken</c> when one can be issued.
    /// </summary>
    /// <param name="source">Piet source code as ascii-piet (default) or ascii-piet++ text, one character per codel. May be omitted when resuming from a token that embeds the source.</param>
    /// <param name="format">"ascii-piet" (default, standard Piet) or "ascii-piet++" (Piet++ language). When resuming, may be omitted to take the format from the token.</param>
    /// <param name="input">Optional input text: in full from the start, or only the appended part beyond the token's consumed count when resuming. Character input consumes one character; number input consumes one line and parses it as an integer. The input is always declared complete for this call: reads past the end push nothing. A token issued by this call stores that declaration once the supplied input was fully consumed, so it cannot take appended input later; while unconsumed input remains it stays open so the remainder can be re-supplied when resuming.</param>
    /// <param name="timeoutMs">Execution timeout in milliseconds (default 5000, capped at 30000).</param>
    /// <param name="maxOutputBytes">Maximum output bytes returned, counted as UTF-8 bytes (default 65536, capped at 1048576).</param>
    /// <param name="maxSteps">Maximum executed steps in this call (default 10000000, capped at 100000000): from the start, or the additional budget when resuming. The result's steps count is cumulative either way.</param>
    /// <param name="state">State token from a previous <c>piet_run</c> or <c>piet_step</c> result to resume from.</param>
    /// <param name="includeStateSource">Whether the issued state token embeds the source (default true, inheriting the incoming token's form when resuming); false embeds only a source hash, so resuming then requires passing the source again.</param>
    /// <param name="cancellationToken">Cancellation token supplied by the MCP host.</param>
    /// <returns>The structured run result.</returns>
    [McpServerTool(
        Name = "piet_run",
        Title = "Run Piet",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(PietRunResult))]
    [Description("Run a Piet program from ascii-piet text source (or ascii-piet++ text for the Piet++ language, via the format parameter) and return its output, " +
        "or resume incrementally from a previous result's stateToken by passing it as state (source and format may then be omitted; a hash-only token requires the same source again, and a source or format that does not match the token is invalid_request). " +
        "Source is text, one character per codel (convert an image first with piet_parse), and a token's embedded source is that ascii-piet/ascii-piet++ text as supplied plus the program dimensions. " +
        "Input is supplied up front (when resuming, only the appended part beyond the cumulative inputConsumed, re-supplying any unconsumed remainder): " +
        "character input consumes one character from input, number input consumes one line and parses it as an integer; " +
        "reads past the end (or an unparsable number line) push nothing. " +
        "The input is always declared complete in piet_run (reads past the end push nothing): a token issued here stores inputClosed once the supplied input was fully consumed and then cannot take appended input, " +
        "while a token stopped with input still unconsumed stays open so the remainder beyond inputConsumed can be re-supplied when resuming. " +
        "Resuming a token that was already issued with inputClosed rejects appended input; use piet_step to keep the input open across a waiting_input stop. " +
        "Character output is appended as-is and number output as decimal digits followed by a newline. " +
        "Character I/O is BMP-only: characters outside the Basic Multilingual Plane do not round-trip. " +
        "Execution is bounded by maxSteps (this call's step budget: from the start, or additional steps when resuming), timeoutMs, and maxOutputBytes (server-side caps apply). " +
        "outputText is the full output from the start, or only this call's increment when resuming; steps and inputConsumed are cumulative in both forms. " +
        "A step_limit, timeout, or runtime_error stop carries a fresh opaque stateToken to continue from that point (unless issuance was given up, when stateTokenUnavailableReason says why); " +
        "completed results carry no token, and output_limit results carry none either because outputText already contains a prefix of the incomplete step's output (use piet_step for a resumable output_limit stop, or re-run with a larger maxOutputBytes). " +
        "By default the token embeds the source and format, so resuming needs neither; with includeStateSource false it embeds only a source hash. " +
        "One step is one successful move to the next color block, including white slides; blocked move attempts do not count. " +
        "There is no interactive I/O or session state. Check the status field of the result for the outcome.")]
    public static async Task<PietRunResult> RunAsync(
        [Description("Piet source code as text, one character per codel, in the format selected by the format parameter. At most 1000000 characters, and the expanded width x height rectangle at most 1000000 codels. Required unless resuming from a state token that embeds the source; when resuming, a passed source must match the token.")] string? source = null,
        [Description("Source format: \"ascii-piet\" (default, standard Piet) or \"ascii-piet++\" (Piet++ language). When resuming from a state token, omit it to take the format from the token; a passed format must match the token.")] string? format = null,
        [Description("Optional input text (at most 65536 characters). From the start pass the whole input; when resuming from a state token pass only the appended input beyond the previous inputConsumed, re-supplying any unconsumed remainder such as a partial number line. Appending input to a token issued with inputClosed is invalid_request, and input supplied to piet_run is always declared complete for that call (a token it issues stores inputClosed once the supplied input was fully consumed, and stays open while unconsumed input remains so the remainder can be re-supplied). Character input consumes one character (BMP only; non-BMP characters do not round-trip); number input consumes one line and parses it as an integer. Reads past the end push nothing.")] string? input = null,
        [Description("Execution timeout in milliseconds, including source parsing and state token decoding. Default 5000, capped at 30000.")] int? timeoutMs = null,
        [Description("Maximum output bytes returned, counted as UTF-8 bytes. Default 65536, capped at 1048576.")] int? maxOutputBytes = null,
        [Description("Maximum executed steps in this call: from the start, or additional steps beyond the resumed token's cumulative steps when resuming. One step is one successful move to the next color block, including white slides. Default 10000000, capped at 100000000. The result's steps field is cumulative.")] long? maxSteps = null,
        [Description("State token from a previous piet_run or piet_step result's stateToken field (at most 1000000 characters). When set, execution resumes incrementally from that state for up to maxSteps more steps instead of running from the start, and outputText contains only this call's output increment.")] string? state = null,
        [Description("Whether the stateToken issued by this call embeds the source, so resuming needs neither source nor format. When false, the token embeds only a hash of the source and format, making it smaller for large sources, and resuming requires passing the same source again. Default: true from the start, and the incoming token's form when resuming.")] bool? includeStateSource = null,
        CancellationToken cancellationToken = default)
    {
        if (source is not null && source.Length > MaxSourceLength)
            return PietStepEngine.InvalidRun($"source must be at most {MaxSourceLength} characters.");
        if (input is not null && input.Length > MaxInputLength)
            return PietStepEngine.InvalidRun($"input must be at most {MaxInputLength} characters.");
        if (maxSteps is <= 0 || timeoutMs is <= 0 || maxOutputBytes is <= 0)
            return PietStepEngine.InvalidRun("maxSteps, timeoutMs, and maxOutputBytes must be positive when specified.");
        if (!TryNormalizeFormat(format, out var formatPietPlusPlus))
            return PietStepEngine.InvalidRun(
                $"format must be \"{AsciiPietFormat}\" or \"{AsciiPietPlusPlusFormat}\".");
        if (state is null && source is null)
            return PietStepEngine.InvalidRun("source is required.");

        var effectiveMaxSteps = Math.Min(maxSteps ?? DefaultMaxSteps, MaxStepsCap);
        var effectiveTimeoutMs = Math.Min(timeoutMs ?? DefaultTimeoutMs, TimeoutMsCap);
        var effectiveMaxOutputBytes = Math.Min(maxOutputBytes ?? DefaultMaxOutputBytes, MaxOutputBytesCap);

        // The processor loop never yields for non-I/O instructions, so run it on a
        // worker thread to keep the MCP transport responsive to cancellation.
        // Token decoding and source resolution happen inside the core
        // so they count against the timeout budget.
        return await Task.Run(
            () => PietStepEngine.RunCore(
                source, formatPietPlusPlus, input ?? string.Empty,
                effectiveMaxSteps, effectiveTimeoutMs,
                effectiveMaxOutputBytes, state, includeStateSource,
                MaxCodels, cancellationToken),
            CancellationToken.None).ConfigureAwait(false);
    }


    /// <summary>
    /// Executes a Piet program up to a step count and returns the
    /// interpreter state at that point. Without
    /// <paramref name="state"/> this re-executes statelessly from the
    /// start up to a total step count; with <paramref name="state"/>
    /// (a <c>stateToken</c> from a previous call) it resumes
    /// incrementally from that state. Either way the result carries a
    /// fresh <c>stateToken</c> for the stop point when one can be
    /// issued.
    /// </summary>
    /// <param name="source">Piet source code as ascii-piet (default) or ascii-piet++ text, one character per codel. May be omitted when resuming from a token that embeds the source.</param>
    /// <param name="format">"ascii-piet" (default, standard Piet) or "ascii-piet++" (Piet++ language). When resuming, may be omitted to take the format from the token.</param>
    /// <param name="input">Optional input text: in full for re-execution, or only the appended part beyond the token's consumed count when resuming.</param>
    /// <param name="steps">Total step count to reach from the start (default 1000, capped at 100000000; 0 observes the initial state). Mutually exclusive with <paramref name="state"/>.</param>
    /// <param name="inputClosed">Whether the input is complete; when true, reads past the end push nothing instead of waiting. The declaration is stored in the issued state token once the supplied input was fully consumed, so resuming then keeps the input closed and cannot append more input; while unconsumed input remains, the token stays open so the remainder can be re-supplied when resuming.</param>
    /// <param name="timeoutMs">Execution timeout in milliseconds (default 5000, capped at 30000).</param>
    /// <param name="maxOutputBytes">Maximum output bytes returned, counted as UTF-8 bytes (default 65536, capped at 1048576).</param>
    /// <param name="state">State token from a previous <c>piet_step</c> or <c>piet_run</c> result to resume from.</param>
    /// <param name="advanceSteps">Step increment to execute when resuming (default 1000, capped at 100000000; 0 observes the resumed state).</param>
    /// <param name="includeStateSource">Whether the issued state token embeds the source (default true, inheriting the incoming token's form when resuming); false embeds only a source hash, so resuming then requires passing the source again.</param>
    /// <param name="cancellationToken">Cancellation token supplied by the MCP host.</param>
    /// <returns>The structured step result.</returns>
    [McpServerTool(
        Name = "piet_step",
        Title = "Step Piet",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(PietStepResult))]
    [Description("Execute a Piet program up to a step count and return the interpreter state " +
        "(position, direction pointer, codel chooser, current block color and size, last completed step, and stack) " +
        "at that point, for debugging. Source is ascii-piet text, or ascii-piet++ text for the Piet++ language via the format parameter. " +
        "Two ways to advance: re-execution (no state argument) runs statelessly from the beginning up to the steps total, " +
        "so increase steps to advance, decrease it to go back, and pass the full input text each time; " +
        "resuming (state argument set to a previous result's stateToken) continues incrementally from that exact state " +
        "for advanceSteps more steps without re-executing, passing only the appended input beyond inputConsumed. " +
        "steps and state are mutually exclusive. " +
        "Every result that stops at a resumable state (paused, waiting_input, timeout, output_limit, runtime_error) " +
        "carries a fresh opaque stateToken for that stop point, unless issuance was given up, in which case " +
        "stateTokenUnavailableReason says why (for example a Piet++ stack that contains itself); completed results carry no token. " +
        "By default the token embeds the ascii-piet/ascii-piet++ source text as supplied and the program dimensions, so resuming needs neither source nor format; " +
        "with includeStateSource false the token embeds only a source hash and resuming requires the same source (and format) again. " +
        "If source or format is also passed when resuming, it must match the token. " +
        "The inputClosed declaration is stored in the token once the supplied input was fully consumed: resuming then keeps it closed without repeating inputClosed and appending more input is invalid_request. " +
        "While supplied input is still unconsumed at the stop point, the token stays open so the remainder beyond inputConsumed can be re-supplied when resuming (declare inputClosed again there to close it). " +
        "Passing inputClosed false when resuming a closed token does not reopen it. " +
        "If the program needs more input than supplied, status is waiting_input unless inputClosed is true, " +
        "in which case reads past the end push nothing as in piet_run; a number input whose line is not yet " +
        "newline-terminated also waits unless inputClosed declares it the final line. " +
        "Unconsumed input (including a partial number line) is not retained by the server or the token: " +
        "when resuming, re-supply it as part of the appended input. " +
        "Output is the full output from the start for re-execution, and only this call's increment when resuming. " +
        "steps and inputConsumed are cumulative in both forms. " +
        "Character I/O is BMP-only: characters outside the Basic Multilingual Plane do not round-trip. " +
        "The state stack is truncated to the top 256 elements, 1024 nodes, and 32 nesting levels, with stackTruncated reporting whether anything was omitted. " +
        "One step is one successful move to the next color block, including white slides; blocked move attempts do not count. " +
        "Execution is bounded by steps or advanceSteps, timeoutMs, and maxOutputBytes (server-side caps apply). " +
        "Check the status field of the result for the outcome.")]
    public static async Task<PietStepResult> StepAsync(
        [Description("Piet source code as text, one character per codel, in the format selected by the format parameter. At most 1000000 characters, and the expanded width x height rectangle at most 1000000 codels. Required unless resuming from a state token that embeds the source; when resuming, a passed source must match the token.")] string? source = null,
        [Description("Source format: \"ascii-piet\" (default, standard Piet) or \"ascii-piet++\" (Piet++ language). When resuming from a state token, omit it to take the format from the token; a passed format must match the token.")] string? format = null,
        [Description("Optional input text (at most 65536 characters). For re-execution pass the whole input on every call; when resuming from a state token pass only the appended input beyond the previous inputConsumed, re-supplying any unconsumed remainder such as a partial number line. Appending input to a token issued with inputClosed is invalid_request. Character input consumes one character (BMP only; non-BMP characters do not round-trip); number input consumes one newline-terminated line and parses it as an integer.")] string? input = null,
        [Description("Total step count to reach from the start (re-execution form). One step is one successful move to the next color block, including white slides. Default 1000, capped at 100000000. Zero observes the initial state. Mutually exclusive with state.")] long? steps = null,
        [Description("Declare the input complete. When true, reads past the end push nothing and an unterminated final number line is read as-is; when false or omitted, exhausting the input stops with status waiting_input. The declaration is stored in the issued stateToken once the supplied input was fully consumed, so resuming then keeps the input closed without repeating it and cannot append more input; while unconsumed input remains, the token stays open so the remainder can be re-supplied when resuming. Passing false when resuming a closed token does not reopen it.")] bool? inputClosed = null,
        [Description("Execution timeout in milliseconds, including source parsing and state token decoding. Default 5000, capped at 30000.")] int? timeoutMs = null,
        [Description("Maximum output bytes returned, counted as UTF-8 bytes. Default 65536, capped at 1048576.")] int? maxOutputBytes = null,
        [Description("State token from a previous piet_step or piet_run result's stateToken field (at most 1000000 characters). When set, execution resumes incrementally from that state for advanceSteps steps instead of re-executing from the start, and outputText contains only this call's output increment. Mutually exclusive with steps.")] string? state = null,
        [Description("Step increment to execute when resuming from a state token. One step is one successful move to the next color block, including white slides. Default 1000, capped at 100000000. Zero observes the resumed state without executing. Only valid together with state.")] long? advanceSteps = null,
        [Description("Whether the stateToken issued by this call embeds the source, so resuming needs neither source nor format. When false, the token embeds only a hash of the source and format, making it smaller for large sources, and resuming requires passing the same source again. Default: true for re-execution, and the incoming token's form when resuming.")] bool? includeStateSource = null,
        CancellationToken cancellationToken = default)
    {
        // Shallow validation that does not need the token decoded;
        // requestedSteps here is the clamped steps/advanceSteps value
        // alone, as documented for early invalid_request results.
        var shallowRequested = steps is not null || state is null
            ? Math.Clamp(steps ?? DefaultSteps, 0, MaxStepsCap)
            : Math.Clamp(advanceSteps ?? DefaultAdvanceSteps, 0, MaxStepsCap);
        if (state is not null && steps is not null)
            return PietStepEngine.InvalidStep(
                "steps and state are mutually exclusive: pass steps to re-execute from the start, or state with advanceSteps to resume.",
                shallowRequested);
        if (state is null && advanceSteps is not null)
            return PietStepEngine.InvalidStep(
                "advanceSteps is only valid together with state.",
                shallowRequested);
        if (steps is < 0 || advanceSteps is < 0
            || timeoutMs is <= 0 || maxOutputBytes is <= 0)
            return PietStepEngine.InvalidStep(
                "steps and advanceSteps must not be negative, and timeoutMs and maxOutputBytes must be positive when specified.",
                shallowRequested);
        if (source is not null && source.Length > MaxSourceLength)
            return PietStepEngine.InvalidStep(
                $"source must be at most {MaxSourceLength} characters.",
                shallowRequested);
        if (input is not null && input.Length > MaxInputLength)
            return PietStepEngine.InvalidStep(
                $"input must be at most {MaxInputLength} characters.",
                shallowRequested);
        if (state is not null && state.Length > MaxStateTokenLength)
            return PietStepEngine.InvalidStep(
                $"state exceeds the maximum length of {MaxStateTokenLength} characters.",
                shallowRequested);
        if (!TryNormalizeFormat(format, out var formatPietPlusPlus))
            return PietStepEngine.InvalidStep(
                $"format must be \"{AsciiPietFormat}\" or \"{AsciiPietPlusPlusFormat}\".",
                shallowRequested);
        if (state is null && source is null)
            return PietStepEngine.InvalidStep("source is required.", shallowRequested);

        var effectiveTimeoutMs = Math.Min(timeoutMs ?? DefaultTimeoutMs, TimeoutMsCap);
        var effectiveMaxOutputBytes = Math.Min(maxOutputBytes ?? DefaultMaxOutputBytes, MaxOutputBytesCap);

        // As in RunAsync, keep the transport responsive to cancellation.
        // Token decoding and source resolution happen inside the core
        // so they count against the timeout budget.
        return await Task.Run(
            () => PietStepEngine.StepCore(
                source, formatPietPlusPlus, input ?? string.Empty,
                steps, advanceSteps, state, includeStateSource,
                inputClosed ?? false, effectiveTimeoutMs,
                effectiveMaxOutputBytes, MaxStepsCap, MaxCodels,
                cancellationToken),
            CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// Decodes a state token and returns its contents as JSON,
    /// without executing anything. The result's <c>state</c> field is
    /// the compact short-key envelope the <c>dotnet-piet state</c>
    /// command writes: the embedded source or its hash, the format,
    /// the program dimensions, cumulative steps and input count,
    /// whether the input was declared complete, and the full
    /// interpreter state (position, direction pointer, codel
    /// chooser, and stack, including Piet++ parent stacks). There
    /// is no MCP reverse tool; turning a form with an embedded
    /// source back into a token is CLI-only
    /// (<c>dotnet-piet state --from-json</c>).
    /// </summary>
    /// <param name="state">State token from a previous <c>piet_run</c> or <c>piet_step</c> result to inspect.</param>
    /// <param name="timeoutMs">Inspection timeout in milliseconds, including state token decoding (default 5000, capped at 30000).</param>
    /// <param name="cancellationToken">Cancellation token supplied by the MCP host.</param>
    /// <returns>The structured inspection result.</returns>
    [McpServerTool(
        Name = "piet_state",
        Title = "Inspect Piet State Token",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(PietStateResult))]
    [Description("Decode a state token (a previous piet_run or piet_step result's stateToken) and return its full contents as JSON in the result's state field, without executing anything: use it to see what a token carries before resuming it, or to record a stop point. " +
        "The state object is a compact short-key envelope shared with the other Esolang-NET languages (the dotnet-piet state command writes the same object): " +
        "v is the format version (1), lg the language tag (2 = Piet), sr the embedded ascii-piet/ascii-piet++ source text or sh the source hash as lowercase hex for a hash-only token, " +
        "sy is \"ascii-piet++\" for the Piet++ language and absent for standard Piet (the \"ascii-piet\" default, the same spelling as the format argument of piet_run/piet_step; Piet has no custom-alphabet option, so the envelope's cu key never appears), " +
        "wd/ht the program dimensions in codels, st the cumulative completed steps, ic the cumulative input characters consumed, cl whether the input was declared complete, and x the Piet-specific state. " +
        "Null, false, and zero values are omitted throughout, so an absent key reads as its default. " +
        "Inside x: p is the position [x, y] (absent [0, 0]), dp the direction pointer 0-3 (absent 0 = right), cc the codel chooser 0-1 (absent 0 = left), " +
        "and the stack in full (not truncated as in piet_step): s is the standard Piet stack as an integer array, bottom element first, absent when empty; " +
        "Piet++ instead uses the graph form mirroring the token payload: n is the stack-node table in first-reach order from the parent stacks (outermost first) and then the current stack, each node its elements bottom first with integers as numbers and nested stacks as one-element arrays [id] referencing that node's index in n (so a shared stack keeps one id and sharing is preserved exactly), c the current stack's node id (absent 0), and pa the parent stacks' node ids outermost first (absent when none); n/c/pa are all absent for a single empty current stack with no parents. " +
        "Steps appear only as the envelope's st, never repeated inside x. " +
        "There is no MCP tool for the reverse direction: turning a form with an embedded source back into a token is CLI-only (dotnet-piet state --from-json); resume here with piet_run/piet_step passing the token as state. " +
        "A malformed, wrong-language, wrong-version, or over-limit token is invalid_request with the decoder's message; inspection is bounded by timeoutMs. " +
        "Check the status field of the result for the outcome (completed, invalid_request, timeout).")]
    public static async Task<PietStateResult> StateAsync(
        [Description("State token from a previous piet_run or piet_step result's stateToken field (at most 1000000 characters) to decode and inspect. Required.")] string? state = null,
        [Description("Inspection timeout in milliseconds, including state token decoding. Default 5000, capped at 30000.")] int? timeoutMs = null,
        CancellationToken cancellationToken = default)
    {
        if (state is null)
            return PietStateTokenJson.Invalid("state is required.");
        if (state.Length > MaxStateTokenLength)
            return PietStateTokenJson.Invalid(
                $"state exceeds the maximum length of {MaxStateTokenLength} characters.");
        if (timeoutMs is <= 0)
            return PietStateTokenJson.Invalid(
                "timeoutMs must be positive when specified.");

        var effectiveTimeoutMs = Math.Min(
            timeoutMs ?? DefaultTimeoutMs, TimeoutMsCap);

        // As in RunAsync, keep the transport responsive to
        // cancellation while a long token decodes.
        return await Task.Run(
            () => PietStateTokenJson.ConvertTokenTimed(
                state, effectiveTimeoutMs, cancellationToken),
            CancellationToken.None).ConfigureAwait(false);
    }

    // Test entry point with a pre-cancelled timeout token instead
    // of racing a short budget, mirroring the step/run cores.
    internal static PietStateResult StateCore(
        string state,
        int timeoutMs,
        CancellationToken cancellationToken,
        CancellationToken? timeoutTokenOverride = null)
        => PietStateTokenJson.ConvertTokenTimed(
            state, timeoutMs, cancellationToken, timeoutTokenOverride);

    // Normalizes the format argument: null when omitted (or empty),
    // otherwise whether it selects Piet++. False when the value is
    // neither known format name.
    internal static bool TryNormalizeFormat(string? format, out bool? pietPlusPlus)
    {
        var normalizedFormat = format?.Trim().ToLowerInvariant();
        if (normalizedFormat is null or "")
            pietPlusPlus = null;
        else if (normalizedFormat is AsciiPietFormat)
            pietPlusPlus = false;
        else if (normalizedFormat is AsciiPietPlusPlusFormat)
            pietPlusPlus = true;
        else
        {
            pietPlusPlus = null;
            return false;
        }
        return true;
    }

    // The execution core lives in the shared Interpreter.Step
    // project (PietStepEngine), which the dotnet-piet CLI also uses;
    // these wrappers keep the MCP-capped entry points the tests
    // exercise directly (a pre-cancelled timeout token instead of
    // racing a short budget, the stack/token issuance helpers).
    internal static Task<PietRunResult> RunCore(
        string? source,
        bool? formatPietPlusPlus,
        string input,
        long maxSteps,
        int timeoutMs,
        int maxOutputBytes,
        string? state,
        bool? includeStateSource,
        CancellationToken cancellationToken,
        CancellationToken? timeoutTokenOverride = null)
        => PietStepEngine.RunCore(
            source, formatPietPlusPlus, input, maxSteps, timeoutMs,
            maxOutputBytes, state, includeStateSource, MaxCodels,
            cancellationToken, timeoutTokenOverride);

    internal static Task<PietStepResult> StepCore(
        string? source,
        bool? formatPietPlusPlus,
        string input,
        long? steps,
        long? advanceSteps,
        string? state,
        bool? includeStateSource,
        bool inputClosed,
        int timeoutMs,
        int maxOutputBytes,
        CancellationToken cancellationToken,
        CancellationToken? timeoutTokenOverride = null)
        => PietStepEngine.StepCore(
            source, formatPietPlusPlus, input, steps, advanceSteps,
            state, includeStateSource, inputClosed, timeoutMs,
            maxOutputBytes, MaxStepsCap, MaxCodels,
            cancellationToken, timeoutTokenOverride);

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
        => PietStepEngine.IssueStateToken(
            context, state, source, pietPlusPlus, includeStateSource,
            inputConsumed, inputClosed, width, height,
            cancellationToken);

    internal static JsonElement BuildStackJson(
        IReadOnlyList<PietStackValue> stack)
        => PietStepEngine.BuildStackJson(stack);

    internal static bool HasAcceptableDimensions(
        string source, bool pietPlusPlus)
        => PietStepEngine.HasAcceptableDimensions(
            source, pietPlusPlus, MaxCodels);

    internal static (PietProgram? Program, string? Status, string? Error) TryParseProgram(
        string source,
        bool pietPlusPlus,
        CancellationToken token,
        CancellationToken timeoutToken,
        CancellationToken cancellationToken,
        int timeoutMs)
        => PietStepEngine.TryParseProgram(
            source, pietPlusPlus, token, timeoutToken,
            cancellationToken, timeoutMs);
}

/// <summary>
/// Hosts the Piet MCP server over stdio.
/// </summary>
public static class PietMcpServer
{
    /// <summary>
    /// Runs the MCP server on stdin/stdout until the client disconnects or
    /// <paramref name="cancellationToken"/> is cancelled. Nothing is written to
    /// stdout except MCP protocol messages.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Process exit code.</returns>
    // Stdio entry point: binds the server to this process's stdin/stdout,
    // so it cannot run in-process without hijacking the test runner's
    // stdio. The server loop itself is covered through the internal
    // RunAsync(ITransport, ...) overload over pipe transports.
    [ExcludeFromCodeCoverage]
    public static async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        var options = CreateOptions();
        var transport = new StdioServerTransport(options, loggerFactory: null);
        return await RunAsync(transport, options, cancellationToken).ConfigureAwait(false);
    }

    internal static McpServerOptions CreateOptions()
    {
        var serializerOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = JsonTypeInfoResolver.Combine(
                PietMcpJsonContext.Default,
                McpJsonUtilities.DefaultOptions.TypeInfoResolver!),
        };

        return new McpServerOptions
        {
            ServerInfo = new Implementation
            {
                Name = "dotnet-piet-mcp",
                Title = "Piet (Esolang-NET)",
                Version = ServerVersion,
            },
            ServerInstructions =
                "Use piet_run to execute Piet programs from ascii-piet text source " +
                "(or ascii-piet++ text for Piet++) and verify their output: either from " +
                "the start, or resuming incrementally from a previous result's " +
                "stateToken by passing it as state (maxSteps is then this call's " +
                "additional step budget, outputText only this call's increment, and " +
                "steps/inputConsumed stay cumulative; input given to piet_run is " +
                "always declared complete for that call). " +
                "Use piet_step to execute up to a step count and inspect the " +
                "interpreter state (position, dp/cc, current block, last step, stack) " +
                "when debugging: either re-execute statelessly from the start up to a " +
                "steps total (passing the full input each time), or resume incrementally " +
                "from a previous result's stateToken by passing it as state with " +
                "advanceSteps (passing only appended input). " +
                "A state token stores the ascii-piet/ascii-piet++ source text " +
                "and program dimensions (or only a source hash) and the inputClosed declaration; " +
                "once that declaration is stored (the supplied input was fully consumed), " +
                "appending more input to that token is rejected. " +
                "State tokens are shared with the dotnet-piet CLI: a token issued here can be resumed with dotnet-piet step --state or dotnet-piet --state, and a token the CLI issues (from an image, as converted text plus dimensions) can be resumed here. " +
                "Use piet_state to decode a state token and inspect its full contents as JSON " +
                "(source or hash, format, dimensions, cumulative steps/input, inputClosed, position, dp/cc, and the full stack including Piet++ parent stacks) " +
                "without executing anything; there is no MCP reverse tool (turning a form with an embedded source back into a token is CLI-only, dotnet-piet state --from-json). " +
                "Use piet_parse to convert between a Piet image and ascii-piet/ascii-piet++ text: " +
                "pass imageBase64 to get text suitable as piet_run/piet_step source, or source text to render a PNG image " +
                "(returned as an image content block and imageBase64). Its result always carries colorTable, the full " +
                "character-to-color correspondence for the format. " +
                "Execution is one-shot and bounded by step, time, and output limits.",
            ToolCollection =
            [
                // Explicit registration only; no assembly scanning (Native AOT).
                McpServerTool.Create(
                    (Func<string?, string?, string?, int?, int?, long?, string?, bool?, CancellationToken, Task<PietRunResult>>)PietMcpTools.RunAsync,
                    new McpServerToolCreateOptions { SerializerOptions = serializerOptions }),
                McpServerTool.Create(
                    (Func<string?, string?, string?, long?, bool?, int?, int?, string?, long?, bool?, CancellationToken, Task<PietStepResult>>)PietMcpTools.StepAsync,
                    new McpServerToolCreateOptions { SerializerOptions = serializerOptions }),
                McpServerTool.Create(
                    (Func<string?, int?, CancellationToken, Task<PietStateResult>>)PietMcpTools.StateAsync,
                    new McpServerToolCreateOptions { SerializerOptions = serializerOptions }),
                McpServerTool.Create(
                    (Func<string?, string?, string?, int?, int?, CancellationToken, Task<CallToolResult>>)PietParseMcpTools.ParseAsync,
                    new McpServerToolCreateOptions { SerializerOptions = serializerOptions }),
            ],
        };
    }

    internal static async Task<int> RunAsync(ITransport transport, McpServerOptions options, CancellationToken cancellationToken = default)
    {
        await using var server = McpServer.Create(transport, options, loggerFactory: null, serviceProvider: null);
        await RunQuietlyAsync(server, cancellationToken).ConfigureAwait(false);
        return 0;
    }

    // Defensive: McpServer.RunAsync currently completes gracefully on
    // cancellation, so the catch is unreachable through the SDK today.
    // It stays so a future SDK that propagates cancellation still exits
    // quietly on Ctrl+C / host shutdown instead of dumping a stack trace.
    [ExcludeFromCodeCoverage]
    static async Task RunQuietlyAsync(McpServer server, CancellationToken cancellationToken)
    {
        try
        {
            await server.RunAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Ctrl+C / host shutdown: exit quietly.
        }
    }

    static string ServerVersion
    {
        get
        {
            var assembly = typeof(PietMcpServer).Assembly;
            return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? assembly.GetName().Version?.ToString(3)
                ?? "0.0.0";
        }
    }
}
