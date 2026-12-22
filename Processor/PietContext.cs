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
/// A context can also resume from a <see cref="PietResumeState"/>
/// captured by <see cref="CaptureResumeState"/> (see the constructor
/// taking an initial state), in which case step counting continues
/// cumulatively from that state.
/// </remarks>
public sealed class PietContext
{
    long? maxSteps;
    int running;
    // Whether the boundary fields still hold the constructor-seeded
    // initial state untouched by a run, so the first run can adopt
    // those lists instead of materializing the state a second time.
    bool initialSeeded;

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
    // Live Piet++ navigation list (outermost parent first) shared
    // with the executor, plus the parent depth at the recorded
    // boundary. The depth is snapshotted separately because the list
    // itself keeps changing as execution navigates; at any point
    // where CaptureState / CaptureResumeState can observe a boundary
    // (suspended at an I/O event, or after the run), the first
    // stateParentStackDepth entries are exactly the boundary's
    // parents, since an I/O step never navigates.
    List<List<PietPlusPlusValue>>? stateParentStacks;
    int stateParentStackDepth;

    // Flood-fill scratch for CaptureState's block-size count,
    // allocated on first use and reused by later snapshots so
    // capturing state per step does not allocate program-sized
    // arrays each time. Separate from the run's own scratch, so a
    // snapshot taken while a run is suspended cannot disturb the
    // run's fill.
    FloodFillScratch? captureScratch;

    /// <summary>
    /// Initializes a context for the given program and language variant.
    /// </summary>
    /// <param name="program">The parsed Piet program.</param>
    /// <param name="language">The language variant to execute.</param>
    public PietContext(PietProgram program, LanguageType language = LanguageType.Piet)
    {
        ValidateLanguage(language);
        Program = program;
        Language = language;
    }

    static void ValidateLanguage(LanguageType language)
    {
        if (language is not (LanguageType.Piet or LanguageType.PietPlusPlus))
            throw new ArgumentOutOfRangeException(
                nameof(language), language, "Unknown language variant.");
    }

    /// <summary>
    /// Initializes a context that resumes execution from a previously
    /// captured (or directly constructed) state instead of the
    /// initial state. Step counting continues from
    /// <see cref="PietResumeState.Steps"/>, so
    /// <see cref="Steps"/> and step events report cumulative counts
    /// and <see cref="MaxSteps"/> is compared against the cumulative
    /// count. Before the first step completes,
    /// <see cref="CaptureState"/> and
    /// <see cref="CaptureResumeState"/> report this initial state
    /// (with no last step). Re-running the context resumes from the
    /// same state again; the state object itself is never mutated.
    /// </summary>
    /// <param name="program">The parsed Piet program.</param>
    /// <param name="language">The language variant to execute.</param>
    /// <param name="initialState">The state to resume from.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="program"/> or <paramref name="initialState"/>
    /// is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The state's position is outside the program, or the language
    /// is standard Piet but the state holds nested stacks or parent
    /// stacks.
    /// </exception>
    public PietContext(
        PietProgram program, LanguageType language, PietResumeState initialState)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(initialState);
        ValidateLanguage(language);
        if (initialState.X >= program.Width || initialState.Y >= program.Height)
            throw new ArgumentException(
                "The initial state's position is outside the program.",
                nameof(initialState));
        if (language == LanguageType.Piet
            && (initialState.ParentStacks.Count > 0
                || initialState.Stack.Values.Any(static value => value.IsStack)))
            throw new ArgumentException(
                "A standard Piet state must not hold nested stacks or parent stacks.",
                nameof(initialState));

