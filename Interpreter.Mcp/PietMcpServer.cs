using Esolang.Piet.Parser;
using Esolang.Piet.Processor;
using Esolang.Processor;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Esolang.Piet.Interpreter.Mcp;

/// <summary>
/// Structured result of a single <c>piet_run</c> MCP tool call.
/// </summary>
/// <param name="Status">
/// One of <c>completed</c>, <c>step_limit</c>, <c>timeout</c>,
/// <c>output_limit</c>, <c>invalid_request</c>, <c>parse_error</c>, or
/// <c>runtime_error</c>.
/// </param>
/// <param name="OutputText">Program output as text (character output as-is, number output followed by a newline).</param>
/// <param name="Steps">Number of executed steps (one step is one move to the next color block, including white slides).</param>
/// <param name="Truncated">Whether output was cut off by the output limit.</param>
/// <param name="Error">Error detail, or <see langword="null"/> on success.</param>
public sealed record PietRunResult(
    [property: JsonPropertyName("status")]
    [property: Description("Outcome of the run: one of completed, step_limit, timeout, output_limit, invalid_request, parse_error, or runtime_error. Always check this field: run outcomes are reported in this structured result and do not set the MCP result's isError flag.")]
    string Status,
    [property: JsonPropertyName("outputText")]
    [property: Description("Program output as text. Character output is appended as-is; number output is appended as decimal digits followed by a newline.")]
    string OutputText,
    [property: JsonPropertyName("truncated")]
    [property: Description("Whether output was cut off by the maxOutputBytes limit.")]
    bool Truncated,
    [property: JsonPropertyName("error")]
    [property: Description("Error or limit detail, or null when status is completed.")]
    string? Error,
    [property: JsonPropertyName("steps")]
    [property: Description("Number of completed steps. One step is one successful move to the next color block, including leaving white and sliding through white; blocked move attempts do not count, and a step stopped by output_limit, timeout, or runtime_error is not counted. Equals the effective step limit when status is step_limit.")]
    long Steps);

/// <summary>
/// A codel position in a <see cref="PietStepState"/>.
/// </summary>
/// <param name="X">Horizontal codel coordinate, 0-based from the left.</param>
/// <param name="Y">Vertical codel coordinate, 0-based from the top.</param>
public sealed record PietStepPosition(
    [property: JsonPropertyName("x")]
    [property: Description("Horizontal codel coordinate, 0-based from the left.")]
    int X,
    [property: JsonPropertyName("y")]
    [property: Description("Vertical codel coordinate, 0-based from the top.")]
    int Y);

/// <summary>
/// The most recently completed step in a <see cref="PietStepState"/>.
/// </summary>
/// <param name="Command">Command the transition executed, or <see langword="null"/> for a white slide / leaving white or black.</param>
/// <param name="FromColor">Color name of the block the step left.</param>
/// <param name="ToColor">Color name of the block the step entered (the landing color for a white slide).</param>
/// <param name="BlockSize">Codel count of the block the step left.</param>
/// <param name="From">Interpreter position before the step.</param>
/// <param name="To">Interpreter position after the step.</param>
public sealed record PietStepLastStep(
    [property: JsonPropertyName("command")]
    [property: Description("Command the transition executed (standard Piet: noop, push, pop, add, subtract, multiply, divide, mod, not, greater, pointer, switch, duplicate, roll, in-number, in-char, out-number, out-char; Piet++: noop, duplicate, push-down, add, push, roll, pull-up, subtract, push-stack, roll-context, up, multiply, pop, push-up, down, divide, mod, equal, in-char, read, negate, lesser, out-int, write, not, size, out-char, pointer, greater, in-int, depth, switch), or null when the transition executed no command: sliding through white, or leaving a white or black block.")]
    string? Command,
    [property: JsonPropertyName("fromColor")]
    [property: Description("Color name of the block the step left, in the same form as blockColor.")]
    string FromColor,
    [property: JsonPropertyName("toColor")]
    [property: Description("Color name of the block the step entered, in the same form as blockColor. For a white slide this is the color the slide landed on, not white.")]
    string ToColor,
    [property: JsonPropertyName("blockSize")]
    [property: Description("Number of codels in the block the step left (the value a push command pushes).")]
    int BlockSize,
    [property: JsonPropertyName("from")]
    [property: Description("Interpreter position before the step.")]
    PietStepPosition From,
    [property: JsonPropertyName("to")]
    [property: Description("Interpreter position after the step.")]
    PietStepPosition To);

