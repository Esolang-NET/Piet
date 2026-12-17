using Esolang.Piet.Parser;

namespace Esolang.Piet.Processor;

/// <summary>
/// One value in a <see cref="PietResumeStack"/>: either an integer or,
/// in Piet++, a nested stack. Standard Piet stacks contain integers
/// only. The default value is the integer zero.
/// </summary>
public readonly struct PietResumeValue
{
    readonly PietResumeStack? stack;

    /// <summary>
    /// Initializes an integer value.
    /// </summary>
    /// <param name="intValue">The integer value.</param>
    public PietResumeValue(int intValue) => IntValue = intValue;

    /// <summary>
    /// Initializes a nested-stack value (Piet++). The referenced stack
    /// keeps its identity: referencing the same
    /// <see cref="PietResumeStack"/> instance from several places
    /// resumes as one shared stack, exactly as Piet++ execution
    /// shares a duplicated stack.
    /// </summary>
    /// <param name="stack">The nested stack.</param>
    public PietResumeValue(PietResumeStack stack)
        => this.stack = stack ?? throw new ArgumentNullException(nameof(stack));

    /// <summary>Whether this value is a nested stack rather than an integer.</summary>
    public bool IsStack => stack is not null;

    /// <summary>
    /// The integer value. Meaningful only when <see cref="IsStack"/> is
    /// <see langword="false"/>; zero for a nested stack.
    /// </summary>
    public int IntValue { get; }

    /// <summary>
    /// The nested stack, or <see langword="null"/> when this value is
    /// an integer.
    /// </summary>
    public PietResumeStack? Stack => stack;
}

/// <summary>
/// One stack of a resumable Piet state: an ordered list of values,
/// bottom element first. Instances have identity: in Piet++ the same
/// stack can be referenced from several places (a duplicated nested
/// stack, or the current stack also appearing as an element of its
/// parent stack), and resuming preserves that sharing. Piet++
/// execution can even produce a stack that (transitively) contains
/// itself; such a state has no finite resumable form, so
/// <see cref="PietContext.CaptureResumeState"/> refuses it.
/// </summary>
public sealed class PietResumeStack
{
    readonly List<PietResumeValue> values;
    readonly System.Collections.ObjectModel.ReadOnlyCollection<PietResumeValue> readOnlyValues;

    /// <summary>
    /// Initializes a stack from the given values, bottom element
    /// first. The list is copied; later changes to it do not affect
    /// this stack.
    /// </summary>
    /// <param name="values">The stack values, bottom element first.</param>
    public PietResumeStack(IReadOnlyList<PietResumeValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        this.values = [.. values];
        readOnlyValues = this.values.AsReadOnly();
    }

    // Empty shell whose values are filled in afterwards, so graph
    // conversion can create every node before wiring the references
    // between them (including cyclic graphs).
    internal PietResumeStack()
    {
        values = [];
        readOnlyValues = values.AsReadOnly();
    }

    /// <summary>
    /// The stack values, bottom element first. Read-only: the
    /// underlying list is never exposed mutably, so a constructed or
    /// captured state cannot be changed through this property.
    /// </summary>
    public IReadOnlyList<PietResumeValue> Values => readOnlyValues;

    internal List<PietResumeValue> MutableValues => values;
}

