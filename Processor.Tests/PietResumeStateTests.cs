using Esolang.Piet.Parser;
using Esolang.Processor;
using System.Globalization;
using System.Text;

namespace Esolang.Piet.Processor.Tests;

public sealed class PietResumeStateTests
{
    // Piet++ command numbers used below.
    const int Dup = 1;
    const int PushDown = 2;
    const int Push = 4;
    const int PullUp = 6;
    const int PushStack = 8;
    const int Up = 10;
    const int Pop = 12;
    const int PushUp = 13;
    const int Down = 14;
    const int OutInt = 22;
    const int Depth = 30;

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

    // Builds a Piet++ program executing the given commands in order,
    // mirroring PietProcessorStateTests.PietPlusPlusProgram.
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

    static PietProgram OutputCharProgram()
        => RowProgram(
            (PietColor.LightRed, 65), (PietColor.Red, 1), (PietColor.LightMagenta, 1));

    // Runs a context to the end (or the step limit), collecting output
    // text and step-event counts.
    static async Task<(string Output, List<long> StepEvents)> RunAsync(
        PietContext context, CancellationToken cancellationToken)
    {
        var output = new StringBuilder();
        var stepEvents = new List<long>();
        await foreach (var ioEvent in new PietProcessor(context)
            .RunAsyncEnumerable(emitStepEvents: true, cancellationToken: cancellationToken)
            .ConfigureAwait(false))
        {
            switch (ioEvent)
            {
                case IOEvent.OutputCharEvent outputChar:
                    output.Append(outputChar.Output);
                    break;
                case IOEvent.OutputIntEvent outputInt:
                    output.Append(outputInt.Output.ToString(CultureInfo.InvariantCulture))
                        .Append('\n');
                    break;
                case IOEvent.StepEvent stepEvent:
                    stepEvents.Add(stepEvent.Steps);
                    break;
            }
        }
        return (output.ToString(), stepEvents);
    }

    static async Task AssertThrowsAsync<TException>(Func<Task> action)
        where TException : Exception
    {
        var thrown = false;
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (TException)
        {
            thrown = true;
        }
        await Assert.That(thrown).IsTrue();
    }

    [Test]
    public async Task PietResumeValue_IntStackAndDefault()
    {
        var integer = new PietResumeValue(-42);
        await Assert.That(integer.IsStack).IsFalse();
        await Assert.That(integer.IntValue).IsEqualTo(-42);
        await Assert.That(integer.Stack).IsNull();

        var stack = new PietResumeStack([integer]);
        var nested = new PietResumeValue(stack);
        await Assert.That(nested.IsStack).IsTrue();
        await Assert.That(nested.IntValue).IsEqualTo(0);
        await Assert.That(nested.Stack).IsSameReferenceAs(stack);

        var defaultValue = default(PietResumeValue);
        await Assert.That(defaultValue.IsStack).IsFalse();
        await Assert.That(defaultValue.IntValue).IsEqualTo(0);

        await AssertThrowsAsync<ArgumentNullException>(() =>
        {
            _ = new PietResumeValue(null!);
            return Task.CompletedTask;
        });
    }

    [Test]
    public async Task PietResumeStack_CopiesValuesAndRejectsNull()
    {
        var values = new List<PietResumeValue> { new(1) };
        var stack = new PietResumeStack(values);
        values.Add(new PietResumeValue(2));

        await Assert.That(stack.Values.Count).IsEqualTo(1);
        await Assert.That(stack.Values[0].IntValue).IsEqualTo(1);

        await AssertThrowsAsync<ArgumentNullException>(() =>
        {
            _ = new PietResumeStack(null!);
            return Task.CompletedTask;
        });
    }

