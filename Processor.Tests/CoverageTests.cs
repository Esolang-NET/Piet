using Esolang.Piet.Parser;
using System.Reflection;
using TUnit.Assertions.Enums;
using static Esolang.Processor.IOEvent;

namespace Esolang.Piet.Processor.Tests;

// Systematic Piet++ executor coverage: a one-row program builder emits
// color blocks whose transitions encode each Piet++ command, plus the
// defensive white-slide / edge-selection guards of the Piet processor.
public sealed class ProcessorCoverageTests
{
    // Piet++ command indices (cmd = DG*16 + DR*4 + DB).
    const int Noop = 0;
    const int Dup = 1;
    const int PushDown = 2;
    const int Add = 3;
    const int PushInt = 4;
    const int Roll = 5;
    const int PullUp = 6;
    const int Subtract = 7;
    const int PushStack = 8;
    const int RollContext = 9;
    const int Up = 10;
    const int Multiply = 11;
    const int Pop = 12;
    const int PushUp = 13;
    const int Down = 14;
    const int Divide = 15;
    const int Mod = 16;
    const int Equal = 17;
    const int InChar = 18;
    const int Read = 19;
    const int Negate = 20;
    const int Lesser = 21;
    const int OutInt = 22;
    const int Write = 23;
    const int Not = 24;
    const int Size = 25;
    const int OutChar = 26;
    const int Pointer = 27;
    const int Greater = 28;
    const int InInt = 29;
    const int Depth = 30;
    const int Toggle = 31;

    // Builds a Piet++ program from command steps. Each step is a block
    // of BlockSize codels; leaving the block executes Command (PushInt
    // pushes the block size). The final block extends into a second row
    // in an L shape so the interpreter is trapped there and terminates.
    static PietProgram PlusPlusProgram(params (int Command, int BlockSize)[] steps)
    {
        var r = 1;
        var g = 1;
        var b = 1;
        var row = new List<byte>();
        foreach (var (command, blockSize) in steps)
        {
            var color = (byte)(r * 16 + g * 4 + b);
            for (var i = 0; i < blockSize; i++)
                row.Add(color);

            var dg = command / 16;
            var dr = command % 16 / 4;
            var db = command % 4;
            var nextR = (r + dr) % 4;
            var nextB = (b + db) % 4;
            // DG is the green difference modulo 2, so two green values
            // encode each command; pick one that is neither black (0)
            // nor white (63) and differs from the current color.
            foreach (var offset in dg == 0 ? (int[])[0, 2] : [1, 3])
            {
                var nextG = (g + offset) % 4;
                var nextColor = nextR * 16 + nextG * 4 + nextB;
                if (nextColor is not (0 or 63) && nextColor != color)
                {
                    r = nextR;
                    g = nextG;
                    b = nextB;
                    break;
                }
            }
        }
        var final = (byte)(r * 16 + g * 4 + b);
        row.Add(final);
        var width = row.Count;
        var codels = new PietColor[width * 2];
        for (var x = 0; x < width; x++)
            codels[x] = (PietColor)row[x];
        codels[width + width - 3] = (PietColor)final;
        codels[width + width - 2] = (PietColor)final;
        codels[width + width - 1] = (PietColor)final;
        return new PietProgram(width, 2, codels);
    }

    static (int Command, int BlockSize) Push(int value) => (PushInt, value);
    static (int Command, int BlockSize) Cmd(int command) => (command, 1);