/// <summary>
/// A complete, resumable Piet interpreter state at a step boundary:
/// position, direction pointer, codel chooser, the completed-step
/// count, the current stack in full, and (Piet++) the parent stacks
/// enclosing it. Unlike the bounded display snapshot returned by
/// <see cref="PietContext.CaptureState"/>, nothing is truncated, so
/// execution can continue from exactly this state by passing it to
/// the <see cref="PietContext(PietProgram, LanguageType, PietResumeState)"/>
/// constructor. Obtain one from
/// <see cref="PietContext.CaptureResumeState"/>, or construct one
/// directly to start execution from an arbitrary state.
/// </summary>
public sealed class PietResumeState
{
    /// <summary>
    /// Initializes a resumable state.
    /// </summary>
    /// <param name="x">Interpreter x position (a codel of the current block), 0-based from the left.</param>
    /// <param name="y">Interpreter y position (a codel of the current block), 0-based from the top.</param>
    /// <param name="directionPointer">Direction pointer: 0 = right, 1 = down, 2 = left, 3 = up.</param>
    /// <param name="codelChooser">Codel chooser: 0 = left, 1 = right.</param>
    /// <param name="steps">Completed-step count this state was reached at; a resumed run counts further steps from here.</param>
    /// <param name="stack">The current stack in full.</param>
    /// <param name="parentStacks">
    /// Piet++ parent stacks enclosing <paramref name="stack"/>,
    /// outermost (root) first and the immediate parent last;
    /// <see langword="null"/> or empty when there are none. In a state
    /// captured from execution the current stack also appears as an
    /// element of its immediate parent (the element navigation
    /// descended into), and each parent likewise appears in its own
    /// parent; preserving those references keeps the resumed
    /// navigation behavior identical.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A position is negative, the direction pointer or codel chooser
    /// is out of range, or the step count is negative.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="stack"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// A parent stack is <see langword="null"/>.
    /// </exception>
    public PietResumeState(
        int x,
        int y,
        int directionPointer,
        int codelChooser,
        long steps,
        PietResumeStack stack,
        IReadOnlyList<PietResumeStack>? parentStacks = null)
    {
        if (x < 0)
            throw new ArgumentOutOfRangeException(
                nameof(x), x, "Position must not be negative.");
        if (y < 0)
            throw new ArgumentOutOfRangeException(
                nameof(y), y, "Position must not be negative.");
        if (directionPointer is < 0 or > 3)
            throw new ArgumentOutOfRangeException(
                nameof(directionPointer), directionPointer,
                "Direction pointer must be between 0 and 3.");
        if (codelChooser is < 0 or > 1)
            throw new ArgumentOutOfRangeException(
                nameof(codelChooser), codelChooser,
                "Codel chooser must be 0 or 1.");
        if (steps < 0)
            throw new ArgumentOutOfRangeException(
                nameof(steps), steps, "Step count must not be negative.");
        ArgumentNullException.ThrowIfNull(stack);
        if (parentStacks is not null && parentStacks.Any(static parent => parent is null))
            throw new ArgumentException(
                "Parent stacks must not contain null.", nameof(parentStacks));

        X = x;
        Y = y;
        DirectionPointer = directionPointer;
        CodelChooser = codelChooser;
        Steps = steps;
        Stack = stack;
        ParentStacks = parentStacks is null
            ? []
            : Array.AsReadOnly([.. parentStacks]);
    }

    /// <summary>Interpreter x position, 0-based from the left.</summary>
    public int X { get; }

    /// <summary>Interpreter y position, 0-based from the top.</summary>
    public int Y { get; }

    /// <summary>Direction pointer: 0 = right, 1 = down, 2 = left, 3 = up.</summary>
    public int DirectionPointer { get; }

    /// <summary>Codel chooser: 0 = left, 1 = right.</summary>
    public int CodelChooser { get; }

    /// <summary>
    /// Completed-step count this state was reached at. A resumed run
    /// reports cumulative step counts starting from this value, and
    /// <see cref="PietContext.MaxSteps"/> is compared against the
    /// cumulative count.
    /// </summary>
    public long Steps { get; }

    /// <summary>The current stack in full.</summary>
    public PietResumeStack Stack { get; }

    /// <summary>
    /// Piet++ parent stacks enclosing <see cref="Stack"/>, outermost
    /// (root) first and the immediate parent last. Empty in standard
    /// Piet and at the Piet++ root stack.
    /// </summary>
    public IReadOnlyList<PietResumeStack> ParentStacks { get; }
}

