using Esolang.Piet.Parser;
using Esolang.Piet.Processor;
using Esolang.Processor;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Esolang.Piet.Interpreter.Mcp;

/// <summary>
/// Structured result of a single <c>piet_run</c> MCP tool call.
/// </summary>
/// <param name="Status">
/// One of <c>completed</c>, <c>step_limit</c>, <c>timeout</c>,
/// <c>output_limit</c>, <c>invalid_request</c>, <c>parse_error</c>, or
/// <c>runtime_error</c>.
/// </param>
/// <param name="OutputText">Program output as text (character output as-is, number output followed by a newline): from the start, or only this call's increment when resuming from a state token.</param>
/// <param name="Steps">Cumulative number of completed steps, including steps completed before a resumed state token (one step is one move to the next color block, including white slides).</param>
/// <param name="Truncated">Whether output was cut off by the output limit.</param>
/// <param name="Error">Error detail, or <see langword="null"/> on success.</param>
/// <param name="InputConsumed">Cumulative input characters consumed, including input consumed before a resumed state token.</param>
/// <param name="StateToken">Opaque state token to continue from a step_limit, timeout, or runtime_error stop, or <see langword="null"/> when execution completed or no token could be issued.</param>
/// <param name="StateTokenUnavailableReason">Why no state token was issued for a continuable stop, or <see langword="null"/> otherwise.</param>
public sealed record PietRunResult(
    [property: JsonPropertyName("status")]
    [property: Description("Outcome of the run: one of completed, step_limit, timeout, output_limit, invalid_request, parse_error, or runtime_error. Always check this field: run outcomes are reported in this structured result and do not set the MCP result's isError flag.")]
    string Status,
    [property: JsonPropertyName("outputText")]
    [property: Description("Program output as text: the full output from the start, or only this call's increment when resuming from a state token. Character output is appended as-is; number output is appended as decimal digits followed by a newline.")]
    string OutputText,
    [property: JsonPropertyName("truncated")]
    [property: Description("Whether output was cut off by the maxOutputBytes limit.")]
    bool Truncated,
    [property: JsonPropertyName("error")]
    [property: Description("Error or limit detail, or null when status is completed.")]
    string? Error,
    [property: JsonPropertyName("steps")]
    [property: Description("Cumulative number of completed steps, including steps completed before the state token this call resumed from. One step is one successful move to the next color block, including leaving white and sliding through white; blocked move attempts do not count, and a step stopped by output_limit, timeout, or runtime_error is not counted. When status is step_limit this equals the resumed token's steps plus the effective maxSteps budget for this call.")]
    long Steps,
    [property: JsonPropertyName("inputConsumed")]
    [property: Description("Cumulative number of input characters consumed up to the stop point, including input consumed before the state token this call resumed from. When resuming, supply only input beyond this count (re-supplying any unconsumed remainder, which the server does not retain); input supplied to piet_run is always declared complete for that call; a token issued by piet_run stores inputClosed once the supplied input was fully consumed (then it cannot take appended input), and stays open while unconsumed input remains so the remainder can be re-supplied when resuming.")]
    long InputConsumed,
    [property: JsonPropertyName("stateToken")]
    [property: Description("Opaque state token (compressed, base58-encoded; not human-readable) capturing the full interpreter state at the stop point, including the ascii-piet/ascii-piet++ source text and program dimensions unless includeStateSource was false, and the inputClosed declaration (stored by piet_run once its supplied input was fully consumed). Pass it back as the state argument of piet_run or piet_step to continue from exactly this point without re-executing. Issued for step_limit, timeout, and runtime_error stops; null when status is completed, invalid_request, parse_error, or output_limit, when timeout struck before execution started, or when issuance was given up (see stateTokenUnavailableReason).")]
    string? StateToken,
    [property: JsonPropertyName("stateTokenUnavailableReason")]
    [property: Description("Why no stateToken was issued for an otherwise continuable stop (for example a Piet++ stack that contains itself, a state too large to encode, or an output_limit stop whose outputText already contains a prefix of the incomplete step's output), or null when a token was issued or the stop point is not continuable at all (completed, invalid_request, parse_error, or a timeout before execution started).")]
    string? StateTokenUnavailableReason);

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
/// <param name="OutputText">Output up to the stop point: from the start for re-execution, or only the increment produced by this call when resuming from a state token.</param>
/// <param name="Steps">Number of steps actually completed.</param>
/// <param name="RequestedSteps">Requested cumulative step count, after server-side clamping.</param>
/// <param name="Truncated">Whether output was cut off by the output limit.</param>
/// <param name="InputConsumed">Cumulative input characters consumed.</param>
/// <param name="WaitingForInput">Awaited input when status is <c>waiting_input</c>, otherwise <see langword="null"/>.</param>
/// <param name="State">Interpreter state at the stop point, or <see langword="null"/> when no execution started.</param>
/// <param name="Error">Error detail, or <see langword="null"/> on success.</param>
/// <param name="StateToken">Opaque state token to resume from this stop point, or <see langword="null"/> when execution completed or no token could be issued.</param>
/// <param name="StateTokenUnavailableReason">Why no state token was issued for a resumable state, or <see langword="null"/> otherwise.</param>
public sealed record PietStepResult(
    [property: JsonPropertyName("status")]
    [property: Description("Outcome of the step execution: paused (requested step count reached), waiting_input (input exhausted before the requested step count; append input and call again, or pass inputClosed), completed (program finished), timeout, output_limit, invalid_request, parse_error, or runtime_error. Always check this field; run outcomes are reported in this structured result and do not set the MCP result's isError flag.")]
    string Status,
    [property: JsonPropertyName("outputText")]
    [property: Description("Program output up to the stop point. Without a state argument this is the full output from the start; with a state argument it is only the increment produced by this call. Character output is appended as-is (BMP only; characters outside the Basic Multilingual Plane do not round-trip); number output is appended as decimal digits followed by a newline. Output of a step that did not complete (for example the output that hit output_limit) is not included.")]
    string OutputText,
    [property: JsonPropertyName("steps")]
    [property: Description("Cumulative number of steps actually completed, including steps completed before the state token this call resumed from. One step is one successful move to the next color block, including leaving white and sliding through white; blocked move attempts do not count, and a step stopped by waiting_input, output_limit, timeout, or runtime_error is not counted.")]
    long Steps,
    [property: JsonPropertyName("requestedSteps")]
    [property: Description("Requested cumulative step count after server-side clamping: the clamped steps total for re-execution (default 1000, capped at 100000000), or the resumed token's cumulative steps plus the clamped advanceSteps increment (default 1000, capped at 100000000) when resuming. For an invalid_request rejected before the token could be decoded, this is the clamped steps or advanceSteps value alone.")]
    long RequestedSteps,
    [property: JsonPropertyName("truncated")]
    [property: Description("Whether output was cut off by the maxOutputBytes limit.")]
    bool Truncated,
    [property: JsonPropertyName("inputConsumed")]
    [property: Description("Cumulative number of input characters consumed up to the stop point, including input consumed before the state token this call resumed from. Input awaited by a waiting_input stop is not consumed; when resuming, supply only input beyond this count (re-supplying any unconsumed remainder, such as a partial number line, which the server does not retain).")]
    long InputConsumed,
    [property: JsonPropertyName("waitingForInput")]
    [property: Description("What input is awaited when status is waiting_input; otherwise null.")]
    PietStepWaitingForInput? WaitingForInput,
    [property: JsonPropertyName("state")]
    [property: Description("Interpreter state at the last completed step boundary (position, dp, cc, current block, last step, and stack). Null when status is invalid_request or parse_error, or when timeout struck during parsing or state token decoding. When resuming from a state token, lastStep is null until a step completes in this call, because the token does not carry it.")]
    PietStepState? State,
    [property: JsonPropertyName("error")]
    [property: Description("Error or limit detail, or null when status is paused, waiting_input, or completed.")]
    string? Error,
    [property: JsonPropertyName("stateToken")]
    [property: Description("Opaque state token (compressed, base58-encoded; not human-readable) capturing the full interpreter state at the stop point, including the ascii-piet/ascii-piet++ source text and program dimensions unless includeStateSource was false, and whether the input was declared complete (inputClosed). Pass it back as the state argument of piet_step or piet_run to resume incrementally from exactly this point without re-executing; a token issued with inputClosed cannot take appended input. Issued for paused, waiting_input, timeout, output_limit, and runtime_error stops; null when status is completed, invalid_request, or parse_error, when timeout struck before execution started, or when issuance was given up (see stateTokenUnavailableReason).")]
    string? StateToken,
    [property: JsonPropertyName("stateTokenUnavailableReason")]
    [property: Description("Why no stateToken was issued for an otherwise resumable state (for example a Piet++ stack that contains itself, or a state too large to encode), or null when a token was issued or the stop point is not resumable at all (completed, invalid_request, parse_error).")]
    string? StateTokenUnavailableReason);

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
    public const long DefaultSteps = 1_000;
    /// <summary>Default step increment when resuming from a state token.</summary>
    public const long DefaultAdvanceSteps = 1_000;
    /// <summary>Maximum accepted state token length in characters.</summary>
    public const int MaxStateTokenLength = PietStateToken.MaxTokenLength;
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
            return Invalid($"source must be at most {MaxSourceLength} characters.");
        if (input is not null && input.Length > MaxInputLength)
            return Invalid($"input must be at most {MaxInputLength} characters.");
        if (maxSteps is <= 0 || timeoutMs is <= 0 || maxOutputBytes is <= 0)
            return Invalid("maxSteps, timeoutMs, and maxOutputBytes must be positive when specified.");
        if (!TryNormalizeFormat(format, out var formatPietPlusPlus))
            return Invalid(
                $"format must be \"{AsciiPietFormat}\" or \"{AsciiPietPlusPlusFormat}\".");
        if (state is null && source is null)
            return Invalid("source is required.");

        var effectiveMaxSteps = Math.Min(maxSteps ?? DefaultMaxSteps, MaxStepsCap);
        var effectiveTimeoutMs = Math.Min(timeoutMs ?? DefaultTimeoutMs, TimeoutMsCap);
        var effectiveMaxOutputBytes = Math.Min(maxOutputBytes ?? DefaultMaxOutputBytes, MaxOutputBytesCap);

        // The processor loop never yields for non-I/O instructions, so run it on a
        // worker thread to keep the MCP transport responsive to cancellation.
        // Token decoding and source resolution happen inside the core
        // so they count against the timeout budget.
        return await Task.Run(
            () => RunCore(
                source, formatPietPlusPlus, input ?? string.Empty,
                effectiveMaxSteps, effectiveTimeoutMs,
                effectiveMaxOutputBytes, state, includeStateSource,
                cancellationToken),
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
    /// <param name="includeStateSource">Whether the issued state token embeds the source (default true); false embeds only a source hash, so resuming then requires passing the source again.</param>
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
            return InvalidStep(
                "steps and state are mutually exclusive: pass steps to re-execute from the start, or state with advanceSteps to resume.",
                shallowRequested);
        if (state is null && advanceSteps is not null)
            return InvalidStep(
                "advanceSteps is only valid together with state.",
                shallowRequested);
        if (steps is < 0 || advanceSteps is < 0
            || timeoutMs is <= 0 || maxOutputBytes is <= 0)
            return InvalidStep(
                "steps and advanceSteps must not be negative, and timeoutMs and maxOutputBytes must be positive when specified.",
                shallowRequested);
        if (source is not null && source.Length > MaxSourceLength)
            return InvalidStep(
                $"source must be at most {MaxSourceLength} characters.",
                shallowRequested);
        if (input is not null && input.Length > MaxInputLength)
            return InvalidStep(
                $"input must be at most {MaxInputLength} characters.",
                shallowRequested);
        if (!TryNormalizeFormat(format, out var formatPietPlusPlus))
            return InvalidStep(
                $"format must be \"{AsciiPietFormat}\" or \"{AsciiPietPlusPlusFormat}\".",
                shallowRequested);
        if (state is null && source is null)
            return InvalidStep("source is required.", shallowRequested);

        var effectiveTimeoutMs = Math.Min(timeoutMs ?? DefaultTimeoutMs, TimeoutMsCap);
        var effectiveMaxOutputBytes = Math.Min(maxOutputBytes ?? DefaultMaxOutputBytes, MaxOutputBytesCap);

        // As in RunAsync, keep the transport responsive to cancellation.
        // Token decoding and source resolution happen inside the core
        // so they count against the timeout budget.
        return await Task.Run(
            () => StepCore(
                source, formatPietPlusPlus, input ?? string.Empty,
                steps, advanceSteps, state, includeStateSource,
                inputClosed ?? false, effectiveTimeoutMs,
                effectiveMaxOutputBytes, cancellationToken),
            CancellationToken.None).ConfigureAwait(false);
    }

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

    static PietRunResult Invalid(
        string error, long steps = 0, long inputConsumed = 0)
        => new(
            "invalid_request", string.Empty, false, error, steps,
            inputConsumed, null, null);

    static PietStepResult InvalidStep(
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
        long maxSteps,
        int timeoutMs,
        int maxOutputBytes,
        string? state,
        bool? includeStateSource,
        CancellationToken cancellationToken,
        CancellationToken? timeoutTokenOverride = null)
    {
        // Start the timeout budget before token decoding and parsing
        // so both count against timeoutMs. The parsers check the
        // token per character; the dimension cap bounds the
        // uninterruptible padding step.
        using var timeoutSource = timeoutTokenOverride is null
            ? new CancellationTokenSource(timeoutMs)
            : null;
        var timeoutToken = timeoutTokenOverride ?? timeoutSource!.Token;
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutToken);
        var token = linkedSource.Token;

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
                return Invalid(
                    resolutionError, baseSteps, baseInputConsumed);
            effectiveSource = resolution.Source!;
            pietPlusPlus = resolution.PietPlusPlus;
            effectiveIncludeStateSource = resolution.IncludeStateSource;
        }
        if (!HasAcceptableDimensions(effectiveSource, pietPlusPlus))
        {
            return Invalid(
                $"source expands to more than {MaxCodels} codels (width x height after row padding).",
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
            return Invalid(
                "The state token dimensions do not match the source.",
                baseSteps, baseInputConsumed);
        }

        // maxSteps is this call's budget on top of the cumulative
        // base; the decode-side headroom keeps the sum in range.
        var context = tokenData is null
            ? new PietContext(
                program,
                pietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet)
                { MaxSteps = baseSteps + maxSteps }
            : new PietContext(
                program,
                pietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet,
                tokenData.Resume)
                { MaxSteps = baseSteps + maxSteps };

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
                    inputClosed: inputConsumed - baseInputConsumed
                        >= input.Length,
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
        var outputBytes = 0;
        var truncated = false;
        string status;
        string? error = null;

        var inputIndex = 0;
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
                                baseInputConsumed + inputIndex,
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
                                baseInputConsumed + inputIndex,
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
            baseInputConsumed + inputIndex, error);
    }

    // piet_run's output_limit keeps the fitting prefix of the
    // incomplete step's output, so a token for the previous step
    // boundary would re-produce that prefix on resume and duplicate
    // it. piet_step rolls the incomplete output back instead, so
    // its output_limit token is resumable.
    const string OutputLimitTokenReason =
        "No state token is issued for an output_limit stop in " +
        "piet_run, because outputText already contains a prefix of " +
        "the incomplete step's output and resuming would duplicate " +
        "it. Re-run with a larger maxOutputBytes, or use piet_step, " +
        "whose output_limit state token is resumable.";

    // Parses the source, reporting parse_error / timeout (during
    // parsing) as a status instead of throwing. Caller cancellation
    // propagates.
    internal static (PietProgram? Program, string? Status, string? Error) TryParseProgram(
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
        int timeoutMs,
        int maxOutputBytes,
        CancellationToken cancellationToken,
        CancellationToken? timeoutTokenOverride = null)
    {
        // Start the timeout budget before token decoding and parsing
        // so both count against timeoutMs.
        using var timeoutSource = timeoutTokenOverride is null
            ? new CancellationTokenSource(timeoutMs)
            : null;
        var timeoutToken = timeoutTokenOverride ?? timeoutSource!.Token;
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutToken);
        var token = linkedSource.Token;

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
            requestedSteps = Math.Clamp(steps ?? DefaultSteps, 0, MaxStepsCap);
        }
        else
        {
            var advance = Math.Clamp(
                advanceSteps ?? DefaultAdvanceSteps, 0, MaxStepsCap);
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
            requestedSteps = baseSteps + advance;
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
        if (!HasAcceptableDimensions(effectiveSource, pietPlusPlus))
        {
            return InvalidStep(
                $"source expands to more than {MaxCodels} codels (width x height after row padding).",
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

        var context = tokenData is null
            ? new PietContext(
                program,
                pietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet)
            : new PietContext(
                program,
                pietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet,
                tokenData.Resume);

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
                    effectiveInputClosed
                        && inputConsumed - baseInputConsumed
                            >= input.Length,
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
        var outputBytes = 0;
        var truncated = false;
        var completedSteps = baseSteps;
        var inputIndex = 0;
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
                            baseInputConsumed + inputIndex, null, null);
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
                                truncated, baseInputConsumed + inputIndex,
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
                                    truncated, baseInputConsumed + inputIndex,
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
                                truncated, baseInputConsumed + inputIndex,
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
                                truncated, baseInputConsumed + inputIndex,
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
                                truncated, baseInputConsumed + inputIndex,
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
            baseInputConsumed + inputIndex, null, error);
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
                "issued for this state. Continue with the re-execution form " +
                "(source plus a larger steps total) instead.");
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
        "Continue with the re-execution form (source plus a larger " +
        "steps total), or retry with includeStateSource set to false " +
        "if the source is large.";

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
    internal static bool HasAcceptableDimensions(string source, bool pietPlusPlus)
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