    static async Task<List<string>> RunPlusPlus(
        PietProgram program, int[]? intInputs = null, char[]? charInputs = null,
        CancellationToken cancellationToken = default)
    {
        var processor = new PietProcessor(program, LanguageType.PietPlusPlus);
        var outputs = new List<string>();
        var intIndex = 0;
        var charIndex = 0;
        await foreach (var ioEvent in processor.RunAsyncEnumerable(cancellationToken: cancellationToken))
        {
            switch (ioEvent)
            {
                case InputIntEvent inputInt:
                    if (intInputs is not null && intIndex < intInputs.Length)
                        inputInt.Write(intInputs[intIndex++]);
                    break;
                case InputCharEvent inputChar:
                    if (charInputs is not null && charIndex < charInputs.Length)
                        inputChar.Write(charInputs[charIndex++]);
                    break;
                case OutputIntEvent outputInt:
                    outputs.Add($"int:{outputInt.Output}");
                    break;
                case OutputCharEvent outputChar:
                    outputs.Add($"char:{outputChar.Output}");
                    break;
                case EndEvent:
                    break;
            }
        }
        return outputs;
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietPlusPlus_ArithmeticCommands(CancellationToken CancellationToken)
    {
        var program = PlusPlusProgram(
            Push(6), Push(3), Cmd(Add), Cmd(OutInt),
            Push(6), Push(3), Cmd(Subtract), Cmd(OutInt),
            Push(6), Push(3), Cmd(Multiply), Cmd(OutInt),
            Push(7), Push(2), Cmd(Divide), Cmd(OutInt),
            Push(7), Push(3), Cmd(Mod), Cmd(OutInt),
            Push(5), Cmd(Negate), Cmd(OutInt),
            Cmd(Depth), Cmd(Not), Cmd(OutInt),
            Push(5), Cmd(Not), Cmd(OutInt),
            Push(3), Push(3), Cmd(Equal), Cmd(OutInt),
            Push(2), Push(3), Cmd(Lesser), Cmd(OutInt),
            Push(3), Push(2), Cmd(Greater), Cmd(OutInt));
        var outputs = await RunPlusPlus(program, cancellationToken: CancellationToken);
        await Assert.That(outputs).IsEquivalentTo(
            (string[])["int:9", "int:3", "int:18", "int:3", "int:1", "int:-5",
                "int:1", "int:0", "int:1", "int:1", "int:1"],
            CollectionOrdering.Matching);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietPlusPlus_DivideAndModByZero_RestoreStack(CancellationToken CancellationToken)
    {
        // Depth pushes 0 at the top level.
        var program = PlusPlusProgram(
            Push(8), Cmd(Depth), Cmd(Divide), Cmd(OutInt), Cmd(OutInt),
            Push(8), Cmd(Depth), Cmd(Mod), Cmd(OutInt), Cmd(OutInt));
        var outputs = await RunPlusPlus(program, cancellationToken: CancellationToken);
        await Assert.That(outputs).IsEquivalentTo(
            (string[])["int:0", "int:8", "int:0", "int:8"], CollectionOrdering.Matching);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietPlusPlus_StackCommands(CancellationToken CancellationToken)
    {
        var program = PlusPlusProgram(
            Cmd(Noop), Cmd(RollContext), Cmd(Read), Cmd(Write),
            Push(7), Cmd(Dup), Cmd(OutInt), Cmd(OutInt),
            Push(7), Push(9), Cmd(Pop), Cmd(OutInt),
            // Roll [1, 2, 3] with depth 3, rolls 1 -> [3, 1, 2].
            Push(1), Push(2), Push(3), Push(3), Push(1), Cmd(Roll),
            Cmd(OutInt), Cmd(OutInt), Cmd(OutInt));
        var outputs = await RunPlusPlus(program, cancellationToken: CancellationToken);
        await Assert.That(outputs).IsEquivalentTo(
            (string[])["int:7", "int:7", "int:7", "int:2", "int:1", "int:3"],
            CollectionOrdering.Matching);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietPlusPlus_NestedStackNavigation(CancellationToken CancellationToken)
    {
        var program = PlusPlusProgram(
            Cmd(PushStack), Cmd(Size), Cmd(OutInt),          // size of [] -> 0
            Push(7), Cmd(PushDown), Cmd(Size), Cmd(OutInt),  // [7] size -> 1
            Cmd(PullUp), Cmd(OutInt),                        // pull 7 up -> 7
            Cmd(Down), Cmd(Depth), Cmd(OutInt),              // inside -> depth 1
            Push(7), Push(9), Cmd(PushUp), Cmd(Up), Cmd(OutInt), // 9 pushed to parent
            Cmd(PullUp), Cmd(OutInt));                       // pull 7 up again
        var outputs = await RunPlusPlus(program, cancellationToken: CancellationToken);
        await Assert.That(outputs).IsEquivalentTo(
            (string[])["int:0", "int:1", "int:7", "int:1", "int:9", "int:7"],
            CollectionOrdering.Matching);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietPlusPlus_NestedStackGuards(CancellationToken CancellationToken)
    {
        // Each navigation command on an unsuitable stack is a no-op;
        // the program still terminates and outputs the marker.
        var program = PlusPlusProgram(
            Cmd(Up), Cmd(PushUp), Cmd(Down), Cmd(PullUp), Cmd(Size),
            Push(1), Push(2), Cmd(PushDown), Cmd(Pop), Cmd(Pop),
            Cmd(PushStack), Cmd(PullUp), Cmd(Pop),
            Push(65), Cmd(OutChar));
        var outputs = await RunPlusPlus(program, cancellationToken: CancellationToken);
        await Assert.That(outputs).IsEquivalentTo(
            (string[])["char:A"], CollectionOrdering.Matching);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietPlusPlus_InputCommands(CancellationToken CancellationToken)
    {
        var program = PlusPlusProgram(
            Cmd(InInt), Cmd(OutInt), Cmd(InChar), Cmd(OutChar));
        var outputs = await RunPlusPlus(program, intInputs: [42], charInputs: ['Z'], cancellationToken: CancellationToken);
        await Assert.That(outputs).IsEquivalentTo(
            (string[])["int:42", "char:Z"], CollectionOrdering.Matching);

        // Input at EOF pushes nothing, so the outputs are skipped.
        outputs = await RunPlusPlus(program, cancellationToken: CancellationToken);
        await Assert.That(outputs).IsEmpty();
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietPlusPlus_PointerAndToggle(CancellationToken CancellationToken)
    {
        // Pointer with a multiple of 4 keeps DP pointing right; Toggle
        // flips CC, which does not affect a one-row program.
        var program = PlusPlusProgram(
            Push(4), Cmd(Pointer), Push(65), Cmd(OutChar),
            Push(1), Cmd(Toggle), Push(66), Cmd(OutChar),
            Push(2), Cmd(Toggle), Push(67), Cmd(OutChar));
        var outputs = await RunPlusPlus(program, cancellationToken: CancellationToken);
        await Assert.That(outputs).IsEquivalentTo(
            (string[])["char:A", "char:B", "char:C"], CollectionOrdering.Matching);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task PietPlusPlus_WhiteSlide(CancellationToken CancellationToken)
    {
        // Color -> white -> color block that traps the interpreter.
        // The final block's left edge faces black above and below the
        // white entry row, so the retry attempts cannot slide back.
        var program = new PietProgram(4, 3,
        [
            PietColor.Black, PietColor.Black, (PietColor)22, (PietColor)22,
            (PietColor)21, (PietColor)63, (PietColor)22, (PietColor)22,
            PietColor.Black, PietColor.Black, (PietColor)22, (PietColor)22,
        ]);
        var outputs = await RunPlusPlus(program, cancellationToken: CancellationToken);
        await Assert.That(outputs).IsEmpty();

        // White slide running into black: no move is possible.
        var blocked = new PietProgram(3, 1, [(PietColor)21, (PietColor)63, PietColor.Black]);
        outputs = await RunPlusPlus(blocked, cancellationToken: CancellationToken);
        await Assert.That(outputs).IsEmpty();
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Piet_IoCommands(CancellationToken CancellationToken)
    {
        // One-row Piet program: Push 65, OutChar, InInt, OutInt,
        // InChar, OutChar. Command index = hueDiff * 3 + lightnessDiff.
        (int Command, int BlockSize)[] steps =
            [(1, 65), (17, 1), (14, 1), (16, 1), (15, 1), (17, 1)];
        var hue = 0;
        var lightness = 0;
        var row = new List<PietColor>();
        foreach (var (command, blockSize) in steps)
        {
            var color = (PietColor)(2 + hue * 3 + lightness);
            for (var i = 0; i < blockSize; i++)
                row.Add(color);
            hue = (hue + command / 3) % 6;
            lightness = (lightness + command % 3) % 3;
        }
        var final = (PietColor)(2 + hue * 3 + lightness);
        row.Add(final);
        var width = row.Count;
        var codels = new PietColor[width * 2];
        row.CopyTo(codels, 0);
        codels[width + width - 3] = final;
        codels[width + width - 2] = final;
        codels[width + width - 1] = final;
        var program = new PietProgram(width, 2, codels);

        var processor = new PietProcessor(program);
        var outputs = new List<string>();
        await foreach (var ioEvent in processor.RunAsyncEnumerable(
            cancellationToken: CancellationToken))
        {
            switch (ioEvent)
            {
                case InputIntEvent inputInt:
                    inputInt.Write(42);
                    break;
                case InputCharEvent inputChar:
                    inputChar.Write('Z');
                    break;
                case OutputIntEvent outputInt:
                    outputs.Add($"int:{outputInt.Output}");
                    break;
                case OutputCharEvent outputChar:
                    outputs.Add($"char:{outputChar.Output}");
                    break;
            }
        }
        await Assert.That(outputs).IsEquivalentTo(
            (string[])["char:A", "int:42", "char:Z"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task PrivateGuards_SlideWhiteVisitedAndFindEdge()
    {
        // A DP outside 0-3 makes SlideWhite revisit its start cell,
        // which the visited set reports as a failed slide.
        var slideWhite = typeof(PietProcessor)
            .GetMethod("SlideWhite", BindingFlags.NonPublic | BindingFlags.Static)!;
        var args = new object[] { new[] { PietColor.White }, 1, 1, 0, 0, 4 };
        await Assert.That((bool)slideWhite.Invoke(null, args)!).IsFalse();

        var executorType = typeof(PietProcessor).Assembly
            .GetType("Esolang.Piet.Processor.PietPlusPlusExecutor")!;
        var plusPlusSlide = executorType
            .GetMethod("SlideWhite", BindingFlags.NonPublic | BindingFlags.Static)!;
        args = [new[] { (PietColor)63 }, 1, 1, 0, 0, 4];
        await Assert.That((bool)plusPlusSlide.Invoke(null, args)!).IsFalse();

        // FindEdge rejects a DP outside 0-3.
        var findEdge = typeof(PietProcessor)
            .GetMethod("FindEdge", BindingFlags.NonPublic | BindingFlags.Static)!;
        var block = new List<(int x, int y)> { (0, 0), (1, 0) };
        try
        {
            findEdge.Invoke(null, [block, 4, 0]);
            throw new InvalidOperationException("FindEdge should have thrown.");
        }
        catch (TargetInvocationException ex)
        {
            await Assert.That(ex.InnerException).IsTypeOf<InvalidOperationException>();
        }
    }

    [Test]
    public async Task ExecuteCommand_NoopAndIoCommands()
    {
        // Command 0 is a no-op; commands 14-17 are handled by the event
        // processor, so ExecuteCommand leaves the stack untouched.
        var executeCommand = typeof(PietProcessor)
            .GetMethod("ExecuteCommand", BindingFlags.NonPublic | BindingFlags.Static)!;
        var stack = new List<int> { 1, 2 };
        foreach (var command in (int[])[0, 14, 15, 16, 17])
        {
            var args = new object[] { command / 3, command % 3, 1, stack, 0, 0 };
            executeCommand.Invoke(null, args);
        }
        await Assert.That(stack).IsEquivalentTo((int[])[1, 2], CollectionOrdering.Matching);
    }
}