    [Test]
    public async Task PietResumeState_Validation()
    {
        var stack = new PietResumeStack([]);
        var state = new PietResumeState(1, 2, 3, 1, 40, stack);
        await Assert.That(state.X).IsEqualTo(1);
        await Assert.That(state.Y).IsEqualTo(2);
        await Assert.That(state.DirectionPointer).IsEqualTo(3);
        await Assert.That(state.CodelChooser).IsEqualTo(1);
        await Assert.That(state.Steps).IsEqualTo(40);
        await Assert.That(state.Stack).IsSameReferenceAs(stack);
        await Assert.That(state.ParentStacks).IsEmpty();

        var parent = new PietResumeStack([]);
        var withParent = new PietResumeState(0, 0, 0, 0, 0, stack, [parent]);
        await Assert.That(withParent.ParentStacks.Count).IsEqualTo(1);
        await Assert.That(withParent.ParentStacks[0]).IsSameReferenceAs(parent);

        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            _ = new PietResumeState(-1, 0, 0, 0, 0, stack);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            _ = new PietResumeState(0, -1, 0, 0, 0, stack);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            _ = new PietResumeState(0, 0, 4, 0, 0, stack);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            _ = new PietResumeState(0, 0, -1, 0, 0, stack);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            _ = new PietResumeState(0, 0, 0, 2, 0, stack);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            _ = new PietResumeState(0, 0, 0, 0, -1, stack);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentNullException>(() =>
        {
            _ = new PietResumeState(0, 0, 0, 0, 0, null!);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            _ = new PietResumeState(0, 0, 0, 0, 0, stack, [null!]);
            return Task.CompletedTask;
        });
    }