/// <summary>
/// Snapshot of the Piet interpreter state at a step boundary, as
/// reported by <c>piet_step</c>.
/// </summary>
/// <param name="Position">Current position (a codel of the current block).</param>
/// <param name="Dp">Direction pointer name.</param>
/// <param name="Cc">Codel chooser name.</param>
/// <param name="BlockColor">Color name of the current block.</param>
/// <param name="BlockSize">Codel count of the current block.</param>
/// <param name="LastCommand">Command of the most recently completed step, if any.</param>
/// <param name="LastStep">Most recently completed step, if any.</param>
/// <param name="Stack">Current stack as recursive JSON, bottom first.</param>
/// <param name="StackDepth">Total number of values on the current stack.</param>
/// <param name="ParentStackDepth">Piet++ parent-stack navigation depth.</param>
/// <param name="StackTruncated">Whether the stack JSON omits anything.</param>
public sealed record PietStepState(
    [property: JsonPropertyName("position")]
    [property: Description("Current interpreter position, a codel of the current block.")]
    PietStepPosition Position,
    [property: JsonPropertyName("dp")]
    [property: Description("Direction pointer: right, down, left, or up.")]
    string Dp,
    [property: JsonPropertyName("cc")]
    [property: Description("Codel chooser: left or right.")]
    string Cc,
    [property: JsonPropertyName("blockColor")]
    [property: Description("Color of the current block. Standard Piet: black, white, or a kebab-case color name such as light-red, red, or dark-magenta. Piet++: black, white, or r<R>g<G>b<B> with each channel 0-3 (for example r1g0b1); command numbers derive from channel differences between consecutive blocks.")]
    string BlockColor,
    [property: JsonPropertyName("blockSize")]
    [property: Description("Number of codels in the current block (the value a push from this block would push).")]
    int BlockSize,
    [property: JsonPropertyName("lastCommand")]
    [property: Description("Command executed by the most recently completed step, in the same form as lastStep.command. Null before the first step or when that step executed no command (white slide).")]
    string? LastCommand,
    [property: JsonPropertyName("lastStep")]
    [property: Description("The most recently completed step (command, colors, block size, and positions), or null before the first step completes.")]
    PietStepLastStep? LastStep,
    [property: JsonPropertyName("stack")]
    [property: Description("Current stack, bottom element first, as recursive JSON: an integer value is a number and a Piet++ nested stack is an array of the same form (standard Piet stacks contain numbers only). At most the top 256 elements are included, serialization stops after 1024 nodes in total (each number and each nested array counts as one node; the budget is allocated from the top element downward, and within a nested stack from its top downward), and values nested deeper than 32 levels (top-level values are level 1) are cut off, with a nested stack at level 32 appearing as an empty array. stackDepth always reports the full top-level depth, and stackTruncated whether anything was omitted or cut off. A Piet++ stack that contains itself is expanded only until the repetition, where the repeated occurrence appears as an empty array.")]
    JsonElement Stack,
    [property: JsonPropertyName("stackDepth")]
    [property: Description("Total number of values on the current stack, including any omitted from the stack array by truncation.")]
    long StackDepth,
    [property: JsonPropertyName("parentStackDepth")]
    [property: Description("Piet++ navigation depth: how many parent stacks enclose the current stack (the stack field shows the current stack only). Always 0 in standard Piet.")]
    int ParentStackDepth,
    [property: JsonPropertyName("stackTruncated")]
    [property: Description("Whether the stack array omits anything: elements beyond the top 256, nodes beyond the 1024-node budget, contents deeper than 32 nesting levels, or a self-containing Piet++ stack cut at the repetition.")]
    bool StackTruncated);

