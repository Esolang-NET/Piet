using Esolang.Piet.Parser;

namespace Esolang.Piet.Processor;

/// <summary>
/// Execution context for a Piet program: the program and language variant
/// to execute, the execution settings (currently the step limit), and the
/// result of the most recent run (<see cref="Steps"/>,
/// <see cref="LastStep"/>, and the state <see cref="CaptureState"/>
/// reports).
/// </summary>
/// <remarks>
/// The context is the unit a <see cref="PietProcessor"/> executes. The
/// interpreter state itself stays inside the processor run, but the
/// processor records the state at every completed step boundary into
/// the context, so <see cref="CaptureState"/> can report it while a run
/// is suspended at an I/O event or after it ends.
/// <see cref="MaxSteps"/> defaults to <see langword="null"/> (unlimited),
/// preserving the historical behavior. Hosts that run untrusted programs
/// (such as an MCP server) should set it so a program that never
/// terminates is stopped deterministically instead of only by a
/// wall-clock timeout.
/// One context must not be shared by concurrent runs; a second concurrent
/// run on the same context throws <see cref="InvalidOperationException"/>.
/// </remarks>
public sealed class PietContext
{
    long? maxSteps;
    int running;

    // Interpreter state at the most recently completed step boundary,
    // recorded by the processor after every step (and at the trapped
    // state that ends a program). The stack is held by reference and
    // only copied when CaptureState converts it, so recording a
    // boundary does not copy the stack every step. Exactly one of the
    // two stack references is set during a run, depending on the
    // language; both are null before the first step completes.
    int stateX;
    int stateY;
    int stateDirectionPointer;
    int stateCodelChooser;
    List<int>? stateStack;
    List<PietPlusPlusValue>? stateNestedStack;
    int stateParentStackDepth;

    /// <summary>
    /// Initializes a context for the given program and language variant.
    /// </summary>
    /// <param name="program">The parsed Piet program.</param>
    /// <param name="language">The language variant to execute.</param>
    public PietContext(PietProgram program, LanguageType language = LanguageType.Piet)
    {
        Program = program;
        Language = language;
    }

    /// <summary>The parsed Piet program to execute.</summary>
    public PietProgram Program { get; }

    /// <summary>The language variant to execute.</summary>
    public LanguageType Language { get; }

    /// <summary>
    /// Maximum number of steps the program may execute.
    /// <see langword="null"/> (the default) is unlimited. Attempting to
    /// execute a step beyond the limit throws
    /// <see cref="PietStepLimitException"/> before that step's command runs.
    /// </summary>
    /// <remarks>
    /// One step is one successful move of the interpreter from one color
    /// block to the next: a color transition executing a command, leaving
    /// a white block, or sliding through white codels to the next color
    /// block each count as one step. Blocked move attempts
    /// (the direction pointer / codel chooser retries against black codels
    /// or the program edge) do not count: at most eight attempts precede
    /// every move or program termination, so a step limit still guarantees
    /// that execution stops. The final trapped state that ends the program
    /// is not a step.
    /// </remarks>
    public long? MaxSteps
    {
        get => maxSteps;
        init
        {
            if (value is <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(MaxSteps), value, "Step limit must be positive when specified.");
            maxSteps = value;
        }
    }

    /// <summary>
    /// Number of steps executed by the most recent run. Reset to zero when
    /// a run starts; after a run completes, is cancelled, or throws
    /// <see cref="PietStepLimitException"/>, this holds the number of steps
    /// that were executed (equal to <see cref="MaxSteps"/> when the limit
    /// stopped the run). Not meaningful while a run is in progress on
    /// another thread.
    /// </summary>
    public long Steps { get; internal set; }

    /// <summary>
    /// The most recently completed step of the current or most recent
    /// run, or <see langword="null"/> before the first step completes.
    /// Reset to <see langword="null"/> when a run starts. A step that is
    /// still in progress (for example suspended at an input event) is
    /// not reported here until it completes.
    /// </summary>
    public PietStepInfo? LastStep { get; internal set; }

