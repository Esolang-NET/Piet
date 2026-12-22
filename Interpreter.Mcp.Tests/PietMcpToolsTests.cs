using Esolang.Piet.Processor;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace Esolang.Piet.Interpreter.Mcp.Tests;

public class PietMcpToolsTests
{
    // Piet command indices (hue difference * 3 + lightness difference).
    const int Push = 1;
    const int InInt = 14;
    const int InChar = 15;
    const int OutInt = 16;
    const int OutChar = 17;

    // Builds a one-row ascii-piet program: each step emits a block of the
    // current color (BlockSize codels), then transitions by the command.
    // The final block extends into a second row so the interpreter is
    // trapped there and the program terminates.
    internal static string Program(params (int Command, int BlockSize)[] steps)
    {
        // [hue][lightness] ascii-piet characters; uppercase is the EOL marker.
        string[][] colors =
        [
            ["t", "l", "d"], // red
            ["v", "n", "f"], // yellow
            ["r", "j", "b"], // green
            ["s", "k", "c"], // cyan
            ["q", "i", "a"], // blue
            ["u", "m", "e"], // magenta
        ];
        var hue = 0;
        var lightness = 0;
        var row = new StringBuilder();
        foreach (var (command, blockSize) in steps)
        {
            row.Append(colors[hue][lightness][0], blockSize);
            hue = (hue + command / 3) % 6;
            lightness = (lightness + command % 3) % 3;
        }
        var final = colors[hue][lightness];
        row.Append(final.ToUpperInvariant());
        var width = row.Length;
        return row + new string(' ', width - 3) + final + final + final.ToUpperInvariant();
    }

    internal static string OutputCharProgram(char c) => Program((Push, c), (OutChar, 1));

