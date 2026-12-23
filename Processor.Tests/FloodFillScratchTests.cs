using Esolang.Piet.Parser;
using System.Reflection;

namespace Esolang.Piet.Processor.Tests;

// The counting flood fill behind every step: block size and the
// eight edge codels, scratch reuse across fills (generation
// stamps), and the generation-overflow reset.
public sealed class FloodFillScratchTests
{
    // 4x3, R = Red, . = Black:
    //   R R . R
    //   . R . R
    //   R R R R
    // One connected Red block of 9 codels whose extremes have
    // distinct tie-breaks on every side.
    static readonly PietColor[] Codels =
    [
        PietColor.Red, PietColor.Red, PietColor.Black, PietColor.Red,
        PietColor.Black, PietColor.Red, PietColor.Black, PietColor.Red,
        PietColor.Red, PietColor.Red, PietColor.Red, PietColor.Red,
    ];

    [Test]
    public async Task FloodFill_CountsBlockAndSelectsEveryEdge()
    {
        var scratch = new FloodFillScratch(4, 3);

        var count = scratch.FloodFill(Codels, 4, 3, 1, 1);

        await Assert.That(count).IsEqualTo(9);
        // Rightmost column x=3 spans y=0..2.
        await Assert.That(scratch.Edge(0, 0)).IsEqualTo((3, 0));
        await Assert.That(scratch.Edge(0, 1)).IsEqualTo((3, 2));
        // Bottom row y=2 spans x=0..3.
        await Assert.That(scratch.Edge(1, 0)).IsEqualTo((3, 2));
        await Assert.That(scratch.Edge(1, 1)).IsEqualTo((0, 2));
        // Leftmost column x=0 holds y=0 and y=2.
        await Assert.That(scratch.Edge(2, 0)).IsEqualTo((0, 2));
        await Assert.That(scratch.Edge(2, 1)).IsEqualTo((0, 0));
        // Top row y=0 holds x=0, 1, and 3.
        await Assert.That(scratch.Edge(3, 0)).IsEqualTo((0, 0));
        await Assert.That(scratch.Edge(3, 1)).IsEqualTo((3, 0));

        // Filling from a corner visits the extremes in the
        // opposite order, so the tie-break ranges grow the other
        // way; the selected edges must be the same.
        await Assert.That(scratch.FloodFill(Codels, 4, 3, 0, 0)).IsEqualTo(9);
        await Assert.That(scratch.Edge(0, 0)).IsEqualTo((3, 0));
        await Assert.That(scratch.Edge(0, 1)).IsEqualTo((3, 2));
        await Assert.That(scratch.Edge(1, 0)).IsEqualTo((3, 2));
        await Assert.That(scratch.Edge(1, 1)).IsEqualTo((0, 2));
        await Assert.That(scratch.Edge(2, 0)).IsEqualTo((0, 2));
        await Assert.That(scratch.Edge(2, 1)).IsEqualTo((0, 0));
        await Assert.That(scratch.Edge(3, 0)).IsEqualTo((0, 0));
        await Assert.That(scratch.Edge(3, 1)).IsEqualTo((3, 0));

        // A codel chooser other than 0 selects the same side as 1.
        await Assert.That(scratch.Edge(0, 2)).IsEqualTo(scratch.Edge(0, 1));
    }

    [Test]
    public async Task FloodFill_SingleCodelAndDegenerateScratch()
    {
        var scratch = new FloodFillScratch(1, 1);
        await Assert.That(scratch.FloodFill([PietColor.Red], 1, 1, 0, 0)).IsEqualTo(1);
        await Assert.That(scratch.Edge(0, 0)).IsEqualTo((0, 0));
        await Assert.That(scratch.Edge(3, 1)).IsEqualTo((0, 0));

        // Degenerate dimensions allocate empty scratch instead of
        // throwing, keeping the caller's indexing failure mode.
        _ = new FloodFillScratch(0, 0);
        _ = new FloodFillScratch(-1, 1);
        _ = new FloodFillScratch(1, -1);
    }

    [Test]
    public async Task FloodFill_ReusedScratchDoesNotLeakPreviousFill()
    {
        var scratch = new FloodFillScratch(4, 3);
        await Assert.That(scratch.FloodFill(Codels, 4, 3, 1, 1)).IsEqualTo(9);

        // The Black codels at (2, 0) and (2, 1) form their own
        // block; stale generation stamps from the Red fill must
        // not shrink or grow it.
        await Assert.That(scratch.FloodFill(Codels, 4, 3, 2, 0)).IsEqualTo(2);
        await Assert.That(scratch.Edge(0, 0)).IsEqualTo((2, 0));
        await Assert.That(scratch.Edge(1, 0)).IsEqualTo((2, 1));

        // And the Red block still fills completely afterwards.
        await Assert.That(scratch.FloodFill(Codels, 4, 3, 3, 0)).IsEqualTo(9);
    }

    [Test]
    public async Task FloodFill_GenerationOverflowResetsStamps()
    {
        var scratch = new FloodFillScratch(4, 3);
        await Assert.That(scratch.FloodFill(Codels, 4, 3, 1, 1)).IsEqualTo(9);

        // Drive the generation to the brink of wrapping onto stale
        // stamps; the next fill must clear and restart instead.
        typeof(FloodFillScratch)
            .GetField("generation", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(scratch, int.MaxValue - 1);

        await Assert.That(scratch.FloodFill(Codels, 4, 3, 1, 1)).IsEqualTo(9);
        await Assert.That(scratch.FloodFill(Codels, 4, 3, 2, 0)).IsEqualTo(2);
    }

    [Test]
    public async Task FloodFill_ReusedScratchAllocatesNothing()
    {
        var scratch = new FloodFillScratch(4, 3);

        // Warm up JIT / tiering so the measured loop only sees the
        // fill itself.
        var total = 0;
        for (var i = 0; i < 100; i++)
            total += scratch.FloodFill(Codels, 4, 3, 1, 1);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            total += scratch.FloodFill(Codels, 4, 3, 1, 1);
            total += scratch.Edge(i % 4, i % 2).X;
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        await Assert.That(total).IsGreaterThan(0);
        await Assert.That(allocated).IsEqualTo(0);
    }

    [Test]
    public async Task Edge_RejectsDirectionPointerOutsideRange()
    {
        var scratch = new FloodFillScratch(4, 3);
        scratch.FloodFill(Codels, 4, 3, 1, 1);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Task.FromResult(scratch.Edge(4, 0)));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Task.FromResult(scratch.Edge(-1, 0)));
    }
}
