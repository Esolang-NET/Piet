using Esolang.Piet.Parser;

namespace Esolang.Piet.Processor;

/// <summary>
/// One value on a Piet stack as reported by
/// <see cref="PietContext.CaptureState"/>: either an integer or, in
/// Piet++, a nested stack of further values. Standard Piet stacks
/// contain integers only.
/// </summary>
public sealed class PietStackValue
{
    readonly IReadOnlyList<PietStackValue>? stack;

    /// <summary>
    /// Initializes an integer stack value.
    /// </summary>
    /// <param name="intValue">The integer value.</param>
    public PietStackValue(int intValue) => IntValue = intValue;

    /// <summary>
    /// Initializes a nested-stack value (Piet++).
    /// </summary>
    /// <param name="stack">The nested stack, bottom element first.</param>
    public PietStackValue(IReadOnlyList<PietStackValue> stack)
        => this.stack = stack ?? throw new ArgumentNullException(nameof(stack));

    /// <summary>Whether this value is a nested stack rather than an integer.</summary>
    public bool IsStack => stack is not null;

    /// <summary>
    /// The integer value. Meaningful only when <see cref="IsStack"/> is
    /// <see langword="false"/>; zero for a nested stack.
    /// </summary>
    public int IntValue { get; }

    /// <summary>
    /// The nested stack, bottom element first, or <see langword="null"/>
    /// when this value is an integer.
    /// </summary>
    public IReadOnlyList<PietStackValue>? Stack => stack;
}

/// <summary>
/// Description of one completed Piet step: the command a color
/// transition executed (if any) and the move it made.
/// </summary>
/// <param name="Command">
/// Command name (for example <c>push</c> or <c>out-char</c> in standard
/// Piet, <c>push-stack</c> or <c>down</c> in Piet++), or
/// <see langword="null"/> for a transition that executes no command:
/// sliding through white codels, leaving a white block, or leaving the
/// black block a program may start in.
/// </param>
/// <param name="FromColor">Color of the block the step left.</param>
/// <param name="ToColor">
/// Color of the block the step entered. For a white slide this is the
/// color the slide landed on, not white.
/// </param>
/// <param name="BlockSize">
/// Number of codels in the block the step left (the value a
/// <c>push</c> command pushes).
/// </param>
/// <param name="FromX">Interpreter x position before the step.</param>
/// <param name="FromY">Interpreter y position before the step.</param>
/// <param name="ToX">Interpreter x position after the step.</param>
/// <param name="ToY">Interpreter y position after the step.</param>
/// <remarks>
/// In Piet++ the colors are the raw Piet++ color indices (0-63) cast to
/// <see cref="PietColor"/>: 0 is black and 63 is white, and the other
/// values do not correspond to the named standard Piet colors.
/// </remarks>
public sealed record PietStepInfo(
    string? Command,
    PietColor FromColor,
    PietColor ToColor,
    int BlockSize,
    int FromX,
    int FromY,
    int ToX,
    int ToY);

/// <summary>
/// Snapshot of the interpreter state at a step boundary, as returned by
/// <see cref="PietContext.CaptureState"/>.
/// </summary>
/// <param name="X">Interpreter x position (a codel of the current block).</param>
/// <param name="Y">Interpreter y position (a codel of the current block).</param>
/// <param name="DirectionPointer">
/// Direction pointer: 0 = right, 1 = down, 2 = left, 3 = up.
/// </param>
/// <param name="CodelChooser">Codel chooser: 0 = left, 1 = right.</param>
/// <param name="BlockColor">
/// Color of the block at the current position. In Piet++ this is the
/// raw color index (0-63) cast to <see cref="PietColor"/> (0 = black,
/// 63 = white). <see cref="PietColor.Black"/> for an empty program.
/// </param>
/// <param name="BlockSize">
/// Number of codels in the block at the current position; zero for an
/// empty program.
/// </param>
/// <param name="Stack">
/// Current stack, bottom element first. In Piet++ this is the stack
/// currently navigated into; parent stacks are not included (see
/// <paramref name="ParentStackDepth"/>).
/// </param>
/// <param name="ParentStackDepth">
/// Piet++ navigation depth: how many parent stacks enclose the current
/// stack. Always zero in standard Piet.
/// </param>
/// <param name="LastStep">
/// The most recently completed step, or <see langword="null"/> before
/// the first step completes.
/// </param>
public sealed record PietStateSnapshot(
    int X,
    int Y,
    int DirectionPointer,
    int CodelChooser,
    PietColor BlockColor,
    int BlockSize,
    IReadOnlyList<PietStackValue> Stack,
    int ParentStackDepth,
    PietStepInfo? LastStep);
