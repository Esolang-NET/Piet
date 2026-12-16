using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.IO.Pipes;
using System.Text;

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
    static string Program(params (int Command, int BlockSize)[] steps)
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

    static string OutputCharProgram(char c) => Program((Push, c), (OutChar, 1));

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
        // 2x2 color ring: the interpreter circulates forever.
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
        var result = await PietMcpTools.RunAsync(source, format: "ascii-piet++");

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
        var result = await PietMcpTools.RunAsync(source);

        await Assert.That(result.Status).IsEqualTo("completed");
    }

    [Test]
    public async Task RunAsync_AsciiPietPlusPlus_RectangleUnderCap_IsAccepted()
    {
        // 1000 rows of 999 codels = 999,000 codels, under the cap.
        var source = string.Concat(Enumerable.Repeat(new string('0', 999) + "|", 1000));
        var result = await PietMcpTools.RunAsync(source, format: "ascii-piet++");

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
        var result = await PietMcpTools.RunAsync("0", format: "ascii-piet++");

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
            "!", pietPlusPlus: false, input: string.Empty,
            maxSteps: PietMcpTools.DefaultMaxSteps,
            timeoutMs: PietMcpTools.DefaultTimeoutMs,
            maxOutputBytes: PietMcpTools.DefaultMaxOutputBytes,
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
        await Task.Delay(300);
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
            await Assert.That(tools.Count).IsEqualTo(1);
            await Assert.That(tools[0].Name).IsEqualTo("piet_run");

            var outputSchema = tools[0].ReturnJsonSchema?.GetRawText() ?? string.Empty;
            await Assert.That(outputSchema).Contains("completed");
            await Assert.That(outputSchema).Contains("step_limit");
            await Assert.That(outputSchema).Contains("steps");
            await Assert.That(outputSchema).Contains("output_limit");
            await Assert.That(outputSchema).Contains("parse_error");

            var callResult = await client.CallToolAsync(
                "piet_run",
                new Dictionary<string, object?> { ["source"] = OutputCharProgram('A') },
                cancellationToken: cancellation.Token);
            var structured = callResult.StructuredContent
                ?? throw new InvalidOperationException("structuredContent missing");
            await Assert.That(structured.GetProperty("status").GetString()).IsEqualTo("completed");
            await Assert.That(structured.GetProperty("outputText").GetString()).IsEqualTo("A");
            await Assert.That(structured.GetProperty("steps").GetInt64()).IsGreaterThanOrEqualTo(2);
        }
        finally
        {
            await cancellation.CancelAsync();
            await serverTask;
        }
    }
}