    [Test]
    public async Task PietContext_InitialStateValidation()
    {
        var program = OutputCharProgram();
        var stack = new PietResumeStack([]);
        var valid = new PietResumeState(0, 0, 0, 0, 0, stack);

        await AssertThrowsAsync<ArgumentNullException>(() =>
        {
            _ = new PietContext(null!, LanguageType.Piet, valid);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentNullException>(() =>
        {
            _ = new PietContext(program, LanguageType.Piet, null!);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            _ = new PietContext(
                program, LanguageType.Piet,
                new PietResumeState(program.Width, 0, 0, 0, 0, stack));
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            _ = new PietContext(
                program, LanguageType.Piet,
                new PietResumeState(0, program.Height, 0, 0, 0, stack));
            return Task.CompletedTask;
        });
        // Standard Piet rejects nested stacks and parent stacks.
        var nested = new PietResumeState(
            0, 0, 0, 0, 0, new PietResumeStack([new PietResumeValue(stack)]));
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            _ = new PietContext(program, LanguageType.Piet, nested);
            return Task.CompletedTask;
        });
        var withParent = new PietResumeState(0, 0, 0, 0, 0, stack, [stack]);
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            _ = new PietContext(program, LanguageType.Piet, withParent);
            return Task.CompletedTask;
        });
        // Piet++ accepts both.
        var pietPlusPlus = new PietContext(
            program, LanguageType.PietPlusPlus, withParent);
        await Assert.That(pietPlusPlus.InitialState).IsSameReferenceAs(withParent);
        await Assert.That(new PietContext(program).InitialState).IsNull();

        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            _ = new PietContext(program, (LanguageType)9);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            _ = new PietContext(program, (LanguageType)9, valid);
            return Task.CompletedTask;
        });
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureResumeState_BeforeRun_ReportsInitialState(
        CancellationToken CancellationToken)
    {
        var standard = new PietContext(OutputCharProgram());
        var standardState = standard.CaptureResumeState()!;
        await Assert.That(standardState.X).IsEqualTo(0);
        await Assert.That(standardState.Y).IsEqualTo(0);
        await Assert.That(standardState.DirectionPointer).IsEqualTo(0);
        await Assert.That(standardState.CodelChooser).IsEqualTo(0);
        await Assert.That(standardState.Steps).IsEqualTo(0);
        await Assert.That(standardState.Stack.Values).IsEmpty();
        await Assert.That(standardState.ParentStacks).IsEmpty();

        var pietPlusPlus = new PietContext(
            PietPlusPlusProgram((Push, 3)), LanguageType.PietPlusPlus);
        var pietPlusPlusState = pietPlusPlus.CaptureResumeState()!;
        await Assert.That(pietPlusPlusState.Steps).IsEqualTo(0);
        await Assert.That(pietPlusPlusState.Stack.Values).IsEmpty();
        await Assert.That(pietPlusPlusState.ParentStacks).IsEmpty();

        // Resuming from the initial state runs the whole program.
        var resumed = new PietContext(OutputCharProgram(), LanguageType.Piet, standardState);
        var (output, _) = await RunAsync(resumed, CancellationToken);
        await Assert.That(output).IsEqualTo("A");
        await Assert.That(resumed.Steps).IsEqualTo(2);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureAndResume_StandardPiet_ContinuesExactly(
        CancellationToken CancellationToken)
    {
        var context = new PietContext(OutputCharProgram()) { MaxSteps = 1 };
        await AssertThrowsAsync<PietStepLimitException>(
            async () => await RunAsync(context, CancellationToken));

        var captured = context.CaptureResumeState()!;
        await Assert.That(captured.X).IsEqualTo(65);
        await Assert.That(captured.Steps).IsEqualTo(1);
        await Assert.That(captured.Stack.Values.Count).IsEqualTo(1);
        await Assert.That(captured.Stack.Values[0].IntValue).IsEqualTo(65);

        var resumed = new PietContext(
            OutputCharProgram(), LanguageType.Piet, captured);
        // Before the first resumed step, the display snapshot shows
        // the resumed state with no last step.
        var snapshot = resumed.CaptureState();
        await Assert.That(snapshot.X).IsEqualTo(65);
        await Assert.That(snapshot.Stack[0].IntValue).IsEqualTo(65);
        await Assert.That(snapshot.LastStep).IsNull();
        await Assert.That(resumed.Steps).IsEqualTo(1);

        var (output, stepEvents) = await RunAsync(resumed, CancellationToken);
        await Assert.That(output).IsEqualTo("A");
        await Assert.That(resumed.Steps).IsEqualTo(2);
        await Assert.That(stepEvents).IsEquivalentTo((long[])[2]);

        // Re-running the same context resumes from the same state
        // again; the captured state object was not mutated.
        var (output2, _) = await RunAsync(resumed, CancellationToken);
        await Assert.That(output2).IsEqualTo("A");
        await Assert.That(captured.Stack.Values[0].IntValue).IsEqualTo(65);

        // And a third run still starts from the initial state, not
        // from the second run's end state.
        var (output3, _) = await RunAsync(resumed, CancellationToken);
        await Assert.That(output3).IsEqualTo("A");
        await Assert.That(resumed.Steps).IsEqualTo(2);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Resume_MaxStepsIsCumulative(CancellationToken CancellationToken)
    {
        var initial = new PietResumeState(
            0, 0, 0, 0, 10, new PietResumeStack([]));
        var context = new PietContext(
            OutputCharProgram(), LanguageType.Piet, initial)
        { MaxSteps = 11 };

        // One step fits under the cumulative limit; the second throws.
        await AssertThrowsAsync<PietStepLimitException>(
            async () => await RunAsync(context, CancellationToken));
        await Assert.That(context.Steps).IsEqualTo(11);
        var captured = context.CaptureResumeState()!;
        await Assert.That(captured.Steps).IsEqualTo(11);
        await Assert.That(captured.Stack.Values[0].IntValue).IsEqualTo(65);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureAndResume_TrappedState_CompletesImmediately(
        CancellationToken CancellationToken)
    {
        var context = new PietContext(OutputCharProgram());
        var (output, _) = await RunAsync(context, CancellationToken);
        await Assert.That(output).IsEqualTo("A");

        var captured = context.CaptureResumeState()!;
        await Assert.That(captured.Steps).IsEqualTo(2);
        var resumed = new PietContext(
            OutputCharProgram(), LanguageType.Piet, captured);
        var (resumedOutput, stepEvents) = await RunAsync(resumed, CancellationToken);
        await Assert.That(resumedOutput).IsEqualTo(string.Empty);
        await Assert.That(stepEvents).IsEmpty();
        await Assert.That(resumed.Steps).IsEqualTo(2);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureAndResume_PietPlusPlusParentStack(
        CancellationToken CancellationToken)
    {
        // push-stack, down, push 7, push-up, up.
        var program = PietPlusPlusProgram(
            (PushStack, 1), (Down, 1), (Push, 7), (PushUp, 1), (Up, 1));
        var context = new PietContext(program, LanguageType.PietPlusPlus)
        { MaxSteps = 3 };
        await AssertThrowsAsync<PietStepLimitException>(
            async () => await RunAsync(context, CancellationToken));

        var captured = context.CaptureResumeState()!;
        await Assert.That(captured.Steps).IsEqualTo(3);
        await Assert.That(captured.ParentStacks.Count).IsEqualTo(1);
        await Assert.That(captured.Stack.Values.Count).IsEqualTo(1);
        await Assert.That(captured.Stack.Values[0].IntValue).IsEqualTo(7);
        // The current stack is the element navigation descended into:
        // identity with the parent's element is preserved.
        await Assert.That(captured.ParentStacks[0].Values[0].Stack)
            .IsSameReferenceAs(captured.Stack);

        var resumed = new PietContext(
            program, LanguageType.PietPlusPlus, captured);
        var snapshot = resumed.CaptureState();
        await Assert.That(snapshot.ParentStackDepth).IsEqualTo(1);
        await Assert.That(snapshot.Stack[0].IntValue).IsEqualTo(7);

        await RunAsync(resumed, CancellationToken);
        await Assert.That(resumed.Steps).IsEqualTo(5);
        var final = resumed.CaptureState();
        await Assert.That(final.ParentStackDepth).IsEqualTo(0);
        await Assert.That(final.StackDepth).IsEqualTo(2);
        await Assert.That(final.Stack[0].IsStack).IsTrue();
        await Assert.That(final.Stack[0].Stack!).IsEmpty();
        await Assert.That(final.Stack[1].IntValue).IsEqualTo(7);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureAndResume_PietPlusPlusSharedStackStaysShared(
        CancellationToken CancellationToken)
    {
        // push-stack, dup, push 5, push-down: both stack copies are
        // the same list, now holding [5]. Then push 6, push-down,
        // pull-up, out-int (6), pull-up, out-int (5), pop, pull-up,
        // out-int: the last pull-up finds the shared stack empty, so
        // nothing more is output. If sharing were lost on capture or
        // resume, the bottom copy would still hold [5, 6] and the
        // last out-int prints the stack value's integer part (0)
        // instead of another pulled-up value.
        // Depth/pop after the capture point are stack-neutral color
        // spacers keeping the transitions off black/white.
        var program = PietPlusPlusProgram(
            (PushStack, 1), (Dup, 1), (Push, 5), (PushDown, 1),
            (Depth, 1), (Pop, 1),
            (Push, 6), (PushDown, 1), (PullUp, 1), (OutInt, 1),
            (PullUp, 1), (OutInt, 1), (Pop, 1), (PullUp, 1), (OutInt, 1));
        var context = new PietContext(program, LanguageType.PietPlusPlus)
        { MaxSteps = 4 };
        await AssertThrowsAsync<PietStepLimitException>(
            async () => await RunAsync(context, CancellationToken));

        var captured = context.CaptureResumeState()!;
        await Assert.That(captured.Stack.Values.Count).IsEqualTo(2);
        await Assert.That(captured.Stack.Values[0].Stack)
            .IsSameReferenceAs(captured.Stack.Values[1].Stack);
        await Assert.That(captured.Stack.Values[0].Stack!.Values[0].IntValue)
            .IsEqualTo(5);

        var resumed = new PietContext(
            program, LanguageType.PietPlusPlus, captured);
        var (output, _) = await RunAsync(resumed, CancellationToken);
        await Assert.That(output).IsEqualTo("6\n5\n0\n");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureResumeState_SelfContainingStack_ReturnsNull(
        CancellationToken CancellationToken)
    {
        // push-stack, dup, dup, push-down: the stack is pushed into
        // itself, so it (transitively) contains itself.
        var program = PietPlusPlusProgram(
            (PushStack, 1), (Dup, 1), (Dup, 1), (PushDown, 1));
        var context = new PietContext(program, LanguageType.PietPlusPlus);
        await RunAsync(context, CancellationToken);

        await Assert.That(context.CaptureResumeState()).IsNull();
        // The bounded display snapshot still reports it, truncated.
        await Assert.That(context.CaptureState().StackTruncated).IsTrue();
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task CaptureResumeState_InputYield_ShowsPreviousBoundary(
        CancellationToken CancellationToken)
    {
        // in-char, out-char (standard Piet command indices 15 and 17
        // via color transitions light-red -> light-magenta ->
        // dark-blue).
        var program = RowProgram(
            (PietColor.LightRed, 1), (PietColor.LightMagenta, 1),
            (PietColor.DarkBlue, 1));
        var context = new PietContext(program);
        var processor = new PietProcessor(context);
        await using var enumerator = processor
            .RunAsyncEnumerable(emitStepEvents: true, cancellationToken: CancellationToken)
            .GetAsyncEnumerator(CancellationToken);

        // Suspended at the input event of the first step: the
        // captured state is still the initial boundary.
        await Assert.That(await enumerator.MoveNextAsync()).IsTrue();
        await Assert.That(enumerator.Current).IsTypeOf<IOEvent.InputCharEvent>();
        var captured = context.CaptureResumeState()!;
        await Assert.That(captured.Steps).IsEqualTo(0);
        await Assert.That(captured.X).IsEqualTo(0);
        await Assert.That(captured.Stack.Values).IsEmpty();

        ((IOEvent.InputCharEvent)enumerator.Current).Write('Z');
        var output = new StringBuilder();
        while (await enumerator.MoveNextAsync())
        {
            if (enumerator.Current is IOEvent.OutputCharEvent outputChar)
                output.Append(outputChar.Output);
        }
        await Assert.That(output.ToString()).IsEqualTo("Z");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Resume_DeepNesting_DoesNotOverflow(
        CancellationToken CancellationToken)
    {
        var stack = new PietResumeStack([]);
        for (var i = 0; i < 10_000; i++)
            stack = new PietResumeStack([new PietResumeValue(stack)]);
        var initial = new PietResumeState(0, 0, 0, 0, 0, stack);
        var program = PietPlusPlusProgram((Push, 3));
        var context = new PietContext(
            program, LanguageType.PietPlusPlus, initial);

        // Capture walks the whole graph iteratively.
        var captured = context.CaptureResumeState()!;
        var depth = 0;
        var node = captured.Stack;
        while (node.Values.Count == 1 && node.Values[0].IsStack)
        {
            depth++;
            node = node.Values[0].Stack!;
        }
        await Assert.That(depth).IsEqualTo(10_000);

        await RunAsync(context, CancellationToken);
        await Assert.That(context.Steps).IsEqualTo(1);
    }

    [Test]
    public async Task PietResumeGraph_CyclicMaterializeAndCapture()
    {
        // A cyclic graph can only be built through the internal
        // shell/fill construction (the public constructors copy), so
        // exercise the converter directly: materializing preserves
        // the cycle, and capturing it back is refused.
        var shell = new PietResumeStack();
        shell.MutableValues.Add(new PietResumeValue(shell));
        shell.MutableValues.Add(new PietResumeValue(3));
        var state = new PietResumeState(0, 0, 0, 0, 0, shell);

        var (current, parents) = PietResumeGraph.Materialize(state);
        await Assert.That(parents).IsEmpty();
        await Assert.That(current.Count).IsEqualTo(2);
        await Assert.That(current[0].IsStack).IsTrue();
        await Assert.That(current[0].Stack).IsSameReferenceAs(current);
        await Assert.That(current[1].IntVal).IsEqualTo(3);

        var captured = PietResumeGraph.TryCapture(0, 0, 0, 0, 0, current, parents);
        await Assert.That(captured).IsNull();
    }
}
