using Esolang.Piet.Parser;
using Esolang.Processor;

namespace Esolang.Piet.Processor.Tests;

public sealed class PietProcessorStateTests
{
    // Builds a two-row program from one-row color blocks. The final
    // block extends into the second row (last three cells) so the
    // interpreter is trapped there and the program terminates.
    static PietProgram RowProgram(params (PietColor Color, int Size)[] blocks)
    {
        var row = blocks
            .SelectMany(static block => Enumerable.Repeat(block.Color, block.Size))
            .ToList();
        var width = row.Count;
        var final = blocks[^1].Color;
        var secondRow = Enumerable.Repeat(PietColor.Black, width - 3)
            .Concat(Enumerable.Repeat(final, 3));
        return new PietProgram(width, 2, [.. row, .. secondRow]);
    }

    // Builds a Piet++ program executing the given commands in order:
    // each step leaves a block of BlockSize codels through a color
    // transition encoding the command, and the final block traps the
    // interpreter. Colors start at index 1 and follow
    // cmd = DG*16 + DR*4 + DB.
    static PietProgram PietPlusPlusProgram(params (int Command, int BlockSize)[] steps)
    {
        var colors = new List<int> { 1 };
        foreach (var (command, _) in steps)
        {
            var current = colors[^1];
            var r = (current >> 4 & 3) + command % 16 / 4;
            var g = (current >> 2 & 3) + command / 16;
            var b = (current & 3) + command % 4;
            var next = r % 4 * 16 + g % 4 * 4 + b % 4;
            if (next is 0 or 63)
                throw new InvalidOperationException("Test program hit black or white.");
            colors.Add(next);
        }
        var blocks = steps
            .Select((step, i) => ((PietColor)colors[i], step.BlockSize))
            .Append(((PietColor)colors[^1], 1))
            .ToArray();
        return RowProgram(blocks);
    }

    static int[] StackInts(PietStateSnapshot snapshot)
        => [.. snapshot.Stack.Select(static value => value.IntValue)];

    static async Task<List<IOEvent>> RunToEndAsync(
        PietProcessor processor, CancellationToken cancellationToken)
    {
        var events = new List<IOEvent>();
        await foreach (var ioEvent in processor
            .RunAsyncEnumerable(emitStepEvents: true, cancellationToken: cancellationToken)
            .ConfigureAwait(false))
            events.Add(ioEvent);
        return events;
    }

    [Test]
    public async Task CaptureState_BeforeRun_ReportsInitialState()
    {
        var program = RowProgram(
            (PietColor.LightRed, 65), (PietColor.Red, 1), (PietColor.LightMagenta, 1));
        var context = new PietContext(program);

        var state = context.CaptureState();

        await Assert.That(state.X).IsEqualTo(0);
        await Assert.That(state.Y).IsEqualTo(0);
        await Assert.That(state.DirectionPointer).IsEqualTo(0);
        await Assert.That(state.CodelChooser).IsEqualTo(0);
        await Assert.That(state.BlockColor).IsEqualTo(PietColor.LightRed);
        await Assert.That(state.BlockSize).IsEqualTo(65);
        await Assert.That(state.Stack).IsEmpty();
        await Assert.That(state.ParentStackDepth).IsEqualTo(0);
        await Assert.That(state.LastStep).IsNull();
        await Assert.That(context.LastStep).IsNull();
    }

    [Test]
    public async Task CaptureState_EmptyProgram_ReportsBlackZeroBlock()
    {
        var context = new PietContext(new PietProgram(0, 0, []));

        var state = context.CaptureState();

        await Assert.That(state.BlockColor).IsEqualTo(PietColor.Black);
        await Assert.That(state.BlockSize).IsEqualTo(0);
        await Assert.That(state.Stack).IsEmpty();
        await Assert.That(state.LastStep).IsNull();
    }

