using Esolang.Piet.Parser;
using Esolang.Processor;

namespace Esolang.Piet.Processor;

/// <summary>
/// Execution context for a Piet program: the program and language variant
/// to execute, the execution settings (currently the step limit), and the
/// result of the most recent run (<see cref="Steps"/>).
/// </summary>
/// <remarks>
/// The context is the unit a <see cref="PietProcessor"/> executes. It
/// currently carries settings and results only; the interpreter state
/// itself stays inside the processor run. Keeping program, settings, and
/// results together in one object leaves room to move execution state
/// into the context later (for example to suspend and resume a run)
/// without changing how callers construct a processor.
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
    /// Whether to emit an <see cref="IOEvent.StepEvent"/> after each
    /// executed step. Defaults to <see langword="false"/>, preserving
    /// the historical event stream of I/O events only.
    /// </summary>
    /// <remarks>
    /// When enabled, a step event follows any I/O events produced by
    /// the step it marks, and its
    /// <see cref="IOEvent.StepEvent.Steps"/> value is the number of
    /// steps executed so far (the same value as <see cref="Steps"/>
    /// at that point). The step that would exceed
    /// <see cref="MaxSteps"/> is not executed and produces no step
    /// event, so the last step event of a limit-stopped run carries
    /// <see cref="MaxSteps"/>. If enumeration is cancelled or
    /// disposed mid-step (for example right after an I/O event of
    /// that step), the step event for the in-progress step may not
    /// be delivered even though <see cref="Steps"/> already counts
    /// it. Enabling this adds one event per step
    /// to the stream; consumers that only handle I/O events should
    /// leave it disabled.
    /// </remarks>
    public bool EmitStepEvents { get; init; }

    /// <summary>
    /// Number of steps executed by the most recent run. Reset to zero when
    /// a run starts; after a run completes, is cancelled, or throws
    /// <see cref="PietStepLimitException"/>, this holds the number of steps
    /// that were executed (equal to <see cref="MaxSteps"/> when the limit
    /// stopped the run). Not meaningful while a run is in progress on
    /// another thread.
    /// </summary>
    public long Steps { get; internal set; }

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
