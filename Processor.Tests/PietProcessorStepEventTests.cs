using Esolang.Piet.Parser;
using Esolang.Processor;

namespace Esolang.Piet.Processor.Tests;

public sealed class PietProcessorStepEventTests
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

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_EmitStepEvents_YieldsStepEventAfterEachStep(CancellationToken CancellationToken)
    {
        var context = new PietContext(RingProgram()) { MaxSteps = 3 };
        var processor = new PietProcessor(context);

        var events = new List<IOEvent>();
        await Assert.ThrowsAsync<PietStepLimitException>(async () =>
        {
            await foreach (var ioEvent in processor.RunAsyncEnumerable(emitStepEvents: true, cancellationToken: CancellationToken).ConfigureAwait(false))
                events.Add(ioEvent);
        });

        // The exceeding step is not executed and yields no step event.
        await Assert.That(events).Count().IsEqualTo(3);
        await Assert.That(events.OfType<IOEvent.StepEvent>().Select(e => e.Steps))
            .IsEquivalentTo(new long[] { 1, 2, 3 });
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_EmitStepEvents_StepEventFollowsIoEventsOfThatStep(CancellationToken CancellationToken)
    {
        // LightRed -> Red pushes the block size (step 1); Red ->
        // LightMagenta outputs it as a character (step 2). The limit
        // stops the run before step 3.
        var program = new PietProgram(
            3,
            1,
            [PietColor.LightRed, PietColor.Red, PietColor.LightMagenta]);
        var context = new PietContext(program) { MaxSteps = 2 };
        var processor = new PietProcessor(context);

        var events = new List<IOEvent>();
        await Assert.ThrowsAsync<PietStepLimitException>(async () =>
        {
            await foreach (var ioEvent in processor.RunAsyncEnumerable(emitStepEvents: true, cancellationToken: CancellationToken).ConfigureAwait(false))
                events.Add(ioEvent);
        });

        await Assert.That(events).Count().IsEqualTo(3);
        await Assert.That(events[0]).IsTypeOf<IOEvent.StepEvent>();
        await Assert.That(((IOEvent.StepEvent)events[0]).Steps).IsEqualTo(1);
        await Assert.That(events[1]).IsTypeOf<IOEvent.OutputCharEvent>();
        await Assert.That(events[2]).IsTypeOf<IOEvent.StepEvent>();
        await Assert.That(((IOEvent.StepEvent)events[2]).Steps).IsEqualTo(2);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_EmitStepEventsDisabled_NoStepEvents(CancellationToken CancellationToken)
    {
        var program = new PietProgram(
            3,
            1,
            [PietColor.LightRed, PietColor.Red, PietColor.LightMagenta]);
        var context = new PietContext(program) { MaxSteps = 2 };
        var processor = new PietProcessor(context);

        var events = new List<IOEvent>();
        await Assert.ThrowsAsync<PietStepLimitException>(async () =>
        {
            await foreach (var ioEvent in processor.RunAsyncEnumerable(cancellationToken: CancellationToken).ConfigureAwait(false))
                events.Add(ioEvent);
        });

        await Assert.That(events.OfType<IOEvent.StepEvent>()).IsEmpty();
        await Assert.That(events).Count().IsEqualTo(1);
        await Assert.That(events[0]).IsTypeOf<IOEvent.OutputCharEvent>();
        await Assert.That(context.Steps).IsEqualTo(2);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_EmitStepEvents_ContextStepsMatchesAndResetsOnReuse(CancellationToken CancellationToken)
    {
        var context = new PietContext(RingProgram()) { MaxSteps = 2 };
        var processor = new PietProcessor(context);

        for (var run = 0; run < 2; run++)
        {
            var seen = new List<long>();
            await Assert.ThrowsAsync<PietStepLimitException>(async () =>
            {
                await foreach (var ioEvent in processor.RunAsyncEnumerable(emitStepEvents: true, cancellationToken: CancellationToken).ConfigureAwait(false))
                {
                    if (ioEvent is IOEvent.StepEvent stepEvent)
                    {
                        // The context already reflects the completed step
                        // when its step event is delivered.
                        await Assert.That(context.Steps).IsEqualTo(stepEvent.Steps);
                        seen.Add(stepEvent.Steps);
                    }
                }
            });
            await Assert.That(seen).IsEquivalentTo(new long[] { 1, 2 });
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_PietPlusPlus_EmitStepEvents(CancellationToken CancellationToken)
    {
        var program = new PietProgram(
            2,
            2,
            [(PietColor)1, (PietColor)2, (PietColor)3, (PietColor)4]);
        var context = new PietContext(program, LanguageType.PietPlusPlus)
        {
            MaxSteps = 2,
        };
        var processor = new PietProcessor(context);

        var events = new List<IOEvent>();
        await Assert.ThrowsAsync<PietStepLimitException>(async () =>
        {
            await foreach (var ioEvent in processor.RunAsyncEnumerable(emitStepEvents: true, cancellationToken: CancellationToken).ConfigureAwait(false))
                events.Add(ioEvent);
        });

        await Assert.That(events.OfType<IOEvent.StepEvent>().Select(e => e.Steps))
            .IsEquivalentTo(new long[] { 1, 2 });
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Run_PietPlusPlus_StepEventFollowsIoEventsOfThatStep(CancellationToken CancellationToken)
    {
        // Color 1 -> 17 is PushInt (step 1); 17 -> 55 is OutChar
        // (step 2). The limit stops the run before step 3.
        var program = new PietProgram(
            3,
            1,
            [(PietColor)1, (PietColor)17, (PietColor)55]);
        var context = new PietContext(program, LanguageType.PietPlusPlus)
        {
            MaxSteps = 2,
        };
        var processor = new PietProcessor(context);

        var events = new List<IOEvent>();
        await Assert.ThrowsAsync<PietStepLimitException>(async () =>
        {
            await foreach (var ioEvent in processor.RunAsyncEnumerable(emitStepEvents: true, cancellationToken: CancellationToken).ConfigureAwait(false))
                events.Add(ioEvent);
        });

        await Assert.That(events).Count().IsEqualTo(3);
        await Assert.That(events[0]).IsTypeOf<IOEvent.StepEvent>();
        await Assert.That(((IOEvent.StepEvent)events[0]).Steps).IsEqualTo(1);
        await Assert.That(events[1]).IsTypeOf<IOEvent.OutputCharEvent>();
        await Assert.That(events[2]).IsTypeOf<IOEvent.StepEvent>();
        await Assert.That(((IOEvent.StepEvent)events[2]).Steps).IsEqualTo(2);
    }
}
