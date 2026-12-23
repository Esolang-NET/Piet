using Esolang.Piet.Parser;
using Esolang.Processor;
using static Esolang.Processor.IOEvent;

namespace Esolang.Piet.Processor;

public sealed partial class PietProcessor : IEventProcessor
{
    /// <inheritdoc/>
    public async IAsyncEnumerable<IOEvent> RunAsyncEnumerable(bool emitStepEvents = false, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (!context.TryBeginRun())
            throw new InvalidOperationException(
                "This PietContext is already running; one context must not be shared by concurrent runs.");
        try
        {
            await foreach (var ioEvent in RunCoreAsyncEnumerable(emitStepEvents, cancellationToken).ConfigureAwait(false))
                yield return ioEvent;
        }
        finally
        {
            context.EndRun();
        }
    }

    async IAsyncEnumerable<IOEvent> RunCoreAsyncEnumerable(bool emitStepEvents, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        context.ResetRunState();
        if (context.Language == LanguageType.PietPlusPlus)
        {
            await foreach (var ev in PietPlusPlusExecutor.RunAsyncEnumerable(context, emitStepEvents, cancellationToken).ConfigureAwait(false))
                yield return ev;
            yield break;
        }

        const byte black = (byte)PietColor.Black;
        const byte white = (byte)PietColor.White;

        var program = context.Program;
        var width = program.Width;
        var height = program.Height;

        // Seed from the context: the initial state, or the resumed
        // state when the context carries one. The stack list is
        // adopted (and mutated) by this run.
        var dp = context.SeedDirectionPointer;
        var cc = context.SeedCodelChooser;
        var cx = context.SeedX;
        var cy = context.SeedY;
        var stack = context.SeedStack ?? [];

        // One flood-fill scratch for the whole run: each step's
        // block count / edge selection reuses it and allocates
        // nothing. Created on the first step, so a run cancelled
        // before it starts allocates nothing for it.
        FloodFillScratch? floodFill = null;

        while (!cancellationToken.IsCancellationRequested)
        {
            var blockColor = (byte)program[cx, cy];
            floodFill ??= new FloodFillScratch(width, height);
            var blockSize = floodFill.FloodFill(program.Codels, width, height, cx, cy);
            var moved = false;
            PietStepInfo? stepInfo = null;

            for (var attempt = 0; attempt < 8; attempt++)
            {
                var (x, y) = floodFill.Edge(dp, cc);
                var nx = x + DpDx(dp);
                var ny = y + DpDy(dp);

                if (nx < 0 || nx >= width || ny < 0 || ny >= height
                    || (byte)program[nx, ny] == black)
                {
                    ApplyRetry(attempt, ref dp, ref cc);
                    continue;
                }

                var nextColor = (byte)program[nx, ny];
                if (nextColor == white)
                {
                    var wx = nx;
                    var wy = ny;
                    if (SlideWhite(program.Codels, width, height, ref wx, ref wy, dp))
                    {
                        CheckStepLimit(context);
                        // Sliding through white executes no command; the
                        // step enters the color the slide landed on.
                        stepInfo = new PietStepInfo(
                            null, (PietColor)blockColor, program[wx, wy],
                            blockSize, cx, cy, wx, wy);
                        cx = wx;
                        cy = wy;
                        moved = true;
                    }
                    else
                    {
                        ApplyRetry(attempt, ref dp, ref cc);
                    }

                    break;
                }

                CheckStepLimit(context);

                string? commandName = null;
                if (blockColor >= 2 && nextColor >= 2)
                {
                    var hDiff = ((HueTable[nextColor] - HueTable[blockColor]) % 6 + 6) % 6;
                    var lDiff = ((LightnessTable[nextColor] - LightnessTable[blockColor]) % 3 + 3) % 3;

                    var commandIndex = hDiff * 3 + lDiff;
                    commandName = CommandNames[commandIndex];

                    // Matching old mapping:
                    // 14: Input Int, 15: Input Char, 16: Output Int, 17: Output Char
                    if (commandIndex == 14) // Input Int
                    {
                        int? value = null;
                        var ev = InputInt(v => value = v);
                        yield return ev;
                        if (value.HasValue)
                        {
                            stack.Add(value.Value);
                        }
                    }
                    else if (commandIndex == 15) // Input Char
                    {
                        char? value = null;
                        var ev = InputChar(v => value = v);
                        yield return ev;
                        if (value.HasValue)
                        {
                            stack.Add(value.Value);
                        }
                    }
                    else if (commandIndex == 16) // Output Int
                    {
                        if (stack.Count >= 1)
                        {
                            var val = stack[^1];
                            yield return OutputInt(val);
                            Pop(stack);
                        }
                    }
                    else if (commandIndex == 17) // Output Char
                    {
                        if (stack.Count >= 1)
                        {
                            var val = stack[^1];
                            yield return OutputChar((char)val);
                            Pop(stack);
                        }
                    }
                    else
                    {
                        ExecuteCommand(hDiff, lDiff, blockSize, stack, ref dp, ref cc);
                    }
                }

                stepInfo = new PietStepInfo(
                    commandName, (PietColor)blockColor, (PietColor)nextColor,
                    blockSize, cx, cy, nx, ny);
                cx = nx;
                cy = ny;
                moved = true;
                break;
            }

            if (!moved)
            {
                // Trapped: record the final direction pointer / codel
                // chooser after the blocked-move retries.
                context.UpdateTrapped(dp, cc);
                break;
            }

            // The step (including any I/O events it produced above) is
            // complete; record its boundary before marking it.
            context.UpdateBoundary(cx, cy, dp, cc, stack, stepInfo!);
            if (emitStepEvents)
                yield return Step(context.Steps);
        }

        yield return End(0);
    }
}