        Program = program;
        Language = language;
        InitialState = initialState;
        SeedFromInitialState();
    }

    /// <summary>
    /// The state execution resumes from, or <see langword="null"/>
    /// when execution starts from the initial state.
    /// </summary>
    public PietResumeState? InitialState { get; }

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
    /// Number of completed steps of the most recent run. Reset when a
    /// run starts (to zero, or to <see cref="InitialState"/>'s step
    /// count when resuming) and incremented when a step completes, at the
    /// same boundary <see cref="LastStep"/> and
    /// <see cref="CaptureState"/> report, so a step still in progress
    /// (suspended at an I/O event, or stopped by an exception such as a
    /// divide overflow) is not counted. After a run completes, is
    /// cancelled, or throws <see cref="PietStepLimitException"/>, this
    /// holds the number of completed steps (equal to
    /// <see cref="MaxSteps"/> when the limit stopped the run). Not
    /// meaningful while a run is in progress on another thread.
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
    /// Piet++ parent-stack depth, and <see cref="LastStep"/>. The
    /// optional limits bound how much of the stack is copied; the
    /// defaults copy the whole stack.
    /// </summary>
    /// <param name="maxTopLevelElements">
    /// Maximum number of top-level stack elements to copy, keeping the
    /// top of the stack. The full top-level count is always reported
    /// as <see cref="PietStateSnapshot.StackDepth"/>.
    /// </param>
    /// <param name="maxNodes">
    /// Maximum total number of stack values to copy, counting each
    /// integer and each nested stack as one node (the top-level stack
    /// itself is not counted). The budget is allocated from the top of
    /// the stack downward, depth-first: the top element and,
    /// recursively, the top of its nested stack are kept first, and
    /// lower elements are omitted once the budget is exhausted.
    /// </param>
    /// <param name="maxDepth">
    /// Maximum nesting depth of copied values: top-level values are at
    /// depth 1, values inside a top-level nested stack at depth 2, and
    /// so on. A nested stack at the limit is copied as an empty stack.
    /// Zero copies no elements.
    /// </param>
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
    /// occurrence appears as an empty stack. The limits are applied
    /// while converting, so no more than
    /// <paramref name="maxNodes"/> values are ever materialized, and
    /// the conversion is iterative, so arbitrarily deep nesting cannot
    /// overflow the call stack. Any element omitted by the limits, and
    /// any depth or repetition cut-off, sets
    /// <see cref="PietStateSnapshot.StackTruncated"/>. Not meaningful
    /// while a run is in progress on another thread.
    /// </remarks>
    /// <returns>The state snapshot.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A limit is negative.
    /// </exception>
    public PietStateSnapshot CaptureState(
        int maxTopLevelElements = int.MaxValue,
        int maxNodes = int.MaxValue,
        int maxDepth = int.MaxValue)
    {
        if (maxTopLevelElements < 0)
            throw new ArgumentOutOfRangeException(
                nameof(maxTopLevelElements), maxTopLevelElements,
                "Stack element limit must not be negative.");
        if (maxNodes < 0)
            throw new ArgumentOutOfRangeException(
                nameof(maxNodes), maxNodes,
                "Stack node limit must not be negative.");
        if (maxDepth < 0)
            throw new ArgumentOutOfRangeException(
                nameof(maxDepth), maxDepth,
                "Stack depth limit must not be negative.");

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
            captureScratch ??= new FloodFillScratch(program.Width, program.Height);
            blockSize = captureScratch.FloodFill(
                program.Codels, program.Width, program.Height, stateX, stateY);
        }

        IReadOnlyList<PietStackValue> stack;
        int stackDepth;
        bool stackTruncated;
        if (stateNestedStack is not null)
            (stack, stackDepth, stackTruncated) = ConvertStack(
                stateNestedStack, maxTopLevelElements, maxNodes, maxDepth);
        else if (stateStack is not null)
            (stack, stackDepth, stackTruncated) = ConvertStack(
                stateStack, maxTopLevelElements, maxNodes, maxDepth);
        else
            (stack, stackDepth, stackTruncated) =
                (Array.Empty<PietStackValue>(), 0, false);

        return new PietStateSnapshot(
            stateX,
            stateY,
            stateDirectionPointer,
            stateCodelChooser,
            blockColor,
            blockSize,
            stack,
            stateParentStackDepth,
            LastStep,
            stackDepth,
            stackTruncated);
    }

    /// <summary>
    /// Captures the complete interpreter state at the most recently
    /// completed step boundary, without truncation, so execution can
    /// later resume from exactly this state (see the
    /// <see cref="PietContext(PietProgram, LanguageType, PietResumeState)"/>
    /// constructor). This is the resumable counterpart of the bounded
    /// display snapshot <see cref="CaptureState"/> returns: the full
    /// current stack and, in Piet++, every parent stack are included,
    /// with shared stacks keeping their identity.
    /// </summary>
    /// <remarks>
    /// Before any run (or before the first step completes) this is
    /// the initial state, or the <see cref="InitialState"/> when one
    /// was supplied. While a run is suspended at an I/O event of a
    /// step that has not completed yet, the state of the previous
    /// boundary is returned. When a program ends trapped, the final
    /// position and direction pointer / codel chooser are captured;
    /// resuming from that state traps again immediately. In Piet++,
    /// a stack that (transitively) contains itself has no finite
    /// resumable form, so capturing such a state returns
    /// <see langword="null"/> instead of a truncated state. Not
    /// meaningful while a run is in progress on another thread.
    /// </remarks>
    /// <returns>
    /// The resumable state, or <see langword="null"/> when a Piet++
    /// stack contains itself.
    /// </returns>
    public PietResumeState? CaptureResumeState()
    {
        if (Language == LanguageType.PietPlusPlus)
        {
            return PietResumeGraph.TryCapture(
                stateX, stateY, stateDirectionPointer, stateCodelChooser,
                Steps,
                stateNestedStack ?? [],
                stateParentStacks is null
                    ? []
                    : stateParentStacks.GetRange(0, stateParentStackDepth));
        }
        return PietResumeGraph.CaptureStandard(
            stateX, stateY, stateDirectionPointer, stateCodelChooser,
            Steps, stateStack ?? []);
    }

    // Converts a standard Piet stack into snapshot values, keeping the
    // top elements within the limits (every integer is one node at
    // depth 1).
    static (IReadOnlyList<PietStackValue> Stack, int Depth, bool Truncated) ConvertStack(
        List<int> stack, int maxTopLevelElements, int maxNodes, int maxDepth)
    {
        var included = maxDepth == 0
            ? 0
            : Math.Min(stack.Count, Math.Min(maxTopLevelElements, maxNodes));
        var result = new List<PietStackValue>(included);
        for (var i = stack.Count - included; i < stack.Count; i++)
            result.Add(new PietStackValue(stack[i]));
        return (result, stack.Count, included < stack.Count);
    }

    // Converts a Piet++ stack into snapshot values, iteratively (an
    // explicit frame stack instead of recursion, so arbitrarily deep
    // nesting cannot overflow the call stack) and applying the limits
    // while converting, so no more than maxNodes values are ever
    // materialized. The node budget is allocated from the top of the
    // stack downward, depth-first. A stack already being converted
    // further up the tree (a stack that contains itself, directly or
    // transitively) is reported as empty instead of expanding forever;
    // the same empty form is used for a nested stack at the depth
    // limit. Both cut-offs, and any element omitted by the limits, set
    // the truncated flag.
    static (IReadOnlyList<PietStackValue> Stack, int Depth, bool Truncated) ConvertStack(
        List<PietPlusPlusValue> stack,
        int maxTopLevelElements,
        int maxNodes,
        int maxDepth)
    {
        if (maxDepth == 0)
            return ([], stack.Count, stack.Count > 0);

        var budget = maxNodes;
        var ancestors = new HashSet<List<PietPlusPlusValue>> { stack };
        var frames = new Stack<ConvertFrame>();
        var lowerBound = Math.Max(0, stack.Count - maxTopLevelElements);
        var truncated = lowerBound > 0;
        frames.Push(new ConvertFrame(stack, lowerBound, elementDepth: 1));

        IReadOnlyList<PietStackValue> result = [];
        while (frames.Count > 0)
        {
            var frame = frames.Peek();
            if (frame.NextIndex < frame.LowerBound)
            {
                frames.Pop();
                ancestors.Remove(frame.Source);
                frame.Result.Reverse();
                if (frames.Count == 0)
                    result = frame.Result;
                else
                    frames.Peek().Result.Add(new PietStackValue(frame.Result));
                continue;
            }

            if (budget == 0)
            {
                // Budget exhausted: omit every remaining element
                // without scanning them, unwinding the partial
                // (top-first) results collected so far.
                truncated = true;
                while (frames.Count > 0)
                {
                    var partial = frames.Pop();
                    partial.Result.Reverse();
                    if (frames.Count == 0)
                        result = partial.Result;
                    else
                        frames.Peek().Result.Add(new PietStackValue(partial.Result));
                }
                break;
            }

            var value = frame.Source[frame.NextIndex--];
            budget--;
            if (!value.IsStack)
            {
                frame.Result.Add(new PietStackValue(value.IntVal));
            }
            else if (frame.ElementDepth >= maxDepth)
            {
                // The nested stack itself is kept, as an empty stack;
                // its contents would exceed the depth limit.
                if (value.Stack!.Count > 0)
                    truncated = true;
                frame.Result.Add(new PietStackValue([]));
            }
            else if (!ancestors.Add(value.Stack!))
            {
                truncated = true;
                frame.Result.Add(new PietStackValue([]));
            }
            else
            {
                frames.Push(new ConvertFrame(
                    value.Stack!, lowerBound: 0, frame.ElementDepth + 1));
            }
        }

        return (result, stack.Count, truncated);
    }

    // One stack level being converted by ConvertStack: elements are
    // visited from the top (NextIndex descending to LowerBound) and
    // collected top-first in Result, reversed when the level finishes.
    sealed class ConvertFrame(
        List<PietPlusPlusValue> source, int lowerBound, int elementDepth)
    {
        public List<PietPlusPlusValue> Source { get; } = source;
        public int LowerBound { get; } = lowerBound;
        public int ElementDepth { get; } = elementDepth;
        public int NextIndex { get; set; } = source.Count - 1;
        public List<PietStackValue> Result { get; } = [];
    }

    // Resets the recorded boundary state when a run starts, so a
    // reused context reports the initial state until the new run's
    // first step completes.
    internal void ResetRunState()
    {
        if (InitialState is not null)
        {
            if (!initialSeeded)
                SeedFromInitialState();
            // The seeded lists are adopted (and mutated) by this
            // run, so the next run must materialize afresh.
            initialSeeded = false;
            return;
        }
        Steps = 0;
        LastStep = null;
        stateX = 0;
        stateY = 0;
        stateDirectionPointer = 0;
        stateCodelChooser = 0;
        stateStack = null;
        stateNestedStack = null;
        stateParentStacks = null;
        stateParentStackDepth = 0;
    }

    // Seeds the recorded boundary state from InitialState, materializing
    // fresh live stack lists the executor then adopts and mutates. The
    // InitialState object itself is never mutated, so re-running the
    // context resumes from the same state again.
    void SeedFromInitialState()
    {
        initialSeeded = true;
        var initial = InitialState!;
        Steps = initial.Steps;
        LastStep = null;
        stateX = initial.X;
        stateY = initial.Y;
        stateDirectionPointer = initial.DirectionPointer;
        stateCodelChooser = initial.CodelChooser;
        if (Language == LanguageType.PietPlusPlus)
        {
            (stateNestedStack, stateParentStacks) =
                PietResumeGraph.Materialize(initial);
            stateParentStackDepth = stateParentStacks.Count;
            stateStack = null;
        }
        else
        {
            stateStack = PietResumeGraph.MaterializeStandard(initial);
            stateNestedStack = null;
            stateParentStacks = null;
            stateParentStackDepth = 0;
        }
    }

    // Run-start seed for the executors, read after ResetRunState:
    // the boundary fields hold the initial (or resumed) state, and
    // the stack lists are the live lists the executor adopts. Null
    // lists mean a fresh empty stack/navigation list.
    internal int SeedX => stateX;
    internal int SeedY => stateY;
    internal int SeedDirectionPointer => stateDirectionPointer;
    internal int SeedCodelChooser => stateCodelChooser;
    internal List<int>? SeedStack => stateStack;
    internal List<PietPlusPlusValue>? SeedNestedStack => stateNestedStack;
    internal List<List<PietPlusPlusValue>>? SeedParentStacks => stateParentStacks;

    // Records a completed step boundary (standard Piet), counting the
    // step: Steps advances only here, never before the step runs.
    internal void UpdateBoundary(
        int x, int y, int directionPointer, int codelChooser,
        List<int> stack, PietStepInfo lastStep)
    {
        Steps++;
        stateX = x;
        stateY = y;
        stateDirectionPointer = directionPointer;
        stateCodelChooser = codelChooser;
        stateStack = stack;
        LastStep = lastStep;
    }

    // Records a completed step boundary (Piet++), counting the step
    // as in the standard Piet overload. The current stack is the one
    // navigated into; parentStackDepth counts its enclosing parent
    // stacks.
    internal void UpdateBoundary(
        int x, int y, int directionPointer, int codelChooser,
        List<PietPlusPlusValue> stack,
        List<List<PietPlusPlusValue>> parentStacks, PietStepInfo lastStep)
    {
        Steps++;
        stateX = x;
        stateY = y;
        stateDirectionPointer = directionPointer;
        stateCodelChooser = codelChooser;
        stateNestedStack = stack;
        stateParentStacks = parentStacks;
        stateParentStackDepth = parentStacks.Count;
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