    [Test]
    public async Task PietStackValue_IntNestedAndNull()
    {
        var integer = new PietStackValue(42);
        await Assert.That(integer.IsStack).IsFalse();
        await Assert.That(integer.IntValue).IsEqualTo(42);
        await Assert.That(integer.Stack).IsNull();

        var nested = new PietStackValue([integer]);
        await Assert.That(nested.IsStack).IsTrue();
        await Assert.That(nested.IntValue).IsEqualTo(0);
        await Assert.That(nested.Stack!.Count).IsEqualTo(1);

        var thrown = false;
        try
        {
            _ = new PietStackValue(null!);
        }
        catch (ArgumentNullException)
        {
            thrown = true;
        }
        await Assert.That(thrown).IsTrue();
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_PushThenOutput_Boundaries(CancellationToken CancellationToken)
    {
        var program = RowProgram(
            (PietColor.LightRed, 65), (PietColor.Red, 1), (PietColor.LightMagenta, 1));
        var context = new PietContext(program);
        var processor = new PietProcessor(context);

        await using var enumerator = processor
            .RunAsyncEnumerable(emitStepEvents: true, cancellationToken: CancellationToken)
            .GetAsyncEnumerator(CancellationToken);

        // Step 1: push 65.
        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        await Assert.That(enumerator.Current).IsTypeOf<IOEvent.StepEvent>();
        var state = context.CaptureState();
        await Assert.That(StackInts(state)).IsEquivalentTo((int[])[65]);
        await Assert.That(state.Stack[0].IsStack).IsFalse();
        await Assert.That(state.X).IsEqualTo(65);
        await Assert.That(state.BlockColor).IsEqualTo(PietColor.Red);
        await Assert.That(state.BlockSize).IsEqualTo(1);
        await Assert.That(state.LastStep).IsEqualTo(new PietStepInfo(
            "push", PietColor.LightRed, PietColor.Red, 65, 0, 0, 65, 0));
        await Assert.That(context.LastStep).IsEqualTo(state.LastStep);

        // The output event of step 2 still shows the step 1 boundary:
        // the pop is not visible until the step completes.
        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        await Assert.That(enumerator.Current).IsTypeOf<IOEvent.OutputCharEvent>();
        state = context.CaptureState();
        await Assert.That(StackInts(state)).IsEquivalentTo((int[])[65]);
        await Assert.That(state.LastStep!.Command).IsEqualTo("push");
        // The in-progress output step is not counted yet.
        await Assert.That(context.Steps).IsEqualTo(1);

        // Step 2 completes: out-char, stack empty, trapped in the final
        // block (1 codel in row 1 plus 3 in row 2).
        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        await Assert.That(enumerator.Current).IsTypeOf<IOEvent.StepEvent>();
        state = context.CaptureState();
        await Assert.That(state.Stack).IsEmpty();
        await Assert.That(state.X).IsEqualTo(66);
        await Assert.That(state.BlockColor).IsEqualTo(PietColor.LightMagenta);
        await Assert.That(state.BlockSize).IsEqualTo(4);
        await Assert.That(state.LastStep).IsEqualTo(new PietStepInfo(
            "out-char", PietColor.Red, PietColor.LightMagenta, 1, 65, 0, 66, 0));

        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        await Assert.That(enumerator.Current).IsTypeOf<IOEvent.EndEvent>();
        await Assert.That(await enumerator.MoveNextAsync()).IsFalse();

        // Trapped retries return dp/cc to their boundary values here.
        state = context.CaptureState();
        await Assert.That(state.DirectionPointer).IsEqualTo(0);
        await Assert.That(state.CodelChooser).IsEqualTo(0);
        await Assert.That(context.Steps).IsEqualTo(2);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_StepLimit_KeepsLastBoundary(CancellationToken CancellationToken)
    {
        var program = RowProgram(
            (PietColor.LightRed, 65), (PietColor.Red, 1), (PietColor.LightMagenta, 1));
        var context = new PietContext(program) { MaxSteps = 1 };
        var processor = new PietProcessor(context);

        await Assert.ThrowsAsync<PietStepLimitException>(async () =>
            await RunToEndAsync(processor, CancellationToken));

        var state = context.CaptureState();
        await Assert.That(StackInts(state)).IsEquivalentTo((int[])[65]);
        await Assert.That(state.LastStep!.Command).IsEqualTo("push");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_WhiteSlide_HasNoCommand(CancellationToken CancellationToken)
    {
        var program = RowProgram(
            (PietColor.Red, 1), (PietColor.White, 2), (PietColor.Green, 1));
        var context = new PietContext(program);

        await RunToEndAsync(new PietProcessor(context), CancellationToken);

        var state = context.CaptureState();
        await Assert.That(state.X).IsEqualTo(3);
        await Assert.That(state.BlockColor).IsEqualTo(PietColor.Green);
        await Assert.That(state.LastStep).IsEqualTo(new PietStepInfo(
            null, PietColor.Red, PietColor.Green, 1, 0, 0, 3, 0));
        await Assert.That(context.Steps).IsEqualTo(1);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_WhiteAndBlackStart_HaveNoCommand(CancellationToken CancellationToken)
    {
        var whiteContext = new PietContext(RowProgram(
            (PietColor.White, 1), (PietColor.Red, 1), (PietColor.Green, 1)))
        { MaxSteps = 1 };
        await Assert.ThrowsAsync<PietStepLimitException>(async () =>
            await RunToEndAsync(new PietProcessor(whiteContext), CancellationToken));
        await Assert.That(whiteContext.CaptureState().LastStep).IsEqualTo(
            new PietStepInfo(null, PietColor.White, PietColor.Red, 1, 0, 0, 1, 0));

        var blackContext = new PietContext(RowProgram(
            (PietColor.Black, 1), (PietColor.Red, 1), (PietColor.Green, 1)))
        { MaxSteps = 1 };
        await Assert.ThrowsAsync<PietStepLimitException>(async () =>
            await RunToEndAsync(new PietProcessor(blackContext), CancellationToken));
        await Assert.That(blackContext.CaptureState().LastStep).IsEqualTo(
            new PietStepInfo(null, PietColor.Black, PietColor.Red, 1, 0, 0, 1, 0));
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_FailedWhiteSlide_TrappedRetriesRecorded(
        CancellationToken CancellationToken)
    {
        // The slide into black fails after one retry, which toggles the
        // codel chooser; the trapped state records that.
        var program = new PietProgram(3, 1,
            [PietColor.Red, PietColor.White, PietColor.Black]);
        var context = new PietContext(program);

        await RunToEndAsync(new PietProcessor(context), CancellationToken);

        var state = context.CaptureState();
        await Assert.That(state.X).IsEqualTo(0);
        await Assert.That(state.DirectionPointer).IsEqualTo(0);
        await Assert.That(state.CodelChooser).IsEqualTo(1);
        await Assert.That(state.LastStep).IsNull();
        await Assert.That(context.Steps).IsEqualTo(0);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_InputYield_ShowsPreviousBoundary(
        CancellationToken CancellationToken)
    {
        // LightRed -> LightMagenta below is in-char, reached only after
        // blocked-move retries (cc toggles, then dp turns down). During
        // the input yield the boundary is still the initial state.
        var program = new PietProgram(2, 2,
            [PietColor.LightRed, PietColor.Black,
             PietColor.LightMagenta, PietColor.Black]);
        var context = new PietContext(program);
        var processor = new PietProcessor(context);

        await using var enumerator = processor
            .RunAsyncEnumerable(emitStepEvents: true, cancellationToken: CancellationToken)
            .GetAsyncEnumerator(CancellationToken);

        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        var input = (IOEvent.InputCharEvent)enumerator.Current;
        var state = context.CaptureState();
        await Assert.That(state.X).IsEqualTo(0);
        await Assert.That(state.Y).IsEqualTo(0);
        await Assert.That(state.DirectionPointer).IsEqualTo(0);
        await Assert.That(state.CodelChooser).IsEqualTo(0);
        await Assert.That(state.Stack).IsEmpty();
        await Assert.That(state.LastStep).IsNull();
        await Assert.That(context.Steps).IsEqualTo(0);

        input.Write('A');
        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        await Assert.That(enumerator.Current).IsTypeOf<IOEvent.StepEvent>();
        state = context.CaptureState();
        await Assert.That(state.X).IsEqualTo(0);
        await Assert.That(state.Y).IsEqualTo(1);
        await Assert.That(state.DirectionPointer).IsEqualTo(1);
        await Assert.That(state.CodelChooser).IsEqualTo(1);
        await Assert.That(StackInts(state)).IsEquivalentTo((int[])[65]);
        await Assert.That(state.LastStep).IsEqualTo(new PietStepInfo(
            "in-char", PietColor.LightRed, PietColor.LightMagenta, 1, 0, 0, 0, 1));
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_DivideOverflow_KeepsBoundaryStack(
        CancellationToken CancellationToken)
    {
        // in-number, in-number, divide: int.MinValue / -1 overflows and
        // the incomplete divide step must not consume the stack.
        var program = RowProgram(
            (PietColor.LightRed, 1), (PietColor.DarkBlue, 1),
            (PietColor.Green, 1), (PietColor.Blue, 1));
        var context = new PietContext(program);
        var processor = new PietProcessor(context);

        await using var enumerator = processor
            .RunAsyncEnumerable(emitStepEvents: true, cancellationToken: CancellationToken)
            .GetAsyncEnumerator(CancellationToken);

        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        ((IOEvent.InputIntEvent)enumerator.Current).Write(int.MinValue);
        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        await Assert.That(enumerator.Current).IsTypeOf<IOEvent.StepEvent>();
        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        ((IOEvent.InputIntEvent)enumerator.Current).Write(-1);
        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        await Assert.That(enumerator.Current).IsTypeOf<IOEvent.StepEvent>();

        await Assert.ThrowsAsync<OverflowException>(async () =>
            await enumerator.MoveNextAsync());

        var state = context.CaptureState();
        await Assert.That(StackInts(state))
            .IsEquivalentTo((int[])[int.MinValue, -1]);
        await Assert.That(state.LastStep!.Command).IsEqualTo("in-number");
        // The failed divide step is not counted.
        await Assert.That(context.Steps).IsEqualTo(2);
        await Assert.That(state.StackDepth).IsEqualTo(2);
        await Assert.That(state.StackTruncated).IsFalse();
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_ContextReuse_ResetsAtRunStart(
        CancellationToken CancellationToken)
    {
        var program = new PietProgram(2, 2,
            [PietColor.Red, PietColor.Yellow,
             PietColor.Cyan, PietColor.Green]);
        var context = new PietContext(program) { MaxSteps = 2 };
        var processor = new PietProcessor(context);

        await Assert.ThrowsAsync<PietStepLimitException>(async () =>
            await RunToEndAsync(processor, CancellationToken));
        await Assert.That(context.CaptureState().X).IsEqualTo(1);
        await Assert.That(context.CaptureState().Y).IsEqualTo(1);

        await using var enumerator = processor
            .RunAsyncEnumerable(emitStepEvents: true, cancellationToken: CancellationToken)
            .GetAsyncEnumerator(CancellationToken);
        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();

        // First step of the new run, not the leftover second step.
        var state = context.CaptureState();
        await Assert.That(context.Steps).IsEqualTo(1);
        await Assert.That(state.X).IsEqualTo(1);
        await Assert.That(state.Y).IsEqualTo(0);
        await Assert.That(state.LastStep).IsEqualTo(new PietStepInfo(
            "add", PietColor.Red, PietColor.Yellow, 1, 0, 0, 1, 0));
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_PietPlusPlus_NestedStackAndParentDepth(
        CancellationToken CancellationToken)
    {
        // push-stack, down, push 7, push-up, up.
        var program = PietPlusPlusProgram((8, 1), (14, 1), (4, 7), (13, 1), (10, 1));
        var context = new PietContext(program, LanguageType.PietPlusPlus);
        var processor = new PietProcessor(context);

        await using var enumerator = processor
            .RunAsyncEnumerable(emitStepEvents: true, cancellationToken: CancellationToken)
            .GetAsyncEnumerator(CancellationToken);

        // After down: inside the nested stack, parent depth 1.
        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        var state = context.CaptureState();
        await Assert.That(state.ParentStackDepth).IsEqualTo(1);
        await Assert.That(state.Stack).IsEmpty();
        await Assert.That(state.LastStep!.Command).IsEqualTo("down");

        while (await enumerator.MoveNextAsync())
        {
        }

        state = context.CaptureState();
        await Assert.That(state.ParentStackDepth).IsEqualTo(0);
        await Assert.That(state.Stack.Count).IsEqualTo(2);
        await Assert.That(state.Stack[0].IsStack).IsTrue();
        await Assert.That(state.Stack[0].Stack).IsEmpty();
        await Assert.That(state.Stack[1].IsStack).IsFalse();
        await Assert.That(state.Stack[1].IntValue).IsEqualTo(7);
        await Assert.That(state.LastStep!.Command).IsEqualTo("up");
        await Assert.That(context.Steps).IsEqualTo(5);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_PietPlusPlus_PushAndOutChar(CancellationToken CancellationToken)
    {
        // push 65, out-char (colors 1 -> 17 -> 55).
        var program = PietPlusPlusProgram((4, 65), (26, 1));
        var context = new PietContext(program, LanguageType.PietPlusPlus);

        var initial = context.CaptureState();
        await Assert.That(initial.BlockColor).IsEqualTo((PietColor)1);
        await Assert.That(initial.BlockSize).IsEqualTo(65);

        await RunToEndAsync(new PietProcessor(context), CancellationToken);

        var state = context.CaptureState();
        await Assert.That(state.Stack).IsEmpty();
        await Assert.That(state.BlockColor).IsEqualTo((PietColor)55);
        await Assert.That(state.LastStep).IsEqualTo(new PietStepInfo(
            "out-char", (PietColor)17, (PietColor)55, 1, 65, 0, 66, 0));
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_PietPlusPlus_WhiteSlideAndWhiteStart(
        CancellationToken CancellationToken)
    {
        var slideContext = new PietContext(
            RowProgram(((PietColor)1, 1), ((PietColor)63, 2), ((PietColor)17, 1)),
            LanguageType.PietPlusPlus);
        await RunToEndAsync(new PietProcessor(slideContext), CancellationToken);
        await Assert.That(slideContext.CaptureState().LastStep).IsEqualTo(
            new PietStepInfo(null, (PietColor)1, (PietColor)17, 1, 0, 0, 3, 0));

        var whiteContext = new PietContext(
            RowProgram(((PietColor)63, 1), ((PietColor)17, 1), ((PietColor)55, 1)),
            LanguageType.PietPlusPlus)
        { MaxSteps = 1 };
        await Assert.ThrowsAsync<PietStepLimitException>(async () =>
            await RunToEndAsync(new PietProcessor(whiteContext), CancellationToken));
        await Assert.That(whiteContext.CaptureState().LastStep).IsEqualTo(
            new PietStepInfo(null, (PietColor)63, (PietColor)17, 1, 0, 0, 1, 0));
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_PietPlusPlus_FailedWhiteSlideTrapped(
        CancellationToken CancellationToken)
    {
        var program = new PietProgram(3, 1,
            [(PietColor)1, (PietColor)63, (PietColor)0]);
        var context = new PietContext(program, LanguageType.PietPlusPlus);

        await RunToEndAsync(new PietProcessor(context), CancellationToken);

        var state = context.CaptureState();
        await Assert.That(state.CodelChooser).IsEqualTo(1);
        await Assert.That(state.LastStep).IsNull();
        await Assert.That(context.Steps).IsEqualTo(0);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_PietPlusPlus_SelfContainingStackTruncated(
        CancellationToken CancellationToken)
    {
        // push-stack, down, push-stack, duplicate, push-down: the inner
        // stack ends up containing itself. CaptureState expands it only
        // until the repetition, reported as an empty stack.
        var program = PietPlusPlusProgram((8, 1), (14, 1), (8, 1), (1, 1), (2, 1));
        var context = new PietContext(program, LanguageType.PietPlusPlus);

        await RunToEndAsync(new PietProcessor(context), CancellationToken);

        var state = context.CaptureState();
        await Assert.That(state.ParentStackDepth).IsEqualTo(1);
        await Assert.That(state.Stack.Count).IsEqualTo(1);
        await Assert.That(state.Stack[0].IsStack).IsTrue();
        await Assert.That(state.Stack[0].Stack!.Count).IsEqualTo(1);
        await Assert.That(state.Stack[0].Stack![0].IsStack).IsTrue();
        await Assert.That(state.Stack[0].Stack![0].Stack).IsEmpty();
        await Assert.That(state.StackDepth).IsEqualTo(1);
        await Assert.That(state.StackTruncated).IsTrue();
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_PietPlusPlus_OutputYieldShowsBoundary(
        CancellationToken CancellationToken)
    {
        // push 65, out-int: during the output yield the value is still
        // on the boundary stack.
        var program = PietPlusPlusProgram((4, 65), (22, 1));
        var context = new PietContext(program, LanguageType.PietPlusPlus);
        var processor = new PietProcessor(context);

        await using var enumerator = processor
            .RunAsyncEnumerable(emitStepEvents: true, cancellationToken: CancellationToken)
            .GetAsyncEnumerator(CancellationToken);

        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        await Assert.That(enumerator.Current).IsTypeOf<IOEvent.StepEvent>();
        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        await Assert.That(enumerator.Current).IsTypeOf<IOEvent.OutputIntEvent>();
        var state = context.CaptureState();
        await Assert.That(StackInts(state)).IsEquivalentTo((int[])[65]);
        await Assert.That(state.LastStep!.Command).IsEqualTo("push");

        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        await Assert.That(enumerator.Current).IsTypeOf<IOEvent.StepEvent>();
        state = context.CaptureState();
        await Assert.That(state.Stack).IsEmpty();
        await Assert.That(state.LastStep!.Command).IsEqualTo("out-int");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_PietPlusPlus_DivideOverflowKeepsStack(
        CancellationToken CancellationToken)
    {
        // in-int, in-int, divide with int.MinValue / -1.
        var program = PietPlusPlusProgram((29, 1), (29, 1), (15, 1));
        var context = new PietContext(program, LanguageType.PietPlusPlus);
        var processor = new PietProcessor(context);

        await using var enumerator = processor
            .RunAsyncEnumerable(emitStepEvents: true, cancellationToken: CancellationToken)
            .GetAsyncEnumerator(CancellationToken);

        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        ((IOEvent.InputIntEvent)enumerator.Current).Write(int.MinValue);
        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        ((IOEvent.InputIntEvent)enumerator.Current).Write(-1);
        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();

        await Assert.ThrowsAsync<OverflowException>(async () =>
            await enumerator.MoveNextAsync());

        var state = context.CaptureState();
        await Assert.That(StackInts(state))
            .IsEquivalentTo((int[])[int.MinValue, -1]);
        await Assert.That(state.LastStep!.Command).IsEqualTo("in-int");
        await Assert.That(context.Steps).IsEqualTo(2);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_BoundedLimits_StandardPiet(
        CancellationToken CancellationToken)
    {
        // push 65, then trapped after out-char would need a second
        // step; stop at the step limit with [65] on the stack.
        var program = RowProgram(
            (PietColor.LightRed, 65), (PietColor.Red, 1), (PietColor.LightMagenta, 1));
        var context = new PietContext(program) { MaxSteps = 1 };
        await Assert.ThrowsAsync<PietStepLimitException>(async () =>
            await RunToEndAsync(new PietProcessor(context), CancellationToken));
        await Assert.That(context.Steps).IsEqualTo(1);

        var full = context.CaptureState();
        await Assert.That(StackInts(full)).IsEquivalentTo((int[])[65]);
        await Assert.That(full.StackDepth).IsEqualTo(1);
        await Assert.That(full.StackTruncated).IsFalse();

        foreach (var bounded in new[]
        {
            context.CaptureState(maxTopLevelElements: 0),
            context.CaptureState(maxNodes: 0),
            context.CaptureState(maxDepth: 0),
        })
        {
            await Assert.That(bounded.Stack).IsEmpty();
            await Assert.That(bounded.StackDepth).IsEqualTo(1);
            await Assert.That(bounded.StackTruncated).IsTrue();
        }

        Assert.Throws<ArgumentOutOfRangeException>(
            () => context.CaptureState(maxTopLevelElements: -1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => context.CaptureState(maxNodes: -1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => context.CaptureState(maxDepth: -1));
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_BoundedLimits_PietPlusPlusTopFirst(
        CancellationToken CancellationToken)
    {
        // push-stack, down, push 7, push 8, up, push 9:
        // stack is [[7, 8], 9].
        var program = PietPlusPlusProgram(
            (8, 1), (14, 1), (4, 7), (4, 8), (10, 1), (4, 9));
        var context = new PietContext(program, LanguageType.PietPlusPlus);
        await RunToEndAsync(new PietProcessor(context), CancellationToken);

        var full = context.CaptureState();
        await Assert.That(full.StackDepth).IsEqualTo(2);
        await Assert.That(full.StackTruncated).IsFalse();
        await Assert.That(full.Stack[0].Stack!.Count).IsEqualTo(2);
        await Assert.That(full.Stack[0].Stack![0].IntValue).IsEqualTo(7);
        await Assert.That(full.Stack[0].Stack![1].IntValue).IsEqualTo(8);
        await Assert.That(full.Stack[1].IntValue).IsEqualTo(9);

        // Top-level limit keeps the top element.
        var topOnly = context.CaptureState(maxTopLevelElements: 1);
        await Assert.That(topOnly.Stack.Count).IsEqualTo(1);
        await Assert.That(topOnly.Stack[0].IntValue).IsEqualTo(9);
        await Assert.That(topOnly.StackDepth).IsEqualTo(2);
        await Assert.That(topOnly.StackTruncated).IsTrue();

        // Node budget is allocated from the top downward, depth-first:
        // 9 (1 node), the nested stack (1), then its top 8 (1); 7 is
        // omitted.
        var budgeted = context.CaptureState(maxNodes: 3);
        await Assert.That(budgeted.Stack.Count).IsEqualTo(2);
        await Assert.That(budgeted.Stack[0].Stack!.Count).IsEqualTo(1);
        await Assert.That(budgeted.Stack[0].Stack![0].IntValue).IsEqualTo(8);
        await Assert.That(budgeted.Stack[1].IntValue).IsEqualTo(9);
        await Assert.That(budgeted.StackTruncated).IsTrue();

        // A budget that only covers the top element omits the rest
        // without scanning it.
        var topBudget = context.CaptureState(maxNodes: 1);
        await Assert.That(topBudget.Stack.Count).IsEqualTo(1);
        await Assert.That(topBudget.Stack[0].IntValue).IsEqualTo(9);
        await Assert.That(topBudget.StackTruncated).IsTrue();

        // Depth 1 keeps the nested stack as an empty stack.
        var shallow = context.CaptureState(maxDepth: 1);
        await Assert.That(shallow.Stack.Count).IsEqualTo(2);
        await Assert.That(shallow.Stack[0].Stack).IsEmpty();
        await Assert.That(shallow.Stack[1].IntValue).IsEqualTo(9);
        await Assert.That(shallow.StackTruncated).IsTrue();

        // Depth 0 copies nothing but still reports the full depth.
        var none = context.CaptureState(maxDepth: 0);
        await Assert.That(none.Stack).IsEmpty();
        await Assert.That(none.StackDepth).IsEqualTo(2);
        await Assert.That(none.StackTruncated).IsTrue();
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_PietPlusPlus_DeepNestingIterativeAndBounded(
        CancellationToken CancellationToken)
    {
        // 100 times push-stack/down, then 100 times up: the root stack
        // holds one stack nested 100 levels deep. Conversion must not
        // recurse, and a depth limit cuts it off as an empty stack.
        var steps = new List<(int, int)>();
        for (var i = 0; i < 100; i++)
        {
            steps.Add((8, 1));
            steps.Add((14, 1));
        }
        for (var i = 0; i < 100; i++)
            steps.Add((10, 1));
        // depth, pop: stack-neutral, and keeps the final trap block
        // from merging with a same-colored block above its second-row
        // extension (repeated up alternates between two colors).
        steps.Add((30, 1));
        steps.Add((12, 1));
        var context = new PietContext(
            PietPlusPlusProgram([.. steps]), LanguageType.PietPlusPlus);
        await RunToEndAsync(new PietProcessor(context), CancellationToken);

        static int NestingDepth(PietStateSnapshot snapshot)
        {
            var depth = 0;
            var level = snapshot.Stack;
            while (level.Count == 1 && level[0].IsStack)
            {
                depth++;
                level = level[0].Stack!;
            }
            return depth;
        }

        var full = context.CaptureState();
        await Assert.That(NestingDepth(full)).IsEqualTo(100);
        await Assert.That(full.StackDepth).IsEqualTo(1);
        await Assert.That(full.StackTruncated).IsFalse();

        var bounded = context.CaptureState(maxDepth: 32);
        await Assert.That(NestingDepth(bounded)).IsEqualTo(32);
        await Assert.That(bounded.StackDepth).IsEqualTo(1);
        await Assert.That(bounded.StackTruncated).IsTrue();
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureState_PietPlusPlus_EmptyStackBoundedNotTruncated(
        CancellationToken CancellationToken)
    {
        // push-stack, down: inside an empty nested stack.
        var program = PietPlusPlusProgram((8, 1), (14, 1));
        var context = new PietContext(program, LanguageType.PietPlusPlus);
        await RunToEndAsync(new PietProcessor(context), CancellationToken);

        var state = context.CaptureState(
            maxTopLevelElements: 0, maxNodes: 0, maxDepth: 0);
        await Assert.That(state.Stack).IsEmpty();
        await Assert.That(state.StackDepth).IsEqualTo(0);
        await Assert.That(state.StackTruncated).IsFalse();
    }
}