    // Builds a Piet++ ascii-piet++ program executing the given commands
    // in order, mirroring Program: each step leaves a block of
    // BlockSize codels, and the final block extends into a second row
    // so the interpreter is trapped there. Colors start at index 1 and
    // follow cmd = DG*16 + DR*4 + DB.
    internal static string PietPlusPlusProgram(params (int Command, int BlockSize)[] steps)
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
        static char CharOf(int color) => color switch
        {
            0 => ' ',
            >= 1 and <= 10 => (char)('0' + color - 1),
            >= 11 and <= 36 => (char)('a' + color - 11),
            >= 37 and <= 62 => (char)('A' + color - 37),
            _ => '~',
        };
        var row = new StringBuilder();
        for (var i = 0; i < steps.Length; i++)
            row.Append(CharOf(colors[i]), steps[i].BlockSize);
        var final = CharOf(colors[^1]);
        row.Append(final);
        var width = row.Length;
        return row + "|" + new string(' ', width - 3) + new string(final, 3) + "|";
    }

    [Test]
    public async Task RunAsync_OutputChar_Completes()
    {
        var result = await PietMcpTools.RunAsync(OutputCharProgram('A'));

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.OutputText).IsEqualTo("A");
        await Assert.That(result.Truncated).IsFalse();
        await Assert.That(result.Error).IsNull();
    }

    [Test]
    public async Task RunAsync_OutputInt_AppendsNewline()
    {
        var result = await PietMcpTools.RunAsync(Program((Push, 42), (OutInt, 1)));

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.OutputText).IsEqualTo("42\n");
    }

    [Test]
    public async Task RunAsync_EchoCharInput_Completes()
    {
        var result = await PietMcpTools.RunAsync(Program((InChar, 1), (OutChar, 1)), input: "Z");

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.OutputText).IsEqualTo("Z");
    }

    [Test]
    public async Task RunAsync_EchoIntInput_Completes()
    {
        var result = await PietMcpTools.RunAsync(Program((InInt, 1), (OutInt, 1)), input: "123\n");

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.OutputText).IsEqualTo("123\n");
    }

    [Test]
    public async Task RunAsync_CharInputAtEof_PushesNothing()
    {
        var result = await PietMcpTools.RunAsync(Program((InChar, 1), (OutChar, 1)));

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.OutputText).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task RunAsync_UnparsableIntInput_PushesNothing()
    {
        var result = await PietMcpTools.RunAsync(Program((InInt, 1), (OutInt, 1)), input: "abc\n");

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.OutputText).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task RunAsync_InfiniteLoop_TimesOut()
    {
        // 2x2 color ring: the interpreter circulates forever, so
        // the timeout status is guaranteed at any budget (the step
        // cap cannot be reached first); no speed assumption.
        var result = await PietMcpTools.RunAsync(
            "lNkJ", timeoutMs: 300, maxSteps: PietMcpTools.MaxStepsCap);

        await Assert.That(result.Status).IsEqualTo("timeout");
    }

    [Test]
    public async Task RunAsync_InfiniteLoop_HitsStepLimit()
    {
        // 2x2 color ring: the interpreter circulates forever, so the step
        // limit (not the timeout) must stop it.
        var result = await PietMcpTools.RunAsync("lNkJ", maxSteps: 100, timeoutMs: 30_000);

        await Assert.That(result.Status).IsEqualTo("step_limit");
        await Assert.That(result.Steps).IsEqualTo(100);
        await Assert.That(result.Error).IsNotNull();
    }

    [Test]
    public async Task RunAsync_Completed_ReportsSteps()
    {
        var result = await PietMcpTools.RunAsync(OutputCharProgram('A'));

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.Steps).IsGreaterThanOrEqualTo(2);
    }

    [Test]
    public async Task RunAsync_StepLimitBeforeOutput_ProducesNoOutput()
    {
        // Push is step 1; the output transition would be step 2.
        var result = await PietMcpTools.RunAsync(OutputCharProgram('A'), maxSteps: 1, timeoutMs: 30_000);

        await Assert.That(result.Status).IsEqualTo("step_limit");
        await Assert.That(result.Steps).IsEqualTo(1);
        await Assert.That(result.OutputText).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task RunAsync_NonPositiveMaxSteps_IsInvalidRequest()
    {
        var result = await PietMcpTools.RunAsync(OutputCharProgram('A'), maxSteps: 0);

        await Assert.That(result.Status).IsEqualTo("invalid_request");
        await Assert.That(result.Steps).IsEqualTo(0);
    }

    [Test]
    public async Task RunAsync_AsciiPietPlusPlus_HitsStepLimit()
    {
        var source = new string('0', 65) + "gS|" + new string(' ', 64) + "SSS|";
        var result = await PietMcpTools.RunAsync(
            source, format: "ascii-piet++", maxSteps: 1, timeoutMs: 30_000);

        await Assert.That(result.Status).IsEqualTo("step_limit");
        await Assert.That(result.Steps).IsEqualTo(1);
        await Assert.That(result.OutputText).IsEqualTo(string.Empty);
        await Assert.That(result.Error).IsNotNull();
    }

    [Test]
    public async Task RunAsync_StepLimit_PreservesPriorOutput()
    {
        // Push + output + push complete within 3 steps; the second output
        // transition exceeds the limit, but prior output is kept.
        var source = Program((Push, 'A'), (OutChar, 1), (Push, 'A'), (OutChar, 1));
        var result = await PietMcpTools.RunAsync(source, timeoutMs: 30_000, maxSteps: 3);

        await Assert.That(result.Status).IsEqualTo("step_limit");
        await Assert.That(result.Steps).IsEqualTo(3);
        await Assert.That(result.OutputText).IsEqualTo("A");
    }

    [Test]
    public async Task RunAsync_OutputOverLimit_HitsOutputLimit()
    {
        var source = Program((Push, 'A'), (OutChar, 1), (Push, 'A'), (OutChar, 1));
        var result = await PietMcpTools.RunAsync(source, maxOutputBytes: 1);

        await Assert.That(result.Status).IsEqualTo("output_limit");
        await Assert.That(result.OutputText).IsEqualTo("A");
        await Assert.That(result.Truncated).IsTrue();
    }

    [Test]
    public async Task RunAsync_ExactlyAtOutputLimit_Completes()
    {
        var source = Program((Push, 'A'), (OutChar, 1), (Push, 'A'), (OutChar, 1));
        var result = await PietMcpTools.RunAsync(source, maxOutputBytes: 2);

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.OutputText).IsEqualTo("AA");
    }

    [Test]
    public async Task RunAsync_UnknownSourceChar_IsParseError()
    {
        var result = await PietMcpTools.RunAsync("xyz");

        await Assert.That(result.Status).IsEqualTo("parse_error");
        await Assert.That(result.Error).IsNotNull();
    }

    [Test]
    public async Task RunAsync_EmptySource_IsParseError()
    {
        var result = await PietMcpTools.RunAsync(string.Empty);

        await Assert.That(result.Status).IsEqualTo("parse_error");
    }

    [Test]
    public async Task RunAsync_UnknownFormat_IsInvalidRequest()
    {
        var result = await PietMcpTools.RunAsync(OutputCharProgram('A'), format: "png");

        await Assert.That(result.Status).IsEqualTo("invalid_request");
    }

    [Test]
    public async Task RunAsync_NonPositiveLimit_IsInvalidRequest()
    {
        var result = await PietMcpTools.RunAsync(OutputCharProgram('A'), timeoutMs: 0);

        await Assert.That(result.Status).IsEqualTo("invalid_request");
    }

    [Test]
    public async Task RunAsync_AsciiPietPlusPlus_OutputChar_Completes()
    {
        // Piet++: push 65 (block of color 0), then out-char via color 17 -> 55.
        var source = new string('0', 65) + "gS|" + new string(' ', 64) + "SSS|";
        // Explicit timeout cap: the default 5s budget intermittently
        // expired on the Windows CI runner under parallel test load,
        // even though this program completes in a few steps.
        var result = await PietMcpTools.RunAsync(
            source, format: "ascii-piet++", timeoutMs: 30_000);

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.OutputText).IsEqualTo("A");
    }

    [Test]
    public async Task RunAsync_AsciiPietPlusPlus_WhiteOnly_Completes()
    {
        var result = await PietMcpTools.RunAsync("~|", format: "ascii-piet++");

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.OutputText).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task RunAsync_RectangleExpansionOverCap_IsInvalidRequest()
    {
        // One long row plus many short rows: the parser pads every row to
        // the widest, so this ~3k-character source would expand to over
        // 2,000,000 codels. It must be rejected before parsing.
        var source = new string('a', 2000) + "A" + new string('A', 1000);
        var result = await PietMcpTools.RunAsync(source);

        await Assert.That(result.Status).IsEqualTo("invalid_request");
        await Assert.That(result.Error).Contains("codels");
    }

    [Test]
    public async Task RunAsync_AsciiPietPlusPlus_RectangleExpansionOverCap_IsInvalidRequest()
    {
        var source = new string('0', 2000) + "|" + string.Concat(Enumerable.Repeat("0|", 1000));
        var result = await PietMcpTools.RunAsync(source, format: "ascii-piet++");

        await Assert.That(result.Status).IsEqualTo("invalid_request");
        await Assert.That(result.Error).Contains("codels");
    }

    [Test]
    public async Task RunAsync_RectangleExactlyAtCap_IsAccepted()
    {
        // 1000 rows of 1000 codels = exactly the 1,000,000 codel cap
        // (and exactly the source length cap). A single color block
        // traps the interpreter, so the run completes.
        var source = string.Concat(Enumerable.Repeat(new string('l', 999) + "L", 1000));
        // Explicit timeout cap: parsing ~1M codels intermittently
        // exceeded the default 5s budget on the Windows CI runner
        // under parallel test load.
        var result = await PietMcpTools.RunAsync(source, timeoutMs: 30_000);

        await Assert.That(result.Status).IsEqualTo("completed");
    }

    [Test]
    public async Task RunAsync_AsciiPietPlusPlus_RectangleUnderCap_IsAccepted()
    {
        // 1000 rows of 999 codels = 999,000 codels, under the cap.
        var source = string.Concat(Enumerable.Repeat(new string('0', 999) + "|", 1000));
        // Explicit timeout cap: parsing ~1M codels intermittently
        // exceeded the default 5s budget on the Windows CI runner
        // under parallel test load.
        var result = await PietMcpTools.RunAsync(
            source, format: "ascii-piet++", timeoutMs: 30_000);

        await Assert.That(result.Status).IsEqualTo("completed");
    }

    [Test]
    public async Task RunAsync_NullSource_IsInvalidRequest()
    {
        var result = await PietMcpTools.RunAsync(null!);

        await Assert.That(result.Status).IsEqualTo("invalid_request");
    }

    [Test]
    public async Task RunAsync_SourceOverLengthCap_IsInvalidRequest()
    {
        var result = await PietMcpTools.RunAsync(
            new string('l', PietMcpTools.MaxSourceLength + 1));

        await Assert.That(result.Status).IsEqualTo("invalid_request");
    }

    [Test]
    public async Task RunAsync_InputOverLengthCap_IsInvalidRequest()
    {
        var result = await PietMcpTools.RunAsync(
            OutputCharProgram('A'),
            input: new string('x', PietMcpTools.MaxInputLength + 1));

        await Assert.That(result.Status).IsEqualTo("invalid_request");
    }

    [Test]
    public async Task RunAsync_NonAsciiSource_IsParseError()
    {
        var result = await PietMcpTools.RunAsync("\u00e9");

        await Assert.That(result.Status).IsEqualTo("parse_error");
        await Assert.That(result.Error).IsNotNull();
    }

    [Test]
    public async Task RunAsync_IntOutputOverLimit_HitsOutputLimit()
    {
        var result = await PietMcpTools.RunAsync(
            Program((Push, 42), (OutInt, 1)), maxOutputBytes: 1);

        await Assert.That(result.Status).IsEqualTo("output_limit");
        await Assert.That(result.OutputText).IsEqualTo("4");
        await Assert.That(result.Truncated).IsTrue();
    }

    [Test]
    public async Task RunAsync_IntInputAtEof_PushesNothing()
    {
        var result = await PietMcpTools.RunAsync(Program((InInt, 1), (OutInt, 1)));

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.OutputText).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task RunAsync_DivideOverflow_IsRuntimeError()
    {
        // Command 6 is Divide; int.MinValue / -1 overflows.
        var result = await PietMcpTools.RunAsync(
            Program((InInt, 1), (InInt, 1), (6, 1), (OutInt, 1)),
            input: "-2147483648\n-1\n");

        await Assert.That(result.Status).IsEqualTo("runtime_error");
        await Assert.That(result.Error).IsNotNull();
    }

    [Test]
    public async Task RunAsync_SourceWithNewlines_Completes()
    {
        var result = await PietMcpTools.RunAsync(OutputCharProgram('A') + "\n");

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.OutputText).IsEqualTo("A");
    }

    [Test]
    public async Task RunAsync_AsciiPietPlusPlus_UnknownChar_IsParseError()
    {
        var result = await PietMcpTools.RunAsync("!", format: "ascii-piet++");

        await Assert.That(result.Status).IsEqualTo("parse_error");
    }

    [Test]
    public async Task RunAsync_AsciiPietPlusPlus_NoTrailingMarker_Completes()
    {
        // Explicit timeout cap: see RunAsync_AsciiPietPlusPlus_OutputChar_Completes.
        var result = await PietMcpTools.RunAsync(
            "0", format: "ascii-piet++", timeoutMs: 30_000);

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.OutputText).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task RunCore_TimeoutDuringParse_ReportsTimeout()
    {
        // Deterministic: a pre-cancelled timeout token makes the
        // parser throw on its first token check, without racing a
        // short wall-clock budget against parse speed (which used to
        // flake between the parse-timeout and execution-timeout
        // paths and intermittently leave the parse catch uncovered).
        // The source is unparseable, so a parser that stopped
        // checking the token would report parse_error, not timeout.
        var result = await PietMcpTools.RunCore(
            "!", formatPietPlusPlus: false, input: string.Empty,
            maxSteps: PietMcpTools.DefaultMaxSteps,
            timeoutMs: PietMcpTools.DefaultTimeoutMs,
            maxOutputBytes: PietMcpTools.DefaultMaxOutputBytes,
            state: null, includeStateSource: null,
            cancellationToken: CancellationToken.None,
            timeoutTokenOverride: new CancellationToken(canceled: true));

        await Assert.That(result.Status).IsEqualTo("timeout");
        await Assert.That(result.Steps).IsEqualTo(0);
    }

    [Test]
    public async Task RunAsync_PreCancelledToken_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var cancelled = false;
        try
        {
            await PietMcpTools.RunAsync(
                OutputCharProgram('A'), cancellationToken: cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        await Assert.That(cancelled).IsTrue();
    }

    [Test]
    public async Task RunAsync_CancelledDuringExecution_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        var run = PietMcpTools.RunAsync(
            "lNkJ", timeoutMs: 30_000, maxSteps: PietMcpTools.MaxStepsCap,
            cancellationToken: cancellation.Token);
        // The delay length cannot change the outcome: cancelling
        // before the first step throws the same
        // OperationCanceledException as cancelling mid-loop.
        await Task.Delay(50);
        await cancellation.CancelAsync();

        var cancelled = false;
        try
        {
            await run;
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        await Assert.That(cancelled).IsTrue();
    }


    [Test]
    public async Task StepAsync_StepsOne_PausesAfterPush()
    {
        var result = await PietMcpTools.StepAsync(OutputCharProgram('A'), steps: 1);

        await Assert.That(result.Status).IsEqualTo("paused");
        await Assert.That(result.Steps).IsEqualTo(1);
        await Assert.That(result.RequestedSteps).IsEqualTo(1);
        await Assert.That(result.OutputText).IsEqualTo(string.Empty);
        await Assert.That(result.Truncated).IsFalse();
        await Assert.That(result.InputConsumed).IsEqualTo(0);
        await Assert.That(result.WaitingForInput).IsNull();
        await Assert.That(result.Error).IsNull();

        var state = result.State!;
        await Assert.That(state.Position.X).IsEqualTo(65);
        await Assert.That(state.Position.Y).IsEqualTo(0);
        await Assert.That(state.Dp).IsEqualTo("right");
        await Assert.That(state.Cc).IsEqualTo("left");
        await Assert.That(state.BlockColor).IsEqualTo("red");
        await Assert.That(state.BlockSize).IsEqualTo(1);
        await Assert.That(state.LastCommand).IsEqualTo("push");
        await Assert.That(state.LastStep!.Command).IsEqualTo("push");
        await Assert.That(state.LastStep.FromColor).IsEqualTo("light-red");
        await Assert.That(state.LastStep.ToColor).IsEqualTo("red");
        await Assert.That(state.LastStep.BlockSize).IsEqualTo(65);
        await Assert.That(state.LastStep.From.X).IsEqualTo(0);
        await Assert.That(state.LastStep.To.X).IsEqualTo(65);
        await Assert.That(state.Stack.GetArrayLength()).IsEqualTo(1);
        await Assert.That(state.Stack[0].GetInt32()).IsEqualTo(65);
        await Assert.That(state.StackDepth).IsEqualTo(1);
        await Assert.That(state.ParentStackDepth).IsEqualTo(0);
        await Assert.That(state.StackTruncated).IsFalse();
    }

    [Test]
    public async Task StepAsync_StepsZero_ObservesInitialState()
    {
        var result = await PietMcpTools.StepAsync(OutputCharProgram('A'), steps: 0);

        await Assert.That(result.Status).IsEqualTo("paused");
        await Assert.That(result.Steps).IsEqualTo(0);
        await Assert.That(result.RequestedSteps).IsEqualTo(0);
        var state = result.State!;
        await Assert.That(state.Position.X).IsEqualTo(0);
        await Assert.That(state.Position.Y).IsEqualTo(0);
        await Assert.That(state.Dp).IsEqualTo("right");
        await Assert.That(state.Cc).IsEqualTo("left");
        await Assert.That(state.BlockColor).IsEqualTo("light-red");
        await Assert.That(state.BlockSize).IsEqualTo(65);
        await Assert.That(state.LastCommand).IsNull();
        await Assert.That(state.LastStep).IsNull();
        await Assert.That(state.Stack.GetArrayLength()).IsEqualTo(0);
        await Assert.That(state.StackDepth).IsEqualTo(0);
    }

    [Test]
    public async Task StepAsync_CompletedBeforeRequestedSteps()
    {
        var result = await PietMcpTools.StepAsync(OutputCharProgram('A'));

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.Steps).IsEqualTo(2);
        await Assert.That(result.RequestedSteps).IsEqualTo(PietMcpTools.DefaultSteps);
        await Assert.That(result.OutputText).IsEqualTo("A");
        var state = result.State!;
        await Assert.That(state.BlockColor).IsEqualTo("light-magenta");
        await Assert.That(state.LastCommand).IsEqualTo("out-char");
        await Assert.That(state.StackDepth).IsEqualTo(0);
    }

    [Test]
    public async Task StepAsync_StepsOverCap_ClampsRequestedSteps()
    {
        var result = await PietMcpTools.StepAsync(
            OutputCharProgram('A'), steps: PietMcpTools.MaxStepsCap + 1);

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.RequestedSteps).IsEqualTo(PietMcpTools.MaxStepsCap);
    }

    [Test]
    public async Task StepAsync_WaitingForCharInput_ThenAppendAndReexecute()
    {
        var source = Program((InChar, 1), (InChar, 1), (OutChar, 1));

        var waiting = await PietMcpTools.StepAsync(source, input: "A");
        await Assert.That(waiting.Status).IsEqualTo("waiting_input");
        await Assert.That(waiting.WaitingForInput!.Kind).IsEqualTo("char");
        await Assert.That(waiting.Steps).IsEqualTo(1);
        await Assert.That(waiting.InputConsumed).IsEqualTo(1);
        await Assert.That(waiting.OutputText).IsEqualTo(string.Empty);
        await Assert.That(waiting.State!.Stack[0].GetInt32()).IsEqualTo('A');
        await Assert.That(waiting.State.LastCommand).IsEqualTo("in-char");
        await Assert.That(waiting.Error).IsNull();

        var completed = await PietMcpTools.StepAsync(source, input: "AB");
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("B");
        await Assert.That(completed.InputConsumed).IsEqualTo(2);
    }

    [Test]
    public async Task StepAsync_WaitingForIntInput_UnterminatedLineNotConsumed()
    {
        var source = Program((InInt, 1), (OutInt, 1));

        var waiting = await PietMcpTools.StepAsync(source, input: "42");
        await Assert.That(waiting.Status).IsEqualTo("waiting_input");
        await Assert.That(waiting.WaitingForInput!.Kind).IsEqualTo("int");
        await Assert.That(waiting.Steps).IsEqualTo(0);
        await Assert.That(waiting.InputConsumed).IsEqualTo(0);
        await Assert.That(waiting.State!.StackDepth).IsEqualTo(0);

        var noInput = await PietMcpTools.StepAsync(source);
        await Assert.That(noInput.Status).IsEqualTo("waiting_input");
        await Assert.That(noInput.WaitingForInput!.Kind).IsEqualTo("int");

        var completed = await PietMcpTools.StepAsync(source, input: "42\n");
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("42\n");
        await Assert.That(completed.InputConsumed).IsEqualTo(3);
    }

    [Test]
    public async Task StepAsync_InputClosed_EofPushesNothing()
    {
        var charResult = await PietMcpTools.StepAsync(
            Program((InChar, 1), (OutChar, 1)), inputClosed: true);
        await Assert.That(charResult.Status).IsEqualTo("completed");
        await Assert.That(charResult.OutputText).IsEqualTo(string.Empty);
        await Assert.That(charResult.Steps).IsEqualTo(2);

        var intResult = await PietMcpTools.StepAsync(
            Program((InInt, 1), (OutInt, 1)), inputClosed: true);
        await Assert.That(intResult.Status).IsEqualTo("completed");
        await Assert.That(intResult.OutputText).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task StepAsync_InputClosed_UnterminatedFinalLineIsRead()
    {
        var result = await PietMcpTools.StepAsync(
            Program((InInt, 1), (OutInt, 1)), input: "42", inputClosed: true);

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.OutputText).IsEqualTo("42\n");
        await Assert.That(result.InputConsumed).IsEqualTo(2);
    }

    [Test]
    public async Task StepAsync_UnparsableIntLine_ConsumedAndPushesNothing()
    {
        var result = await PietMcpTools.StepAsync(
            Program((InInt, 1), (OutInt, 1)), input: "abc\n");

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.OutputText).IsEqualTo(string.Empty);
        await Assert.That(result.InputConsumed).IsEqualTo(4);
    }

    [Test]
    public async Task StepAsync_OutputLimit_RollsBackIncompleteStepOutput()
    {
        // Push 42 completes; the out-number output "42\n" does not fit
        // in 1 byte, so none of it is included and the value is still
        // on the boundary stack.
        var result = await PietMcpTools.StepAsync(
            Program((Push, 42), (OutInt, 1)), maxOutputBytes: 1);

        await Assert.That(result.Status).IsEqualTo("output_limit");
        await Assert.That(result.OutputText).IsEqualTo(string.Empty);
        await Assert.That(result.Truncated).IsTrue();
        await Assert.That(result.Steps).IsEqualTo(1);
        await Assert.That(result.State!.Stack[0].GetInt32()).IsEqualTo(42);
        await Assert.That(result.State.LastCommand).IsEqualTo("push");
        await Assert.That(result.Error).IsNotNull();
    }

    [Test]
    public async Task StepAsync_OutputLimit_KeepsCompletedOutput()
    {
        var source = Program((Push, 'A'), (OutChar, 1), (Push, 'B'), (OutChar, 1));
        var result = await PietMcpTools.StepAsync(source, maxOutputBytes: 1);

        await Assert.That(result.Status).IsEqualTo("output_limit");
        await Assert.That(result.OutputText).IsEqualTo("A");
        await Assert.That(result.Steps).IsEqualTo(3);
        await Assert.That(result.State!.Stack[0].GetInt32()).IsEqualTo('B');
    }

    [Test]
    public async Task StepAsync_NegativeSteps_IsInvalidRequestWithRequestedSteps()
    {
        var result = await PietMcpTools.StepAsync(OutputCharProgram('A'), steps: -1);

        await Assert.That(result.Status).IsEqualTo("invalid_request");
        await Assert.That(result.RequestedSteps).IsEqualTo(0);
        await Assert.That(result.State).IsNull();
        await Assert.That(result.Error).IsNotNull();
    }

    [Test]
    public async Task StepAsync_UnknownFormat_IsInvalidRequestWithRequestedSteps()
    {
        var result = await PietMcpTools.StepAsync(
            OutputCharProgram('A'), format: "png", steps: 5);

        await Assert.That(result.Status).IsEqualTo("invalid_request");
        await Assert.That(result.RequestedSteps).IsEqualTo(5);
        await Assert.That(result.State).IsNull();
    }

    [Test]
    public async Task StepAsync_NonPositiveTimeout_IsInvalidRequest()
    {
        var result = await PietMcpTools.StepAsync(
            OutputCharProgram('A'), steps: 7, timeoutMs: 0);

        await Assert.That(result.Status).IsEqualTo("invalid_request");
        await Assert.That(result.RequestedSteps).IsEqualTo(7);
    }

    [Test]
    public async Task StepAsync_NullSource_IsInvalidRequest()
    {
        var result = await PietMcpTools.StepAsync(null!, steps: 3);

        await Assert.That(result.Status).IsEqualTo("invalid_request");
        await Assert.That(result.RequestedSteps).IsEqualTo(3);
        await Assert.That(result.State).IsNull();
    }

    [Test]
    public async Task StepAsync_UnknownSourceChar_IsParseErrorWithoutState()
    {
        var result = await PietMcpTools.StepAsync("xyz", steps: 10);

        await Assert.That(result.Status).IsEqualTo("parse_error");
        await Assert.That(result.RequestedSteps).IsEqualTo(10);
        await Assert.That(result.Steps).IsEqualTo(0);
        await Assert.That(result.State).IsNull();
        await Assert.That(result.Error).IsNotNull();
    }

    [Test]
    public async Task StepCore_TimeoutDuringParse_ReportsTimeoutWithoutState()
    {
        var result = await PietMcpTools.StepCore(
            "!", formatPietPlusPlus: false, input: string.Empty,
            steps: 10, advanceSteps: null, state: null,
            includeStateSource: true, inputClosed: false,
            timeoutMs: PietMcpTools.DefaultTimeoutMs,
            maxOutputBytes: PietMcpTools.DefaultMaxOutputBytes,
            cancellationToken: CancellationToken.None,
            timeoutTokenOverride: new CancellationToken(canceled: true));

        await Assert.That(result.Status).IsEqualTo("timeout");
        await Assert.That(result.RequestedSteps).IsEqualTo(10);
        await Assert.That(result.State).IsNull();
    }

    [Test]
    public async Task StepAsync_InfiniteLoop_TimesOutWithState()
    {
        // The budget only has to outlast parsing the 4-codel
        // source and taking the first step; the loop itself never
        // terminates, so the timeout outcome does not race the
        // machine speed. 2s (not 300ms) keeps a starved CI runner
        // from spending the whole budget before the first step.
        var result = await PietMcpTools.StepAsync(
            "lNkJ", steps: PietMcpTools.MaxStepsCap, timeoutMs: 2_000);

        await Assert.That(result.Status).IsEqualTo("timeout");
        await Assert.That(result.Steps).IsGreaterThan(0);
        await Assert.That(result.State).IsNotNull();
        await Assert.That(result.Error).IsNotNull();
    }

    [Test]
    public async Task StepAsync_DivideOverflow_IsRuntimeErrorWithBoundaryState()
    {
        var result = await PietMcpTools.StepAsync(
            Program((InInt, 1), (InInt, 1), (6, 1), (OutInt, 1)),
            input: "-2147483648\n-1\n");

        await Assert.That(result.Status).IsEqualTo("runtime_error");
        await Assert.That(result.Steps).IsEqualTo(2);
        await Assert.That(result.State!.Stack.GetArrayLength()).IsEqualTo(2);
        await Assert.That(result.State.Stack[0].GetInt32()).IsEqualTo(int.MinValue);
        await Assert.That(result.State.Stack[1].GetInt32()).IsEqualTo(-1);
        await Assert.That(result.State.LastCommand).IsEqualTo("in-number");
        await Assert.That(result.Error).IsNotNull();
    }

    [Test]
    public async Task StepAsync_Switch_TogglesCodelChooser()
    {
        // push 1, switch, push 65, out-char.
        var result = await PietMcpTools.StepAsync(
            Program((Push, 1), (11, 1), (Push, 'A'), (OutChar, 1)));

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.OutputText).IsEqualTo("A");
        await Assert.That(result.State!.Cc).IsEqualTo("right");
        await Assert.That(result.State.Dp).IsEqualTo("right");
    }

    [Test]
    public async Task StepAsync_Ring_TurnsDirectionPointerDown()
    {
        var result = await PietMcpTools.StepAsync("lNkJ", steps: 2);

        await Assert.That(result.Status).IsEqualTo("paused");
        await Assert.That(result.State!.Dp).IsEqualTo("down");
        await Assert.That(result.State.Position.X).IsEqualTo(1);
        await Assert.That(result.State.Position.Y).IsEqualTo(1);
        await Assert.That(result.State.BlockColor).IsEqualTo("green");
        await Assert.That(result.State.LastCommand).IsEqualTo("add");
    }

    [Test]
    public async Task StepAsync_WhiteAndBlackInitialBlocks()
    {
        var white = await PietMcpTools.StepAsync("?", steps: 0);
        await Assert.That(white.State!.BlockColor).IsEqualTo("white");
        await Assert.That(white.State.BlockSize).IsEqualTo(1);

        var black = await PietMcpTools.StepAsync(" ", steps: 0);
        await Assert.That(black.State!.BlockColor).IsEqualTo("black");
    }

    [Test]
    public async Task StepAsync_PietPlusPlus_PushThenOutChar()
    {
        var source = new string('0', 65) + "gS|" + new string(' ', 64) + "SSS|";

        var paused = await PietMcpTools.StepAsync(
            source, format: "ascii-piet++", steps: 1);
        await Assert.That(paused.Status).IsEqualTo("paused");
        await Assert.That(paused.State!.Stack[0].GetInt32()).IsEqualTo(65);
        await Assert.That(paused.State.BlockColor).IsEqualTo("r1g0b1");
        await Assert.That(paused.State.LastStep!.FromColor).IsEqualTo("r0g0b1");
        await Assert.That(paused.State.LastStep.ToColor).IsEqualTo("r1g0b1");
        await Assert.That(paused.State.LastCommand).IsEqualTo("push");

        var completed = await PietMcpTools.StepAsync(source, format: "ascii-piet++");
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("A");
        await Assert.That(completed.State!.BlockColor).IsEqualTo("r3g1b3");
        await Assert.That(completed.State.LastCommand).IsEqualTo("out-char");
    }

    [Test]
    public async Task StepAsync_PietPlusPlus_NestedStackState()
    {
        // push-stack, down, push 7, push-up, up.
        var source = PietPlusPlusProgram((8, 1), (14, 1), (4, 7), (13, 1), (10, 1));

        var inside = await PietMcpTools.StepAsync(
            source, format: "ascii-piet++", steps: 2);
        await Assert.That(inside.Status).IsEqualTo("paused");
        await Assert.That(inside.State!.ParentStackDepth).IsEqualTo(1);
        await Assert.That(inside.State.Stack.GetArrayLength()).IsEqualTo(0);
        await Assert.That(inside.State.LastCommand).IsEqualTo("down");

        var completed = await PietMcpTools.StepAsync(source, format: "ascii-piet++");
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.State!.ParentStackDepth).IsEqualTo(0);
        await Assert.That(completed.State.StackDepth).IsEqualTo(2);
        await Assert.That(completed.State.Stack[0].ValueKind).IsEqualTo(JsonValueKind.Array);
        await Assert.That(completed.State.Stack[0].GetArrayLength()).IsEqualTo(0);
        await Assert.That(completed.State.Stack[1].GetInt32()).IsEqualTo(7);
        await Assert.That(completed.State.LastCommand).IsEqualTo("up");
    }

    [Test]
    public async Task StepAsync_PietPlusPlus_WhiteAndBlackInitialBlocks()
    {
        var white = await PietMcpTools.StepAsync("~|", format: "ascii-piet++", steps: 0);
        await Assert.That(white.State!.BlockColor).IsEqualTo("white");

        var black = await PietMcpTools.StepAsync(" |", format: "ascii-piet++", steps: 0);
        await Assert.That(black.State!.BlockColor).IsEqualTo("black");
    }

    [Test]
    public async Task StepAsync_StackOverElementCap_KeepsTopElements()
    {
        // 300 pushes of 1: only the top 256 elements are reported.
        var steps = Enumerable.Repeat((4, 1), 300).ToArray();
        var result = await PietMcpTools.StepAsync(
            PietPlusPlusProgram(steps), format: "ascii-piet++", timeoutMs: 30_000);

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.State!.StackDepth).IsEqualTo(300);
        await Assert.That(result.State.Stack.GetArrayLength())
            .IsEqualTo(PietMcpTools.MaxStackElements);
        await Assert.That(result.State.Stack[0].GetInt32()).IsEqualTo(1);
        await Assert.That(result.State.StackTruncated).IsTrue();
    }

    [Test]
    public async Task StepAsync_StackOverNodeCap_StopsSerializing()
    {
        // push-stack, down, 1999 pushes of 1 and a push of 2, up: the
        // root stack holds one nested stack of 2000 integers,
        // serialized up to the 1024-node budget (the nested array plus
        // 1023 numbers), keeping the top of the nested stack.
        var steps = new List<(int, int)> { (8, 1), (14, 1) };
        steps.AddRange(Enumerable.Repeat((4, 1), 1999));
        steps.Add((4, 2));
        steps.Add((10, 1));
        var result = await PietMcpTools.StepAsync(
            PietPlusPlusProgram([.. steps]), format: "ascii-piet++",
            steps: 10_000, timeoutMs: 30_000);

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.State!.StackDepth).IsEqualTo(1);
        await Assert.That(result.State.Stack.GetArrayLength()).IsEqualTo(1);
        await Assert.That(result.State.Stack[0].GetArrayLength())
            .IsEqualTo(PietMcpTools.MaxStackNodes - 1);
        await Assert.That(
            result.State.Stack[0][PietMcpTools.MaxStackNodes - 2].GetInt32())
            .IsEqualTo(2);
        await Assert.That(result.State.StackTruncated).IsTrue();
    }

    [Test]
    public async Task StepAsync_PietPlusPlus_DeepNestingCutAtDepthLimit()
    {
        // 70 times push-stack/down, then 70 times up: the root stack
        // holds one stack nested 70 levels deep, beyond the JSON
        // reader/writer default depth limit of 64. The state must cut
        // it at 32 levels instead of throwing JsonException, and the
        // whole result must serialize with default JSON options.
        var steps = new List<(int, int)>();
        for (var i = 0; i < 70; i++)
        {
            steps.Add((8, 1));
            steps.Add((14, 1));
        }
        for (var i = 0; i < 70; i++)
            steps.Add((10, 1));
        // depth, pop: stack-neutral, and keeps the final trap block
        // from merging with a same-colored block above its second-row
        // extension (repeated up alternates between two colors).
        steps.Add((30, 1));
        steps.Add((12, 1));
        var result = await PietMcpTools.StepAsync(
            PietPlusPlusProgram([.. steps]), format: "ascii-piet++",
            steps: 10_000, timeoutMs: 30_000);

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.State!.StackDepth).IsEqualTo(1);
        await Assert.That(result.State.StackTruncated).IsTrue();

        var depth = 0;
        var level = result.State.Stack;
        while (level.GetArrayLength() == 1
            && level[0].ValueKind == JsonValueKind.Array)
        {
            depth++;
            level = level[0];
        }
        await Assert.That(depth).IsEqualTo(PietMcpTools.MaxStackDepth);
        await Assert.That(level.GetArrayLength()).IsEqualTo(0);

        var json = JsonSerializer.Serialize(
            result, PietMcpJsonContext.Default.PietStepResult);
        await Assert.That(json).Contains("\"stackTruncated\":true");
    }

    [Test]
    public async Task BuildStackJson_DeeplyNestedValueCutAtDepthLimit()
    {
        // A directly constructed 200-level nested stack value: writing
        // and re-parsing it must not hit the JSON depth limit.
        var value = new PietStackValue([]);
        for (var i = 0; i < 200; i++)
            value = new PietStackValue([value]);

        var element = PietMcpTools.BuildStackJson([value]);

        var depth = 0;
        var level = element;
        while (level.GetArrayLength() == 1
            && level[0].ValueKind == JsonValueKind.Array)
        {
            depth++;
            level = level[0];
        }
        await Assert.That(depth).IsEqualTo(PietMcpTools.MaxStackDepth);
        await Assert.That(level.GetArrayLength()).IsEqualTo(0);
        await Assert.That(JsonSerializer.Serialize(element)).IsNotEmpty();
    }

    [Test]
    public async Task StepAsync_PreCancelledToken_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var cancelled = false;
        try
        {
            await PietMcpTools.StepAsync(
                OutputCharProgram('A'), cancellationToken: cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        await Assert.That(cancelled).IsTrue();
    }

    [Test]
    public async Task StepAsync_CancelledDuringExecution_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        var run = PietMcpTools.StepAsync(
            "lNkJ", steps: PietMcpTools.MaxStepsCap, timeoutMs: 30_000,
            cancellationToken: cancellation.Token);
        // The delay length cannot change the outcome: cancelling
        // before the first step throws the same
        // OperationCanceledException as cancelling mid-loop.
        await Task.Delay(50);
        await cancellation.CancelAsync();

        var cancelled = false;
        try
        {
            await run;
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        await Assert.That(cancelled).IsTrue();
    }

    [Test]
    public async Task Protocol_ListToolsAndCall_RoundTrips()
    {
        using var clientToServer = new AnonymousPipeServerStream(PipeDirection.In);
        using var serverToClient = new AnonymousPipeServerStream(PipeDirection.Out);
        using var clientWrite = new AnonymousPipeClientStream(PipeDirection.Out, clientToServer.ClientSafePipeHandle);
        using var clientRead = new AnonymousPipeClientStream(PipeDirection.In, serverToClient.ClientSafePipeHandle);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var options = PietMcpServer.CreateOptions();
        var transport = new StreamServerTransport(clientToServer, serverToClient, "dotnet-piet-mcp", loggerFactory: null);
        var serverTask = PietMcpServer.RunAsync(transport, options, cancellation.Token);
        try
        {
            await using var client = await McpClient.CreateAsync(
                new StreamClientTransport(clientWrite, clientRead, loggerFactory: null),
                cancellationToken: cancellation.Token);

            await Assert.That(client.ServerInfo?.Name).IsEqualTo("dotnet-piet-mcp");
            await Assert.That(client.ServerInfo?.Version).DoesNotEndWith(".0.0.0");

            var tools = await client.ListToolsAsync(cancellationToken: cancellation.Token);
            await Assert.That(tools.Count).IsEqualTo(4);
            await Assert.That(tools[0].Name).IsEqualTo("piet_run");
            await Assert.That(tools[1].Name).IsEqualTo("piet_step");
            await Assert.That(tools[2].Name).IsEqualTo("piet_state");
            await Assert.That(tools[3].Name).IsEqualTo("piet_parse");

            var stateSchema = tools[2].ReturnJsonSchema?.GetRawText() ?? string.Empty;
            await Assert.That(stateSchema).Contains("completed");
            await Assert.That(stateSchema).Contains("invalid_request");
            await Assert.That(stateSchema).Contains("timeout");
            await Assert.That(stateSchema).Contains("lg language tag");

            var outputSchema = tools[0].ReturnJsonSchema?.GetRawText() ?? string.Empty;
            await Assert.That(outputSchema).Contains("completed");
            await Assert.That(outputSchema).Contains("step_limit");
            await Assert.That(outputSchema).Contains("steps");
            await Assert.That(outputSchema).Contains("output_limit");
            await Assert.That(outputSchema).Contains("parse_error");
            await Assert.That(outputSchema).Contains("inputConsumed");
            await Assert.That(outputSchema).Contains("stateToken");
            await Assert.That(outputSchema)
                .Contains("stateTokenUnavailableReason");

            var callResult = await client.CallToolAsync(
                "piet_run",
                new Dictionary<string, object?> { ["source"] = OutputCharProgram('A') },
                cancellationToken: cancellation.Token);
            var structured = callResult.StructuredContent
                ?? throw new InvalidOperationException("structuredContent missing");
            await Assert.That(structured.GetProperty("status").GetString()).IsEqualTo("completed");
            await Assert.That(structured.GetProperty("outputText").GetString()).IsEqualTo("A");
            await Assert.That(structured.GetProperty("steps").GetInt64()).IsGreaterThanOrEqualTo(2);

            var stepSchema = tools[1].ReturnJsonSchema?.GetRawText() ?? string.Empty;
            await Assert.That(stepSchema).Contains("paused");
            await Assert.That(stepSchema).Contains("waiting_input");
            await Assert.That(stepSchema).Contains("requestedSteps");
            await Assert.That(stepSchema).Contains("parentStackDepth");
            await Assert.That(stepSchema).Contains("stackTruncated");
            await Assert.That(stepSchema).Contains("lastStep");
            await Assert.That(stepSchema).Contains("stateToken");
            await Assert.That(stepSchema).Contains("stateTokenUnavailableReason");

            var stepResult = await client.CallToolAsync(
                "piet_step",
                new Dictionary<string, object?>
                {
                    ["source"] = OutputCharProgram('A'),
                    ["steps"] = 1,
                },
                cancellationToken: cancellation.Token);
            var stepStructured = stepResult.StructuredContent
                ?? throw new InvalidOperationException("structuredContent missing");
            await Assert.That(stepStructured.GetProperty("status").GetString()).IsEqualTo("paused");
            await Assert.That(stepStructured.GetProperty("requestedSteps").GetInt64()).IsEqualTo(1);
            var stepState = stepStructured.GetProperty("state");
            await Assert.That(stepState.GetProperty("blockColor").GetString()).IsEqualTo("red");
            await Assert.That(stepState.GetProperty("stack")[0].GetInt32()).IsEqualTo(65);
            await Assert.That(stepState.GetProperty("lastCommand").GetString()).IsEqualTo("push");

            var waitingResult = await client.CallToolAsync(
                "piet_step",
                new Dictionary<string, object?>
                {
                    ["source"] = Program((InChar, 1), (OutChar, 1)),
                },
                cancellationToken: cancellation.Token);
            var waitingStructured = waitingResult.StructuredContent
                ?? throw new InvalidOperationException("structuredContent missing");
            await Assert.That(waitingStructured.GetProperty("status").GetString())
                .IsEqualTo("waiting_input");
            await Assert.That(waitingStructured.GetProperty("waitingForInput")
                .GetProperty("kind").GetString()).IsEqualTo("char");
            await Assert.That(waitingStructured.GetProperty("stateToken")
                .GetString()).IsNotNull();

            // State token round trip over the protocol: the paused
            // result's token resumes to completion without source.
            var pausedToken = stepStructured.GetProperty("stateToken").GetString();
            await Assert.That(pausedToken).IsNotNull();

            // piet_state decodes the same token without executing:
            // the short-key envelope carries lg 2, the embedded
            // source, cumulative steps, and the stack in x.s.
            var stateResult = await client.CallToolAsync(
                "piet_state",
                new Dictionary<string, object?> { ["state"] = pausedToken },
                cancellationToken: cancellation.Token);
            var stateStructured = stateResult.StructuredContent
                ?? throw new InvalidOperationException("structuredContent missing");
            await Assert.That(stateStructured.GetProperty("status").GetString())
                .IsEqualTo("completed");
            var stateEnvelope = stateStructured.GetProperty("state");
            await Assert.That(stateEnvelope.GetProperty("v").GetInt32())
                .IsEqualTo(1);
            await Assert.That(stateEnvelope.GetProperty("lg").GetInt32())
                .IsEqualTo(2);
            await Assert.That(stateEnvelope.GetProperty("sr").GetString())
                .IsEqualTo(OutputCharProgram('A'));
            await Assert.That(stateEnvelope.GetProperty("st").GetInt64())
                .IsEqualTo(1);
            await Assert.That(stateEnvelope.GetProperty("x")
                .GetProperty("s")[0].GetInt32()).IsEqualTo(65);
            var resumedResult = await client.CallToolAsync(
                "piet_step",
                new Dictionary<string, object?>
                {
                    ["state"] = pausedToken,
                    ["advanceSteps"] = 10,
                },
                cancellationToken: cancellation.Token);
            var resumedStructured = resumedResult.StructuredContent
                ?? throw new InvalidOperationException("structuredContent missing");
            await Assert.That(resumedStructured.GetProperty("status").GetString())
                .IsEqualTo("completed");
            await Assert.That(resumedStructured.GetProperty("outputText").GetString())
                .IsEqualTo("A");
            await Assert.That(resumedStructured.GetProperty("steps").GetInt64())
                .IsEqualTo(2);
            await Assert.That(resumedStructured.GetProperty("stateToken")
                .ValueKind).IsEqualTo(JsonValueKind.Null);

            // The same token also resumes through piet_run, without
            // passing the source again.
            var runResumedResult = await client.CallToolAsync(
                "piet_run",
                new Dictionary<string, object?>
                {
                    ["state"] = pausedToken,
                },
                cancellationToken: cancellation.Token);
            var runResumedStructured = runResumedResult.StructuredContent
                ?? throw new InvalidOperationException("structuredContent missing");
            await Assert.That(runResumedStructured.GetProperty("status")
                .GetString()).IsEqualTo("completed");
            await Assert.That(runResumedStructured.GetProperty("outputText")
                .GetString()).IsEqualTo("A");
            await Assert.That(runResumedStructured.GetProperty("steps")
                .GetInt64()).IsEqualTo(2);
            await Assert.That(runResumedStructured.GetProperty("stateToken")
                .ValueKind).IsEqualTo(JsonValueKind.Null);

            // A tampered token is rejected as invalid_request, with
            // isError unset as for every structured outcome.
            var tampered = pausedToken![..^1]
                + (pausedToken[^1] == '2' ? '3' : '2');
            var tamperedResult = await client.CallToolAsync(
                "piet_step",
                new Dictionary<string, object?> { ["state"] = tampered },
                cancellationToken: cancellation.Token);
            await Assert.That(tamperedResult.IsError).IsNotEqualTo(true);
            var tamperedStructured = tamperedResult.StructuredContent
                ?? throw new InvalidOperationException("structuredContent missing");
            await Assert.That(tamperedStructured.GetProperty("status").GetString())
                .IsEqualTo("invalid_request");

            // A token issued for another language is rejected by name.
            // Fixed Brainfuck-tagged envelope token (valid CRC32).
            const string otherLanguageToken = "4ttygDxRwGVJQb";
            var otherLanguageResult = await client.CallToolAsync(
                "piet_step",
                new Dictionary<string, object?> { ["state"] = otherLanguageToken },
                cancellationToken: cancellation.Token);
            var otherLanguageStructured = otherLanguageResult.StructuredContent
                ?? throw new InvalidOperationException("structuredContent missing");
            await Assert.That(otherLanguageStructured.GetProperty("status").GetString())
                .IsEqualTo("invalid_request");
            await Assert.That(otherLanguageStructured.GetProperty("error").GetString())
                .Contains("Brainfuck");

            // Hash-only token: resuming needs the source again.
            var hashOnlyResult = await client.CallToolAsync(
                "piet_step",
                new Dictionary<string, object?>
                {
                    ["source"] = OutputCharProgram('A'),
                    ["steps"] = 1,
                    ["includeStateSource"] = false,
                },
                cancellationToken: cancellation.Token);
            var hashOnlyStructured = hashOnlyResult.StructuredContent
                ?? throw new InvalidOperationException("structuredContent missing");
            var hashOnlyToken = hashOnlyStructured.GetProperty("stateToken").GetString();
            await Assert.That(hashOnlyToken).IsNotNull();

            var hashNoSourceResult = await client.CallToolAsync(
                "piet_step",
                new Dictionary<string, object?> { ["state"] = hashOnlyToken },
                cancellationToken: cancellation.Token);
            var hashNoSourceStructured = hashNoSourceResult.StructuredContent
                ?? throw new InvalidOperationException("structuredContent missing");
            await Assert.That(hashNoSourceStructured.GetProperty("status").GetString())
                .IsEqualTo("invalid_request");

            var hashResumedResult = await client.CallToolAsync(
                "piet_step",
                new Dictionary<string, object?>
                {
                    ["source"] = OutputCharProgram('A'),
                    ["state"] = hashOnlyToken,
                },
                cancellationToken: cancellation.Token);
            var hashResumedStructured = hashResumedResult.StructuredContent
                ?? throw new InvalidOperationException("structuredContent missing");
            await Assert.That(hashResumedStructured.GetProperty("status").GetString())
                .IsEqualTo("completed");
            await Assert.That(hashResumedStructured.GetProperty("outputText").GetString())
                .IsEqualTo("A");

            // Piet++ self-containing stack: no token is issued, and
            // the reason says why.
            var selfContainingResult = await client.CallToolAsync(
                "piet_step",
                new Dictionary<string, object?>
                {
                    ["source"] = PietPlusPlusProgram(
                        (8, 1), (1, 1), (1, 1), (2, 1), (4, 1)),
                    ["format"] = "ascii-piet++",
                    ["steps"] = 4,
                },
                cancellationToken: cancellation.Token);
            var selfContainingStructured = selfContainingResult.StructuredContent
                ?? throw new InvalidOperationException("structuredContent missing");
            await Assert.That(selfContainingStructured.GetProperty("status").GetString())
                .IsEqualTo("paused");
            await Assert.That(selfContainingStructured.GetProperty("stateToken")
                .ValueKind).IsEqualTo(JsonValueKind.Null);
            await Assert.That(selfContainingStructured
                .GetProperty("stateTokenUnavailableReason").GetString())
                .Contains("contains itself");

            // piet_parse round trip over the protocol: text to PNG
            // image content, then back to text.
            var parseSchema = tools[3].ReturnJsonSchema?.GetRawText() ?? string.Empty;
            await Assert.That(parseSchema).Contains("colorTable");
            await Assert.That(parseSchema).Contains("imageBase64");
            var renderedResult = await client.CallToolAsync(
                "piet_parse",
                new Dictionary<string, object?>
                {
                    ["source"] = "l_ C",
                    ["codelSize"] = 2,
                },
                cancellationToken: cancellation.Token);
            var renderedStructured = renderedResult.StructuredContent
                ?? throw new InvalidOperationException("structuredContent missing");
            await Assert.That(renderedStructured.GetProperty("status").GetString())
                .IsEqualTo("completed");
            await Assert.That(renderedResult.Content.OfType<ImageContentBlock>().Count())
                .IsEqualTo(1);
            var renderedBase64 = renderedStructured.GetProperty("imageBase64").GetString();
            var parsedResult = await client.CallToolAsync(
                "piet_parse",
                new Dictionary<string, object?>
                {
                    ["imageBase64"] = renderedBase64,
                    ["codelSize"] = 2,
                },
                cancellationToken: cancellation.Token);
            var parsedStructured = parsedResult.StructuredContent
                ?? throw new InvalidOperationException("structuredContent missing");
            await Assert.That(parsedStructured.GetProperty("text").GetString())
                .IsEqualTo("l_ C");
        }
        finally
        {
            await cancellation.CancelAsync();
            await serverTask;
        }
    }
}