    /// <summary>
    /// Captures the interpreter state at the most recently completed
    /// step boundary: position, direction pointer, codel chooser,
    /// current block color and size, a copy of the current stack, the
    /// Piet++ parent-stack depth, and <see cref="LastStep"/>.
    /// </summary>
    /// <remarks>
    /// Before any run (or before the first step completes) this is the
    /// initial state: position (0, 0), direction pointer right, codel
    /// chooser left, empty stack, and no last step. While a run is
    /// suspended at an I/O event of a step that has not completed yet,
    /// the state of the previous boundary is returned, so the pending
    /// step's effects (including its output pop) are not visible. When
    /// a program ends trapped, the final position and the direction
    /// pointer / codel chooser after the blocked-move retries are
    /// reported. In Piet++, a nested stack that (transitively) contains
    /// itself is expanded only until the repetition, where the repeated
    /// occurrence appears as an empty stack. Not meaningful while a run
    /// is in progress on another thread.
    /// </remarks>
    /// <returns>The state snapshot.</returns>
    public PietStateSnapshot CaptureState()
    {
        var program = Program;
        PietColor blockColor;
        int blockSize;
        if (program.Width <= 0 || program.Height <= 0 || program.Codels.Count == 0)
        {
            blockColor = PietColor.Black;
            blockSize = 0;
        }
        else
        {
            blockColor = program[stateX, stateY];
            blockSize = PietProcessor.FloodFill(
                program.Codels, program.Width, program.Height, stateX, stateY).Count;
        }

        IReadOnlyList<PietStackValue> stack;
        if (stateNestedStack is not null)
            stack = ConvertStack(stateNestedStack, []);
        else if (stateStack is not null)
            stack = [.. stateStack.Select(static value => new PietStackValue(value))];
        else
            stack = [];

        return new PietStateSnapshot(
            stateX,
            stateY,
            stateDirectionPointer,
            stateCodelChooser,
            blockColor,
            blockSize,
            stack,
            stateParentStackDepth,
            LastStep);
    }

    // Converts a Piet++ stack into snapshot values, copying the whole
    // tree. A stack already being converted further up the tree (a
    // stack that contains itself, directly or transitively) is
    // reported as empty instead of recursing forever.
    static IReadOnlyList<PietStackValue> ConvertStack(
        List<PietPlusPlusValue> stack,
        HashSet<List<PietPlusPlusValue>> ancestors)
    {
        if (!ancestors.Add(stack))
            return [];
        var result = new List<PietStackValue>(stack.Count);
        foreach (var value in stack)
        {
            result.Add(value.IsStack
                ? new PietStackValue(ConvertStack(value.Stack!, ancestors))
                : new PietStackValue(value.IntVal));
        }
        ancestors.Remove(stack);
        return result;
    }

    // Resets the recorded boundary state when a run starts, so a
    // reused context reports the initial state until the new run's
    // first step completes.
    internal void ResetRunState()
    {
        Steps = 0;
        LastStep = null;
        stateX = 0;
        stateY = 0;
        stateDirectionPointer = 0;
        stateCodelChooser = 0;
        stateStack = null;
        stateNestedStack = null;
        stateParentStackDepth = 0;
    }

    // Records a completed step boundary (standard Piet).
    internal void UpdateBoundary(
        int x, int y, int directionPointer, int codelChooser,
        List<int> stack, PietStepInfo lastStep)
    {
        stateX = x;
        stateY = y;
        stateDirectionPointer = directionPointer;
        stateCodelChooser = codelChooser;
        stateStack = stack;
        LastStep = lastStep;
    }

    // Records a completed step boundary (Piet++). The current stack is
    // the one navigated into; parentStackDepth counts its enclosing
    // parent stacks.
    internal void UpdateBoundary(
        int x, int y, int directionPointer, int codelChooser,
        List<PietPlusPlusValue> stack, int parentStackDepth, PietStepInfo lastStep)
    {
        stateX = x;
        stateY = y;
        stateDirectionPointer = directionPointer;
        stateCodelChooser = codelChooser;
        stateNestedStack = stack;
        stateParentStackDepth = parentStackDepth;
        LastStep = lastStep;
    }

    // Records the trapped state that ends a program: the position and
    // stack stay at the last boundary, but the direction pointer and
    // codel chooser reflect the blocked-move retries.
    internal void UpdateTrapped(int directionPointer, int codelChooser)
    {
        stateDirectionPointer = directionPointer;
        stateCodelChooser = codelChooser;
    }

    // One context runs at a time: concurrent runs would race on Steps and
    // could bypass MaxSteps, so a second concurrent run is rejected.
    internal bool TryBeginRun() => Interlocked.Exchange(ref running, 1) == 0;

    internal void EndRun() => Volatile.Write(ref running, 0);
}

/// <summary>
/// Thrown when a Piet program attempts to execute a step beyond
/// <see cref="PietContext.MaxSteps"/>. The step that would exceed
/// the limit is not executed, so no output event is produced for it.
/// </summary>
public sealed class PietStepLimitException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance for the given exceeded limit.
    /// </summary>
    /// <param name="limit">The configured <see cref="PietContext.MaxSteps"/> value.</param>
    public PietStepLimitException(long limit)
        : base($"Step limit exceeded (PietContext.MaxSteps = {limit}).")
        => Limit = limit;

    /// <summary>The configured <see cref="PietContext.MaxSteps"/> value.</summary>
    public long Limit { get; }
}
