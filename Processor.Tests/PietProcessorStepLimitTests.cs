using Esolang.Piet.Parser;
using Esolang.Processor;

namespace Esolang.Piet.Processor.Tests;

public sealed class PietProcessorStepLimitTests
{
    // 2x2 color ring: the interpreter circulates forever, executing one
    // command transition per step.
    static PietProgram RingProgram() => new(
        2,
        2,
        [
            PietColor.Red, PietColor.Yellow,
            PietColor.Cyan, PietColor.Green,
        ]);

    static async Task<List<IOEvent>> RunAsync(PietProcessor processor, CancellationToken cancellationToken = default)
    {
        var events = new List<IOEvent>();
        await foreach (var ioEvent in processor.RunAsyncEnumerable(cancellationToken: cancellationToken).ConfigureAwait(false))
            events.Add(ioEvent);
        return events;
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_StepLimit_StopsInfiniteLoop(CancellationToken CancellationToken)
    {
        var context = new PietContext(RingProgram()) { MaxSteps = 5 };
        var processor = new PietProcessor(context);

        var exception = await Assert.ThrowsAsync<PietStepLimitException>(
            async () => await RunAsync(processor, CancellationToken).ConfigureAwait(false));

        await Assert.That(exception!.Limit).IsEqualTo(5);
        await Assert.That(context.Steps).IsEqualTo(5);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_WhiteSlideCountsAsStep(CancellationToken CancellationToken)
    {
        // LightRed -> (white slide) -> Red -> (white slide) -> LightRed ...
        // No command ever executes, but each slide is one step, so the
        // limit still stops the loop.
        var program = new PietProgram(
            3,
            1,
            [PietColor.LightRed, PietColor.White, PietColor.Red]);
        var context = new PietContext(program) { MaxSteps = 2 };
        var processor = new PietProcessor(context);

        await Assert.ThrowsAsync<PietStepLimitException>(
            async () => await RunAsync(processor, CancellationToken).ConfigureAwait(false));

        await Assert.That(context.Steps).IsEqualTo(2);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_MultiCodelWhiteSlide_CountsOneStep(CancellationToken CancellationToken)
    {
        // Three white codels slide as a single step, not one per codel:
        // LightRed -> (slide) -> Red -> (slide) -> LightRed ... stops at 2.
        var program = new PietProgram(
            5,
            1,
            [PietColor.LightRed, PietColor.White, PietColor.White, PietColor.White, PietColor.Red]);
        var context = new PietContext(program) { MaxSteps = 2 };
        var processor = new PietProcessor(context);

        await Assert.ThrowsAsync<PietStepLimitException>(
            async () => await RunAsync(processor, CancellationToken).ConfigureAwait(false));

        await Assert.That(context.Steps).IsEqualTo(2);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_PietPlusPlus_WhiteSlideCountsAsStep(CancellationToken CancellationToken)
    {
        // Piet++ white is 63; the slide between colors 1 and 2 oscillates.
        var program = new PietProgram(
            3,
            1,
            [(PietColor)1, (PietColor)63, (PietColor)2]);
        var context = new PietContext(program, LanguageType.PietPlusPlus) { MaxSteps = 2 };
        var processor = new PietProcessor(context);

        await Assert.ThrowsAsync<PietStepLimitException>(
            async () => await RunAsync(processor, CancellationToken).ConfigureAwait(false));

        await Assert.That(context.Steps).IsEqualTo(2);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_ConcurrentRunOnSameContext_Throws(CancellationToken CancellationToken)
    {
        var context = new PietContext(RingProgram()) { MaxSteps = 1_000_000 };
        var processor = new PietProcessor(context);

        // Deterministic: pause the first run at its first step event.
        // The run guard is held while the enumerator is alive, with no
        // worker thread or wall-clock delay involved (the previous
        // Task.Run + Delay form raced the ring against MaxSteps and
        // flaked on fast machines).
        var enumerator = processor
            .RunAsyncEnumerable(emitStepEvents: true, cancellationToken: CancellationToken)
            .GetAsyncEnumerator(CancellationToken);
        try
        {
            await Assert.That(await enumerator.MoveNextAsync().ConfigureAwait(false)).IsTrue();
            await Assert.That(enumerator.Current).IsTypeOf<IOEvent.StepEvent>();

            await Assert.ThrowsAsync<InvalidOperationException>(
                async () => await RunAsync(processor, CancellationToken).ConfigureAwait(false));
        }
        finally
        {
            await enumerator.DisposeAsync().ConfigureAwait(false);
        }
    }
    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_CompletedProgram_CountsSteps(CancellationToken CancellationToken)
    {
        // White -> LightRed is one step; the interpreter is then trapped
        // (the white slide back cannot proceed), which is not a step.
        var program = new PietProgram(2, 1, [PietColor.White, PietColor.LightRed]);
        var context = new PietContext(program) { MaxSteps = 10 };
        var processor = new PietProcessor(context);

        var events = await RunAsync(processor, CancellationToken).ConfigureAwait(false);

        await Assert.That(events[^1]).IsTypeOf<IOEvent.EndEvent>();
        await Assert.That(context.Steps).IsEqualTo(1);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_ExactlyAtStepLimit_Completes(CancellationToken CancellationToken)
    {
        var program = new PietProgram(2, 1, [PietColor.White, PietColor.LightRed]);
        var context = new PietContext(program) { MaxSteps = 1 };
        var processor = new PietProcessor(context);

        var events = await RunAsync(processor, CancellationToken).ConfigureAwait(false);

        await Assert.That(events[^1]).IsTypeOf<IOEvent.EndEvent>();
        await Assert.That(context.Steps).IsEqualTo(1);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_NoOptions_CompletesAsBefore(CancellationToken CancellationToken)
    {
        var program = new PietProgram(1, 1, [PietColor.White]);
        var processor = new PietProcessor(program);

        var events = await RunAsync(processor, CancellationToken).ConfigureAwait(false);

        await Assert.That(events[^1]).IsTypeOf<IOEvent.EndEvent>();
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_LegacyConstructor_ExposesContext(CancellationToken CancellationToken)
    {
        var program = new PietProgram(2, 1, [PietColor.White, PietColor.LightRed]);
        var processor = new PietProcessor(program);

        var events = await RunAsync(processor, CancellationToken).ConfigureAwait(false);

        await Assert.That(events[^1]).IsTypeOf<IOEvent.EndEvent>();
        await Assert.That(processor.Context.Program).IsSameReferenceAs(program);
        await Assert.That(processor.Context.Steps).IsEqualTo(1);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_StepsResetOnEachRun(CancellationToken CancellationToken)
    {
        var program = new PietProgram(2, 1, [PietColor.White, PietColor.LightRed]);
        var context = new PietContext(program);
        var processor = new PietProcessor(context);

        await RunAsync(processor, CancellationToken).ConfigureAwait(false);
        await Assert.That(context.Steps).IsEqualTo(1);

        await RunAsync(processor, CancellationToken).ConfigureAwait(false);
        await Assert.That(context.Steps).IsEqualTo(1);
    }

    [Test]
    public void Constructor_NonPositiveMaxSteps_Throws()
    {
        var program = new PietProgram(1, 1, [PietColor.White]);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => new PietProcessor(new PietContext(program) { MaxSteps = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new PietProcessor(new PietContext(program, LanguageType.PietPlusPlus) { MaxSteps = -1 }));
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_StepLimit_OutputCommandNotExecuted(CancellationToken CancellationToken)
    {
        // LightRed -> Red pushes the block size (step 1); Red -> LightMagenta
        // would output it as a character (step 2), but the limit stops the
        // run before that command executes, so no output event is yielded.
        var program = new PietProgram(
            3,
            1,
            [PietColor.LightRed, PietColor.Red, PietColor.LightMagenta]);
        var context = new PietContext(program) { MaxSteps = 1 };
        var processor = new PietProcessor(context);

        var events = new List<IOEvent>();
        await Assert.ThrowsAsync<PietStepLimitException>(async () =>
        {
            await foreach (var ioEvent in processor.RunAsyncEnumerable(cancellationToken: CancellationToken).ConfigureAwait(false))
                events.Add(ioEvent);
        });

        await Assert.That(events).IsEmpty();
        await Assert.That(context.Steps).IsEqualTo(1);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_PietPlusPlus_StepLimit_StopsInfiniteLoop(CancellationToken CancellationToken)
    {
        // Piet++ color values: black is 0 and white is 63, so 1-4 are
        // ordinary colors forming the same circulating ring.
        var program = new PietProgram(
            2,
            2,
            [(PietColor)1, (PietColor)2, (PietColor)3, (PietColor)4]);
        var context = new PietContext(program, LanguageType.PietPlusPlus) { MaxSteps = 3 };
        var processor = new PietProcessor(context);

        var exception = await Assert.ThrowsAsync<PietStepLimitException>(
            async () => await RunAsync(processor, CancellationToken).ConfigureAwait(false));

        await Assert.That(exception!.Limit).IsEqualTo(3);
        await Assert.That(context.Steps).IsEqualTo(3);
    }
}