/// <summary>
/// What a <c>piet_step</c> execution is waiting for when its status is
/// <c>waiting_input</c>.
/// </summary>
/// <param name="Kind">Kind of input awaited: <c>char</c> or <c>int</c>.</param>
public sealed record PietStepWaitingForInput(
    [property: JsonPropertyName("kind")]
    [property: Description("Kind of input awaited: char for character input (append at least one character), int for number input (append an integer line terminated by a newline; if a partial line was already supplied without its newline, complete that line by appending the rest of it and a newline, or pass inputClosed to read the partial line as the final line).")]
    string Kind);

/// <summary>
/// Structured result of a single <c>piet_step</c> MCP tool call.
/// </summary>
/// <param name="Status">
/// One of <c>paused</c>, <c>waiting_input</c>, <c>completed</c>,
/// <c>timeout</c>, <c>output_limit</c>, <c>invalid_request</c>,
/// <c>parse_error</c>, or <c>runtime_error</c>.
/// </param>
/// <param name="OutputText">Output from the start up to the stop point.</param>
/// <param name="Steps">Number of steps actually completed.</param>
/// <param name="RequestedSteps">Requested total step count, after server-side clamping.</param>
/// <param name="Truncated">Whether output was cut off by the output limit.</param>
/// <param name="InputConsumed">Input characters consumed so far.</param>
/// <param name="WaitingForInput">Awaited input when status is <c>waiting_input</c>, otherwise <see langword="null"/>.</param>
/// <param name="State">Interpreter state at the stop point, or <see langword="null"/> when no execution started.</param>
/// <param name="Error">Error detail, or <see langword="null"/> on success.</param>
public sealed record PietStepResult(
    [property: JsonPropertyName("status")]
    [property: Description("Outcome of the step execution: paused (requested step count reached), waiting_input (input exhausted before the requested step count; append input and call again, or pass inputClosed), completed (program finished), timeout, output_limit, invalid_request, parse_error, or runtime_error. Always check this field; run outcomes are reported in this structured result and do not set the MCP result's isError flag.")]
    string Status,
    [property: JsonPropertyName("outputText")]
    [property: Description("Program output from the start up to the stop point. Character output is appended as-is (BMP only; characters outside the Basic Multilingual Plane do not round-trip); number output is appended as decimal digits followed by a newline. Output of a step that did not complete (for example the output that hit output_limit) is not included.")]
    string OutputText,
    [property: JsonPropertyName("steps")]
    [property: Description("Number of steps actually completed. One step is one successful move to the next color block, including leaving white and sliding through white; blocked move attempts do not count, and a step stopped by waiting_input, output_limit, timeout, or runtime_error is not counted.")]
    long Steps,
    [property: JsonPropertyName("requestedSteps")]
    [property: Description("Requested total step count after server-side clamping (default 1000, capped at 100000000), also reported for invalid_request.")]
    long RequestedSteps,
    [property: JsonPropertyName("truncated")]
    [property: Description("Whether output was cut off by the maxOutputBytes limit.")]
    bool Truncated,
    [property: JsonPropertyName("inputConsumed")]
    [property: Description("Number of input characters consumed up to the stop point. Input awaited by a waiting_input stop is not consumed.")]
    long InputConsumed,
    [property: JsonPropertyName("waitingForInput")]
    [property: Description("What input is awaited when status is waiting_input; otherwise null.")]
    PietStepWaitingForInput? WaitingForInput,
    [property: JsonPropertyName("state")]
    [property: Description("Interpreter state at the last completed step boundary (position, dp, cc, current block, last step, and stack). Null when status is invalid_request or parse_error, or when timeout struck during parsing.")]
    PietStepState? State,
    [property: JsonPropertyName("error")]
    [property: Description("Error or limit detail, or null when status is paused, waiting_input, or completed.")]
    string? Error);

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
    public const long DefaultSteps = 1_000;
    /// <summary>
    /// Maximum number of top-level stack elements included in a
    /// <c>piet_step</c> state (the top of the stack is kept).
    /// </summary>
    public const int MaxStackElements = 256;
    /// <summary>
    /// Maximum number of stack JSON nodes (numbers and nested arrays)
    /// included in a <c>piet_step</c> state.
    /// </summary>
    public const int MaxStackNodes = 1_024;
    /// <summary>
    /// Maximum nesting depth of stack values included in a
    /// <c>piet_step</c> state (top-level values are depth 1); a nested
    /// stack at the limit appears as an empty array. This keeps the
    /// stack JSON far below the default JSON reader/writer depth
    /// limit of 64, so a deeply nested Piet++ stack cannot make
    /// building or serializing the result throw.
    /// </summary>
    public const int MaxStackDepth = 32;

    /// <summary>Format name for ascii-piet text source (standard Piet).</summary>
    public const string AsciiPietFormat = "ascii-piet";
    /// <summary>Format name for ascii-piet++ text source (Piet++ language).</summary>
    public const string AsciiPietPlusPlusFormat = "ascii-piet++";

    /// <summary>
    /// Runs a Piet program once (one-shot, no session) and returns its output.
    /// </summary>
    /// <param name="source">Piet source code as ascii-piet (default) or ascii-piet++ text, one character per codel.</param>
    /// <param name="format">"ascii-piet" (default, standard Piet) or "ascii-piet++" (Piet++ language).</param>
    /// <param name="input">Optional input text. Character input consumes one character; number input consumes one line and parses it as an integer. Reads past the end push nothing.</param>
    /// <param name="timeoutMs">Execution timeout in milliseconds (default 5000, capped at 30000).</param>
    /// <param name="maxOutputBytes">Maximum output bytes returned, counted as UTF-8 bytes (default 65536, capped at 1048576).</param>
    /// <param name="maxSteps">Maximum executed steps (default 10000000, capped at 100000000).</param>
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
    [Description("Run a Piet program once from ascii-piet text source (or ascii-piet++ text for the Piet++ language, via the format parameter) and return its output. " +
        "Image input is not supported; source is text, one character per codel. " +
        "Input is supplied up front: character input consumes one character from input, number input consumes one line and parses it as an integer; " +
        "reads past the end (or an unparsable number line) push nothing. " +
        "Character output is appended as-is and number output as decimal digits followed by a newline. " +
        "Character I/O is BMP-only: characters outside the Basic Multilingual Plane do not round-trip. " +
        "Execution is bounded by maxSteps, timeoutMs, and maxOutputBytes (server-side caps apply). " +
        "One step is one successful move to the next color block, including white slides; blocked move attempts do not count. " +
        "There is no interactive I/O or session state. Check the status field of the result for the outcome.")]
    public static async Task<PietRunResult> RunAsync(
        [Description("Piet source code as text, one character per codel, in the format selected by the format parameter. At most 1000000 characters, and the expanded width x height rectangle at most 1000000 codels.")] string source,
        [Description("Source format: \"ascii-piet\" (default, standard Piet) or \"ascii-piet++\" (Piet++ language).")] string? format = null,
        [Description("Optional input text (at most 65536 characters). Character input consumes one character (BMP only; non-BMP characters do not round-trip); number input consumes one line and parses it as an integer. Reads past the end push nothing.")] string? input = null,
        [Description("Execution timeout in milliseconds, including source parsing. Default 5000, capped at 30000.")] int? timeoutMs = null,
        [Description("Maximum output bytes returned, counted as UTF-8 bytes. Default 65536, capped at 1048576.")] int? maxOutputBytes = null,
        [Description("Maximum executed steps. One step is one successful move to the next color block, including white slides. Default 10000000, capped at 100000000.")] long? maxSteps = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryValidateSourceAndInput(source, input, out var validationError))
            return Invalid(validationError);
        if (maxSteps is <= 0 || timeoutMs is <= 0 || maxOutputBytes is <= 0)
            return Invalid("maxSteps, timeoutMs, and maxOutputBytes must be positive when specified.");
        if (!TryValidateFormatAndDimensions(source, format, out var pietPlusPlus, out validationError))
            return Invalid(validationError);

        var effectiveMaxSteps = Math.Min(maxSteps ?? DefaultMaxSteps, MaxStepsCap);
        var effectiveTimeoutMs = Math.Min(timeoutMs ?? DefaultTimeoutMs, TimeoutMsCap);
        var effectiveMaxOutputBytes = Math.Min(maxOutputBytes ?? DefaultMaxOutputBytes, MaxOutputBytesCap);

        // The processor loop never yields for non-I/O instructions, so run it on a
        // worker thread to keep the MCP transport responsive to cancellation.
        return await Task.Run(
            () => RunCore(source, pietPlusPlus, input ?? string.Empty, effectiveMaxSteps, effectiveTimeoutMs, effectiveMaxOutputBytes, cancellationToken),
            CancellationToken.None).ConfigureAwait(false);
    }


    /// <summary>
    /// Executes a Piet program from the start up to a total step count
    /// (stateless re-execution) and returns the interpreter state at
    /// that point.
    /// </summary>
    /// <param name="source">Piet source code as ascii-piet (default) or ascii-piet++ text, one character per codel.</param>
    /// <param name="format">"ascii-piet" (default, standard Piet) or "ascii-piet++" (Piet++ language).</param>
    /// <param name="input">Optional input text in full. Character input consumes one character; number input consumes one newline-terminated line.</param>
    /// <param name="steps">Total step count to reach (default 1000, capped at 100000000; 0 observes the initial state).</param>
    /// <param name="inputClosed">Whether the input is complete; when true, reads past the end push nothing instead of waiting.</param>
    /// <param name="timeoutMs">Execution timeout in milliseconds (default 5000, capped at 30000).</param>
    /// <param name="maxOutputBytes">Maximum output bytes returned, counted as UTF-8 bytes (default 65536, capped at 1048576).</param>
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
    [Description("Execute a Piet program from the start up to a total step count and return the interpreter state " +
        "(position, direction pointer, codel chooser, current block color and size, last completed step, and stack) " +
        "at that point, for debugging. Source is ascii-piet text, or ascii-piet++ text for the Piet++ language via the format parameter. " +
        "The server is stateless: every call re-executes from the beginning, so increase steps to advance, " +
        "decrease it to go back, and pass the full input text each time. " +
        "If the program needs more input than supplied, status is waiting_input unless inputClosed is true, " +
        "in which case reads past the end push nothing as in piet_run; a number input whose line is not yet " +
        "newline-terminated also waits unless inputClosed declares it the final line. " +
        "Output is the full output from the start up to the stop point. " +
        "Character I/O is BMP-only: characters outside the Basic Multilingual Plane do not round-trip. " +
        "The state stack is truncated to the top 256 elements, 1024 nodes, and 32 nesting levels, with stackTruncated reporting whether anything was omitted. " +
        "One step is one successful move to the next color block, including white slides; blocked move attempts do not count. " +
        "Execution is bounded by steps, timeoutMs, and maxOutputBytes (server-side caps apply). " +
        "Check the status field of the result for the outcome.")]
    public static async Task<PietStepResult> StepAsync(
        [Description("Piet source code as text, one character per codel, in the format selected by the format parameter. At most 1000000 characters, and the expanded width x height rectangle at most 1000000 codels.")] string source,
        [Description("Source format: \"ascii-piet\" (default, standard Piet) or \"ascii-piet++\" (Piet++ language).")] string? format = null,
        [Description("Optional input text in full (at most 65536 characters). Pass the whole input on every call; inputConsumed in the result reports how much was read. Character input consumes one character (BMP only; non-BMP characters do not round-trip); number input consumes one newline-terminated line and parses it as an integer.")] string? input = null,
        [Description("Total step count to reach from the start. One step is one successful move to the next color block, including white slides. Default 1000, capped at 100000000. Zero observes the initial state.")] long? steps = null,
        [Description("Declare the input complete. When true, reads past the end push nothing and an unterminated final number line is read as-is; when false or omitted, exhausting the input stops with status waiting_input.")] bool? inputClosed = null,
        [Description("Execution timeout in milliseconds, including source parsing. Default 5000, capped at 30000.")] int? timeoutMs = null,
        [Description("Maximum output bytes returned, counted as UTF-8 bytes. Default 65536, capped at 1048576.")] int? maxOutputBytes = null,
        CancellationToken cancellationToken = default)
    {
        var requestedSteps = Math.Clamp(steps ?? DefaultSteps, 0, MaxStepsCap);
        if (!TryValidateSourceAndInput(source, input, out var validationError))
            return InvalidStep(validationError, requestedSteps);
        if (steps is < 0 || timeoutMs is <= 0 || maxOutputBytes is <= 0)
            return InvalidStep("steps must not be negative, and timeoutMs and maxOutputBytes must be positive when specified.", requestedSteps);
        if (!TryValidateFormatAndDimensions(source, format, out var pietPlusPlus, out validationError))
            return InvalidStep(validationError, requestedSteps);

        var effectiveTimeoutMs = Math.Min(timeoutMs ?? DefaultTimeoutMs, TimeoutMsCap);
        var effectiveMaxOutputBytes = Math.Min(maxOutputBytes ?? DefaultMaxOutputBytes, MaxOutputBytesCap);

        // As in RunAsync, keep the transport responsive to cancellation.
        return await Task.Run(
            () => StepCore(source, pietPlusPlus, input ?? string.Empty, requestedSteps, inputClosed ?? false, effectiveTimeoutMs, effectiveMaxOutputBytes, cancellationToken),
            CancellationToken.None).ConfigureAwait(false);
    }

    static bool TryValidateSourceAndInput(string source, string? input, out string error)
    {
        if (source is null)
        {
            error = "source is required.";
            return false;
        }
        if (source.Length > MaxSourceLength)
        {
            error = $"source must be at most {MaxSourceLength} characters.";
            return false;
        }
        if (input is not null && input.Length > MaxInputLength)
        {
            error = $"input must be at most {MaxInputLength} characters.";
            return false;
        }
        error = string.Empty;
        return true;
    }

    static bool TryValidateFormatAndDimensions(
        string source, string? format, out bool pietPlusPlus, out string error)
    {
        var normalizedFormat = format?.Trim().ToLowerInvariant();
        if (normalizedFormat is null or "" or AsciiPietFormat)
            pietPlusPlus = false;
        else if (normalizedFormat is AsciiPietPlusPlusFormat)
            pietPlusPlus = true;
        else
        {
            pietPlusPlus = false;
            error = $"format must be \"{AsciiPietFormat}\" or \"{AsciiPietPlusPlusFormat}\".";
            return false;
        }

        if (!HasAcceptableDimensions(source, pietPlusPlus))
        {
            error = $"source expands to more than {MaxCodels} codels (width x height after row padding).";
            return false;
        }
        error = string.Empty;
        return true;
    }

    static PietRunResult Invalid(string error)
        => new("invalid_request", string.Empty, false, error, 0);

    static PietStepResult InvalidStep(string error, long requestedSteps)
        => new("invalid_request", string.Empty, 0, requestedSteps, false, 0, null, null, error);

    // Internal so tests can pass a pre-cancelled timeout token and
    // exercise the parse-timeout path deterministically instead of
    // racing a 1 ms budget against the parser.
    internal static async Task<PietRunResult> RunCore(
        string source,
        bool pietPlusPlus,
        string input,
        long maxSteps,
        int timeoutMs,
        int maxOutputBytes,
        CancellationToken cancellationToken,
        CancellationToken? timeoutTokenOverride = null)
    {
        // Start the timeout budget before parsing so parse time counts
        // against timeoutMs. The parsers check the token per character;
        // the dimension cap bounds the uninterruptible padding step.
        using var timeoutSource = timeoutTokenOverride is null
            ? new CancellationTokenSource(timeoutMs)
            : null;
        var timeoutToken = timeoutTokenOverride ?? timeoutSource!.Token;
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutToken);
        var token = linkedSource.Token;

        var (program, parseStatus, parseError) = TryParseProgram(
            source, pietPlusPlus, token, timeoutToken, cancellationToken, timeoutMs);
        if (program is null)
            return new PietRunResult(parseStatus!, string.Empty, false, parseError, 0);

        var output = new StringBuilder();
        var outputBytes = 0;
        var truncated = false;
        string status;
        string? error = null;

        var inputIndex = 0;
        var context = new PietContext(program, pietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet) { MaxSteps = maxSteps };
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
                            return Result("output_limit", output, context.Steps, truncated,
                                $"Output limit of {maxOutputBytes} bytes reached.");
                        }
                        break;
                    case IOEvent.OutputIntEvent outputInt:
                        var text = outputInt.Output.ToString(CultureInfo.InvariantCulture) + "\n";
                        if (!TryAppend(output, text, maxOutputBytes, ref outputBytes))
                        {
                            truncated = true;
                            return Result("output_limit", output, context.Steps, truncated,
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

        return Result(status, output, context.Steps, truncated, error);

        static PietRunResult Result(string status, StringBuilder output, long steps, bool truncated, string? error)
            => new(status, output.ToString(), truncated, error, steps);
    }


    // Parses the source, reporting parse_error / timeout (during
    // parsing) as a status instead of throwing. Caller cancellation
    // propagates.
    static (PietProgram? Program, string? Status, string? Error) TryParseProgram(
        string source,
        bool pietPlusPlus,
        CancellationToken token,
        CancellationToken timeoutToken,
        CancellationToken cancellationToken,
        int timeoutMs)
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
    // with RunCore.
    internal static async Task<PietStepResult> StepCore(
        string source,
        bool pietPlusPlus,
        string input,
        long requestedSteps,
        bool inputClosed,
        int timeoutMs,
        int maxOutputBytes,
        CancellationToken cancellationToken,
        CancellationToken? timeoutTokenOverride = null)
    {
        // Start the timeout budget before parsing, as in RunCore.
        using var timeoutSource = timeoutTokenOverride is null
            ? new CancellationTokenSource(timeoutMs)
            : null;
        var timeoutToken = timeoutTokenOverride ?? timeoutSource!.Token;
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutToken);
        var token = linkedSource.Token;

        var (program, parseStatus, parseError) = TryParseProgram(
            source, pietPlusPlus, token, timeoutToken, cancellationToken, timeoutMs);
        if (program is null)
        {
            // No execution started, so there is no state to report.
            return new PietStepResult(
                parseStatus!, string.Empty, 0, requestedSteps, false, 0, null, null, parseError);
        }

        var context = new PietContext(
            program, pietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet);
        if (requestedSteps == 0)
        {
            // Observing the initial state; the program is not executed
            // even if it would terminate immediately.
            return new PietStepResult(
                "paused", string.Empty, 0, requestedSteps, false, 0, null,
                BuildState(context, pietPlusPlus), null);
        }

        var output = new StringBuilder();
        var outputBytes = 0;
        var truncated = false;
        long completedSteps = 0;
        var inputIndex = 0;
        string status;
        string? error = null;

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
                        return Result("paused", output, completedSteps, requestedSteps,
                            truncated, inputIndex, null,
                            BuildState(context, pietPlusPlus), null);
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
                        else if (!inputClosed)
                        {
                            // Stop with the input step unexecuted; the
                            // captured state is the previous boundary.
                            return Result("waiting_input", output, completedSteps, requestedSteps,
                                truncated, inputIndex, new PietStepWaitingForInput("char"),
                                BuildState(context, pietPlusPlus), null);
                        }
                        // inputClosed: write nothing (EOF pushes nothing).
                        break;
                    case IOEvent.InputIntEvent inputInt:
                        if (inputIndex >= input.Length)
                        {
                            if (!inputClosed)
                            {
                                return Result("waiting_input", output, completedSteps, requestedSteps,
                                    truncated, inputIndex, new PietStepWaitingForInput("int"),
                                    BuildState(context, pietPlusPlus), null);
                            }
                            // inputClosed: write nothing (EOF pushes nothing).
                        }
                        else if (input.IndexOf('\n', inputIndex) < 0 && !inputClosed)
                        {
                            // The final line is not newline-terminated
                            // yet, so it is not consumed: appending the
                            // rest of the line and re-executing reads it
                            // whole.
                            return Result("waiting_input", output, completedSteps, requestedSteps,
                                truncated, inputIndex, new PietStepWaitingForInput("int"),
                                BuildState(context, pietPlusPlus), null);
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
                            return Result("output_limit", output, completedSteps, requestedSteps,
                                truncated, inputIndex, null,
                                BuildState(context, pietPlusPlus),
                                $"Output limit of {maxOutputBytes} bytes reached.");
                        }
                        break;
                    case IOEvent.OutputIntEvent outputInt:
                        var text = outputInt.Output.ToString(CultureInfo.InvariantCulture) + "\n";
                        if (!TryAppendStepOutput(output, text, maxOutputBytes, ref outputBytes))
                        {
                            truncated = true;
                            return Result("output_limit", output, completedSteps, requestedSteps,
                                truncated, inputIndex, null,
                                BuildState(context, pietPlusPlus),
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

        return Result(status, output, completedSteps, requestedSteps,
            truncated, inputIndex, null, BuildState(context, pietPlusPlus), error);

        static PietStepResult Result(
            string status,
            StringBuilder output,
            long steps,
            long requestedSteps,
            bool truncated,
            long inputConsumed,
            PietStepWaitingForInput? waitingForInput,
            PietStepState? state,
            string? error)
            => new(status, output.ToString(), steps, requestedSteps, truncated,
                inputConsumed, waitingForInput, state, error);
    }

    // Appends output for piet_step. Unlike piet_run, which keeps the
    // fitting prefix of the output that hit the limit, piet_step rolls
    // the incomplete step's output back entirely so outputText only
    // ever contains output of completed steps.
    static bool TryAppendStepOutput(
        StringBuilder output, string text, int maxOutputBytes, ref int outputBytes)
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
    static bool HasAcceptableDimensions(string source, bool pietPlusPlus)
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
        return width * height <= MaxCodels;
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
    static bool TryAppend(StringBuilder output, string text, int maxOutputBytes, ref int outputBytes)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            var runeBytes = rune.Utf8SequenceLength;
            if (outputBytes + runeBytes > maxOutputBytes)
                return false;
            output.Append(rune.ToString());
            outputBytes += runeBytes;
        }
        return true;
    }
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
            TypeInfoResolver = PietMcpJsonContext.Default,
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
                "(or ascii-piet++ text for Piet++) and verify their output. " +
                "Use piet_step to re-execute up to a total step count and inspect the " +
                "interpreter state (position, dp/cc, current block, last step, stack) " +
                "when debugging; it is stateless, so increase steps or append input " +
                "and call again to advance. " +
                "Execution is one-shot and bounded by step, time, and output limits.",
            ToolCollection =
            [
                // Explicit registration only; no assembly scanning (Native AOT).
                McpServerTool.Create(
                    (Func<string, string?, string?, int?, int?, long?, CancellationToken, Task<PietRunResult>>)PietMcpTools.RunAsync,
                    new McpServerToolCreateOptions { SerializerOptions = serializerOptions }),
                McpServerTool.Create(
                    (Func<string, string?, string?, long?, bool?, int?, int?, CancellationToken, Task<PietStepResult>>)PietMcpTools.StepAsync,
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