/// <summary>
/// Converts between the executor's live stack lists and
/// <see cref="PietResumeState"/> graphs, preserving stack identity
/// (sharing) in both directions. All traversals are iterative, so
/// arbitrarily deep nesting cannot overflow the call stack.
/// </summary>
static class PietResumeGraph
{
    // Captures a standard Piet stack (integers only, never cyclic).
    internal static PietResumeState CaptureStandard(
        int x, int y, int directionPointer, int codelChooser, long steps,
        List<int> stack)
        => new(
            x, y, directionPointer, codelChooser, steps,
            new PietResumeStack(
                [.. stack.Select(static value => new PietResumeValue(value))]));

    // Captures a Piet++ state. Returns null when a stack (transitively)
    // contains itself: a cyclic graph has no finite tree/graph-table
    // form the caller could serialize, so capturing is refused rather
    // than truncated. Shared (acyclic) stacks keep their identity.
    internal static PietResumeState? TryCapture(
        int x, int y, int directionPointer, int codelChooser, long steps,
        List<PietPlusPlusValue> current,
        IReadOnlyList<List<PietPlusPlusValue>> parents)
    {
        var shells = new Dictionary<List<PietPlusPlusValue>, PietResumeStack>();
        var visiting = new HashSet<List<PietPlusPlusValue>>();
        var done = new HashSet<List<PietPlusPlusValue>>();

        foreach (var root in parents.Append(current))
        {
            if (done.Contains(root))
                continue;
            // Iterative DFS; a frame is (list, next element index).
            var frames = new Stack<(List<PietPlusPlusValue> List, int Next)>();
            visiting.Add(root);
            shells[root] = new PietResumeStack();
            frames.Push((root, 0));
            while (frames.Count > 0)
            {
                var (list, next) = frames.Pop();
                if (next >= list.Count)
                {
                    visiting.Remove(list);
                    done.Add(list);
                    continue;
                }
                frames.Push((list, next + 1));
                var value = list[next];
                if (!value.IsStack)
                    continue;
                var child = value.Stack!;
                if (visiting.Contains(child))
                    return null;
                if (done.Contains(child))
                    continue;
                visiting.Add(child);
                shells[child] = new PietResumeStack();
                frames.Push((child, 0));
            }
        }

        foreach (var (list, shell) in shells)
        {
            foreach (var value in list)
            {
                shell.MutableValues.Add(value.IsStack
                    ? new PietResumeValue(shells[value.Stack!])
                    : new PietResumeValue(value.IntVal));
            }
        }

        return new PietResumeState(
            x, y, directionPointer, codelChooser, steps,
            shells[current],
            [.. parents.Select(parent => shells[parent])]);
    }

    // Materializes a standard Piet stack. The caller has validated
    // that the state holds integers only and no parent stacks.
    internal static List<int> MaterializeStandard(PietResumeState state)
        => [.. state.Stack.Values.Select(static value => value.IntValue)];

    // Materializes a Piet++ state into live lists, preserving stack
    // identity (including cycles, which execution handles). The
    // returned parent list is outermost first, ready to be used as
    // the executor's navigation stack.
    internal static (List<PietPlusPlusValue> Current, List<List<PietPlusPlusValue>> Parents)
        Materialize(PietResumeState state)
    {
        var lists = new Dictionary<PietResumeStack, List<PietPlusPlusValue>>();
        var pending = new Stack<PietResumeStack>();
        foreach (var root in state.ParentStacks.Append(state.Stack))
        {
            if (lists.TryAdd(root, []))
                pending.Push(root);
        }
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            foreach (var value in node.Values)
            {
                if (value.IsStack && lists.TryAdd(value.Stack!, []))
                    pending.Push(value.Stack!);
            }
        }

        foreach (var (node, list) in lists)
        {
            foreach (var value in node.Values)
            {
                list.Add(value.IsStack
                    ? PietPlusPlusValue.FromStack(lists[value.Stack!])
                    : PietPlusPlusValue.FromInt(value.IntValue));
            }
        }

        return (
            lists[state.Stack],
            [.. state.ParentStacks.Select(parent => lists[parent])]);
    }
}
