using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Esolang.Piet.Interpreter.Step;

/// <summary>
/// Structured result of a single run execution: a <c>piet_run</c> MCP
/// tool call or the <c>dotnet-piet</c> root command's limited form
/// (its <c>--json</c> output).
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
/// reported by <c>piet_step</c> / <c>dotnet-piet step</c>.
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
/// Structured result of a single step execution: a <c>piet_step</c> MCP
/// tool call or the <c>dotnet-piet step</c> command (its <c>--json</c>
/// output).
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
