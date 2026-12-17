using Esolang.Piet.Interpreter.Step;
using Esolang.Piet.Parser;
using Esolang.Piet.Processor;
using SkiaSharp;
using System.Text;
using System.Text.Json;

namespace Esolang.Piet.Interpreter.Tests;

public class StepCommandTests
{
    // Piet command indices (hue difference * 3 + lightness difference).
    const int Push = 1;
    const int InInt = 14;
    const int InChar = 15;
    const int OutInt = 16;
    const int OutChar = 17;

    // One-row ascii-piet program builder, mirroring the MCP tests:
    // each step emits a block of the current color, then transitions
    // by the command; the final block extends into a second row so
    // the interpreter is trapped there and the program terminates.
    static string Program(params (int Command, int BlockSize)[] steps)
    {
        string[][] colors =
        [
            ["t", "l", "d"],
            ["v", "n", "f"],
            ["r", "j", "b"],
            ["s", "k", "c"],
            ["q", "i", "a"],
            ["u", "m", "e"],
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
        return row + new string(' ', width - 3) + final + final
            + final.ToUpperInvariant();
    }

    static string OutputCharProgram(char c)
        => Program((Push, c), (OutChar, 1));

    // Piet++ builder mirroring the MCP tests (cmd = DG*16 + DR*4 + DB).
    static string PietPlusPlusProgram(
        params (int Command, int BlockSize)[] steps)
    {
        var colors = new List<int> { 1 };
        foreach (var (command, _) in steps)
        {
            var current = colors[^1];
            var r = (current >> 4 & 3) + command % 16 / 4;
            var g = (current >> 2 & 3) + command / 16;
            var b = (current & 3) + command % 4;
            colors.Add(r % 4 * 16 + g % 4 * 4 + b % 4);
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
        return row + "|" + new string(' ', width - 3)
            + new string(final, 3) + "|";
    }

    sealed record Captured(int ExitCode, string Stdout, string Stderr);

    static async Task<Captured> RunCapturedAsync(
        string[] args,
        string? stdin = null,
        CancellationToken cancellationToken = default)
    {
        using var stdout = new StringWriter(new StringBuilder());
        using var stderr = new StringWriter(new StringBuilder());
        var originalError = Console.Error;
        try
        {
#pragma warning disable TUnit0055 // Do not overwrite the Console writer
            Console.SetError(stderr);
#pragma warning restore TUnit0055
            var exitCode = await global::Program.RunAsync(
                args,
                reader: stdin is null ? null : new StringReader(stdin),
                writer: stdout,
                cancellationToken: cancellationToken);
            return new Captured(
                exitCode, stdout.ToString(), stderr.ToString());
        }
        finally
        {
#pragma warning disable TUnit0055 // Do not overwrite the Console writer
            Console.SetError(originalError);
#pragma warning restore TUnit0055
        }
    }

    static JsonElement ParseJson(string stdout)
    {
        using var document = JsonDocument.Parse(stdout);
        return document.RootElement.Clone();
    }

    static string TokenFromJson(string stdout)
        => ParseJson(stdout).GetProperty("stateToken").GetString()!;

    [Test]
    [NotInParallel]
    public async Task Step_Inline_PausedShowsStateOnStderr(
        CancellationToken cancellationToken)
    {
        var result = await RunCapturedAsync(
            ["step", "--ascii-piet-text", OutputCharProgram('A'),
             "--steps", "1"],
            cancellationToken: cancellationToken);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.Stdout).IsEqualTo(string.Empty);
        await Assert.That(result.Stderr)
            .Contains("status: paused (steps 1/1)")
            .And.Contains("position: (65, 0)  dp: right  cc: left")
            .And.Contains("block: red (size 1)")
            .And.Contains(
                "last: push (light-red -> red, block size 65)")
            .And.Contains("stack (depth 1): [65]")
            .And.Contains("input consumed: 0")
            .And.Contains("stateToken: ")
            .And.DoesNotContain("stateToken: (none)");
    }

    [Test]
    [NotInParallel]
    public async Task Step_Json_CompletedMatchesMcpShape(
        CancellationToken cancellationToken)
    {
        var result = await RunCapturedAsync(
            ["step", "--ascii-piet-text", OutputCharProgram('A'),
             "--json"],
            cancellationToken: cancellationToken);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.Stderr).IsEqualTo(string.Empty);
        var json = ParseJson(result.Stdout);
        await Assert.That(json.GetProperty("status").GetString())
            .IsEqualTo("completed");
        await Assert.That(json.GetProperty("outputText").GetString())
            .IsEqualTo("A");
        await Assert.That(json.GetProperty("steps").GetInt64())
            .IsEqualTo(2);
        await Assert.That(json.GetProperty("requestedSteps").GetInt64())
            .IsEqualTo(1000);
        await Assert.That(json.GetProperty("stateToken").ValueKind)
            .IsEqualTo(JsonValueKind.Null);
        var state = json.GetProperty("state");
        await Assert.That(state.GetProperty("lastCommand").GetString())
            .IsEqualTo("out-char");
        await Assert.That(state.GetProperty("stackDepth").GetInt64())
            .IsEqualTo(0);
    }

    [Test]
    [NotInParallel]
    public async Task Step_StepsZero_ObservesInitialState(
        CancellationToken cancellationToken)
    {
        var result = await RunCapturedAsync(
            ["step", "--ascii-piet-text", OutputCharProgram('A'),
             "--steps", "0"],
            cancellationToken: cancellationToken);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.Stderr)
            .Contains("status: paused (steps 0/0)")
            .And.Contains("block: light-red (size 65)")
            .And.Contains("last: (none)")
            .And.Contains("stack (depth 0): []");
    }

    [Test]
    [NotInParallel]
    public async Task Step_StepsOverMcpCap_NotClamped(
        CancellationToken cancellationToken)
    {
        var result = await RunCapturedAsync(
            ["step", "--ascii-piet-text", OutputCharProgram('A'),
             "--steps", "100000001", "--json"],
            cancellationToken: cancellationToken);

        var json = ParseJson(result.Stdout);
        await Assert.That(json.GetProperty("status").GetString())
            .IsEqualTo("completed");
        await Assert.That(json.GetProperty("requestedSteps").GetInt64())
            .IsEqualTo(100000001);
    }

    [Test]
    [NotInParallel]
    public async Task Step_WaitingInput_Exit3_ThenAppendAndClose(
        CancellationToken cancellationToken)
    {
        var source = Program((InChar, 1), (InChar, 1), (OutChar, 1));
        var waiting = await RunCapturedAsync(
            ["step", "--ascii-piet-text", source, "--input", "A"],
            cancellationToken: cancellationToken);
        await Assert.That(waiting.ExitCode).IsEqualTo(3);
        await Assert.That(waiting.Stderr)
            .Contains("status: waiting_input")
            .And.Contains("waiting for input: char")
            .And.Contains("input consumed: 1");

        var completed = await RunCapturedAsync(
            ["step", "--ascii-piet-text", source, "--input", "AB"],
            cancellationToken: cancellationToken);
        await Assert.That(completed.ExitCode).IsEqualTo(0);
        await Assert.That(completed.Stdout).IsEqualTo("B");
        await Assert.That(completed.Stderr)
            .Contains("status: completed");

        var closed = await RunCapturedAsync(
            ["step", "--ascii-piet-text",
             Program((InChar, 1), (OutChar, 1)), "--input-closed"],
            cancellationToken: cancellationToken);
        await Assert.That(closed.ExitCode).IsEqualTo(0);
        await Assert.That(closed.Stdout).IsEqualTo(string.Empty);
        await Assert.That(closed.Stderr).Contains("status: completed");
    }

    [Test]
    [NotInParallel]
    public async Task Step_WaitingForIntInput_UnterminatedLine(
        CancellationToken cancellationToken)
    {
        var source = Program((InInt, 1), (OutInt, 1));
        var waiting = await RunCapturedAsync(
            ["step", "--ascii-piet-text", source, "--input", "42",
             "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(waiting.ExitCode).IsEqualTo(3);
        var json = ParseJson(waiting.Stdout);
        await Assert.That(json.GetProperty("status").GetString())
            .IsEqualTo("waiting_input");
        await Assert.That(
                json.GetProperty("waitingForInput")
                    .GetProperty("kind").GetString())
            .IsEqualTo("int");
        await Assert.That(json.GetProperty("inputConsumed").GetInt64())
            .IsEqualTo(0);

        var closed = await RunCapturedAsync(
            ["step", "--ascii-piet-text", source, "--input", "42",
             "--input-closed"],
            cancellationToken: cancellationToken);
        await Assert.That(closed.Stdout).IsEqualTo("42\n");
    }

    [Test]
    [NotInParallel]
    public async Task Step_InputDash_ReadsStdinAndImpliesClosed(
        CancellationToken cancellationToken)
    {
        var source = Program((InChar, 1), (OutChar, 1));
        var echo = await RunCapturedAsync(
            ["step", "--ascii-piet-text", source, "--input", "-"],
            stdin: "Z", cancellationToken: cancellationToken);
        await Assert.That(echo.ExitCode).IsEqualTo(0);
        await Assert.That(echo.Stdout).IsEqualTo("Z");

        // Empty stdin is complete input: EOF pushes nothing instead
        // of waiting_input.
        var eof = await RunCapturedAsync(
            ["step", "--ascii-piet-text", source, "--input", "-"],
            stdin: string.Empty, cancellationToken: cancellationToken);
        await Assert.That(eof.ExitCode).IsEqualTo(0);
        await Assert.That(eof.Stderr).Contains("status: completed");
    }

    [Test]
    [NotInParallel]
    public async Task Step_TokenResume_AdvanceAndObserve(
        CancellationToken cancellationToken)
    {
        var first = await RunCapturedAsync(
            ["step", "--ascii-piet-text", OutputCharProgram('A'),
             "--steps", "1", "--json"],
            cancellationToken: cancellationToken);
        var token = TokenFromJson(first.Stdout);

        var observed = await RunCapturedAsync(
            ["step", "--state", token, "--advance-steps", "0"],
            cancellationToken: cancellationToken);
        await Assert.That(observed.ExitCode).IsEqualTo(0);
        await Assert.That(observed.Stderr)
            .Contains("status: paused (steps 1/1)")
            .And.Contains("last: (none)")
            .And.Contains("stack (depth 1): [65]");

        // Advancing exactly to the final step pauses there; one
        // more step of headroom lets the program terminate.
        var resumed = await RunCapturedAsync(
            ["step", "--state", token, "--advance-steps", "10"],
            cancellationToken: cancellationToken);
        await Assert.That(resumed.ExitCode).IsEqualTo(0);
        await Assert.That(resumed.Stdout).IsEqualTo("A");
        await Assert.That(resumed.Stderr)
            .Contains("status: completed (steps 2/11)")
            .And.Contains("stateToken: (none)");
    }

    [Test]
    [NotInParallel]
    public async Task Step_TokenResume_WithMatchingAndMismatchedSource(
        CancellationToken cancellationToken)
    {
        var source = OutputCharProgram('A');
        var first = await RunCapturedAsync(
            ["step", "--ascii-piet-text", source, "--steps", "1",
             "--json"],
            cancellationToken: cancellationToken);
        var token = TokenFromJson(first.Stdout);

        var matching = await RunCapturedAsync(
            ["step", "--ascii-piet-text", source, "--state", token],
            cancellationToken: cancellationToken);
        await Assert.That(matching.ExitCode).IsEqualTo(0);
        await Assert.That(matching.Stdout).IsEqualTo("A");

        var mismatched = await RunCapturedAsync(
            ["step", "--ascii-piet-text", OutputCharProgram('B'),
             "--state", token, "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(mismatched.ExitCode).IsEqualTo(1);
        await Assert.That(
                ParseJson(mismatched.Stdout)
                    .GetProperty("status").GetString())
            .IsEqualTo("invalid_request");
    }

    [Test]
    [NotInParallel]
    public async Task Step_HashOnlyToken_RequiresMatchingSource(
        CancellationToken cancellationToken)
    {
        // A hash-only token (as issued by MCP with
        // includeStateSource: false) cannot resume source-less,
        // but the same inline text satisfies it.
        var source = OutputCharProgram('A');
        var program = PietParser.Parse(
            Encoding.ASCII.GetBytes(source), ".txt", 1,
            cancellationToken);
        var context = new PietContext(program);
        var token = PietStateToken.Encode(
            source, LanguageType.Piet, includeSource: false,
            context.CaptureResumeState()!, inputConsumed: 0,
            inputClosed: false, program.Width, program.Height,
            out var unavailableReason, cancellationToken);
        await Assert.That(unavailableReason).IsNull();
        await Assert.That(token).IsNotNull();

        var sourceLess = await RunCapturedAsync(
            ["step", "--state", token!, "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(sourceLess.ExitCode).IsEqualTo(1);
        await Assert.That(
                ParseJson(sourceLess.Stdout)
                    .GetProperty("status").GetString())
            .IsEqualTo("invalid_request");

        var withSource = await RunCapturedAsync(
            ["step", "--ascii-piet-text", source, "--state", token!],
            cancellationToken: cancellationToken);
        await Assert.That(withSource.ExitCode).IsEqualTo(0);
        await Assert.That(withSource.Stdout).IsEqualTo("A");
    }

    [Test]
    [NotInParallel]
    public async Task Step_AdvanceHuge_SaturatesRequestedSteps(
        CancellationToken cancellationToken)
    {
        var first = await RunCapturedAsync(
            ["step", "--ascii-piet-text", OutputCharProgram('A'),
             "--steps", "1", "--json"],
            cancellationToken: cancellationToken);
        var token = TokenFromJson(first.Stdout);

        var resumed = await RunCapturedAsync(
            ["step", "--state", token,
             "--advance-steps", long.MaxValue.ToString(), "--json"],
            cancellationToken: cancellationToken);
        var json = ParseJson(resumed.Stdout);
        await Assert.That(json.GetProperty("status").GetString())
            .IsEqualTo("completed");
        await Assert.That(json.GetProperty("requestedSteps").GetInt64())
            .IsEqualTo(long.MaxValue);
    }

    [Test]
    [NotInParallel]
    public async Task Step_InputClosedToken_RejectsAppendedInput(
        CancellationToken cancellationToken)
    {
        var source = Program((InChar, 1), (InChar, 1), (OutChar, 1));
        var first = await RunCapturedAsync(
            ["step", "--ascii-piet-text", source, "--steps", "1",
             "--input", "A", "--input-closed", "--json"],
            cancellationToken: cancellationToken);
        var token = TokenFromJson(first.Stdout);

        var appended = await RunCapturedAsync(
            ["step", "--state", token, "--input", "B", "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(appended.ExitCode).IsEqualTo(1);
        await Assert.That(
                ParseJson(appended.Stdout)
                    .GetProperty("status").GetString())
            .IsEqualTo("invalid_request");

        // Resuming without appended input keeps EOF behavior.
        var resumed = await RunCapturedAsync(
            ["step", "--state", token],
            cancellationToken: cancellationToken);
        await Assert.That(resumed.ExitCode).IsEqualTo(0);
        await Assert.That(resumed.Stdout).IsEqualTo("A");
    }

    [Test]
    [NotInParallel]
    public async Task Step_StateWithMismatchedPietPlusPlusFlag(
        CancellationToken cancellationToken)
    {
        var first = await RunCapturedAsync(
            ["step", "--ascii-piet-text", OutputCharProgram('A'),
             "--steps", "1", "--json"],
            cancellationToken: cancellationToken);
        var token = TokenFromJson(first.Stdout);

        var mismatched = await RunCapturedAsync(
            ["step", "--state", token, "--piet-plus-plus", "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(mismatched.ExitCode).IsEqualTo(1);
        await Assert.That(
                ParseJson(mismatched.Stdout)
                    .GetProperty("status").GetString())
            .IsEqualTo("invalid_request");
    }

    [Test]
    [NotInParallel]
    public async Task Step_PietPlusPlusToken_InlineSourceInheritsFormat(
        CancellationToken cancellationToken)
    {
        // Supplying the inline source again when resuming does not
        // require repeating --piet-plus-plus: the format inherits
        // the token's language, as in MCP.
        var source = new string('0', 65) + "gS|"
            + new string(' ', 64) + "SSS|";
        var first = await RunCapturedAsync(
            ["step", "--ascii-piet-text", source, "--piet-plus-plus",
             "--steps", "1", "--json"],
            cancellationToken: cancellationToken);
        var token = TokenFromJson(first.Stdout);

        var resumed = await RunCapturedAsync(
            ["step", "--ascii-piet-text", source, "--state", token],
            cancellationToken: cancellationToken);
        await Assert.That(resumed.ExitCode).IsEqualTo(0);
        await Assert.That(resumed.Stdout).IsEqualTo("A");
    }

    [Test]
    [NotInParallel]
    public async Task Step_TextFileSource_PreservedForTokenMatch(
        CancellationToken cancellationToken)
    {
        // A text file's source is stored as supplied (here with a
        // trailing newline the canonical form would drop), so
        // resuming with the same file matches the token.
        var path = Path.Combine(
            Path.GetTempPath(), $"{Guid.NewGuid():N}.txt");
        try
        {
            await File.WriteAllTextAsync(
                path, OutputCharProgram('A') + "\n",
                cancellationToken);
            var first = await RunCapturedAsync(
                ["step", path, "--steps", "1", "--json"],
                cancellationToken: cancellationToken);
            await Assert.That(first.ExitCode).IsEqualTo(0);
            var token = TokenFromJson(first.Stdout);

            var resumed = await RunCapturedAsync(
                ["step", path, "--state", token],
                cancellationToken: cancellationToken);
            await Assert.That(resumed.ExitCode).IsEqualTo(0);
            await Assert.That(resumed.Stdout).IsEqualTo("A");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Test]
    [NotInParallel]
    public async Task Step_CodelSizeSampling_TokenResumes(
        CancellationToken cancellationToken)
    {
        // At a codel size other than 1 the token stores the
        // converted text of the sampled program, so it resumes
        // source-less even though the inline text differs.
        var first = await RunCapturedAsync(
            ["step", "--ascii-piet-text", OutputCharProgram('A'),
             "--codel-size", "2", "--steps", "0", "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(first.ExitCode).IsEqualTo(0);
        var token = TokenFromJson(first.Stdout);

        var resumed = await RunCapturedAsync(
            ["step", "--state", token, "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(resumed.ExitCode).IsEqualTo(0);
        await Assert.That(
                ParseJson(resumed.Stdout)
                    .GetProperty("status").GetString())
            .IsNotEqualTo("invalid_request");
    }

    [Test]
    [NotInParallel]
    public async Task Step_InvalidToken_JsonAndHuman(
        CancellationToken cancellationToken)
    {
        var json = await RunCapturedAsync(
            ["step", "--state", "bogus", "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(json.ExitCode).IsEqualTo(1);
        var parsed = ParseJson(json.Stdout);
        await Assert.That(parsed.GetProperty("status").GetString())
            .IsEqualTo("invalid_request");
        await Assert.That(parsed.GetProperty("error").GetString())
            .Contains("state token");

        var human = await RunCapturedAsync(
            ["step", "--state", "bogus"],
            cancellationToken: cancellationToken);
        await Assert.That(human.ExitCode).IsEqualTo(1);
        await Assert.That(human.Stderr)
            .Contains("status: invalid_request")
            .And.Contains("error: ")
            .And.Contains("stateToken: (none)");
    }

    [Test]
    [NotInParallel]
    public async Task Step_ValidationErrors_AreInvalidRequest(
        CancellationToken cancellationToken)
    {
        string[][] cases =
        [
            ["step", "--ascii-piet-text", "_", "--steps", "1",
             "--state", "x"],
            ["step", "--ascii-piet-text", "_", "--advance-steps", "1"],
            ["step", "--ascii-piet-text", "_", "--steps", "-1"],
            ["step", "--ascii-piet-text", "_", "--timeout-ms", "0"],
            ["step", "--ascii-piet-text", "_",
             "--max-output-bytes", "0"],
            ["step", "program.png", "--ascii-piet-text", "_"],
            ["step", "--ascii-piet-text", "_", "--codel-size", "0"],
            ["step"],
        ];
        foreach (var args in cases)
        {
            var result = await RunCapturedAsync(
                [.. args, "--json"],
                cancellationToken: cancellationToken);
            await Assert.That(result.ExitCode).IsEqualTo(1);
            await Assert.That(
                    ParseJson(result.Stdout)
                        .GetProperty("status").GetString())
                .IsEqualTo("invalid_request");
        }
    }

    [Test]
    [NotInParallel]
    public async Task Step_ImageFile_TokenResumesWithoutImage(
        CancellationToken cancellationToken)
    {
        var path = FindFileInRepository(
            "samples", "Generator.UseConsole", "samples",
            "hello-world.png");
        var first = await RunCapturedAsync(
            ["step", path, "--steps", "5", "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(first.ExitCode).IsEqualTo(0);
        var json = ParseJson(first.Stdout);
        await Assert.That(json.GetProperty("status").GetString())
            .IsEqualTo("paused");
        await Assert.That(json.GetProperty("outputText").GetString())
            .IsEqualTo("He");

        var resumed = await RunCapturedAsync(
            ["step", "--state", TokenFromJson(first.Stdout),
             "--advance-steps", "1000"],
            cancellationToken: cancellationToken);
        await Assert.That(resumed.ExitCode).IsEqualTo(0);
        await Assert.That(resumed.Stdout.TrimEnd('\r', '\n'))
            .IsEqualTo("llo, world!");
        await Assert.That(resumed.Stderr)
            .Contains("status: completed");
    }

    [Test]
    [NotInParallel]
    public async Task Step_ImageWithPietPlusPlusFlag_ExecutesAsPiet(
        CancellationToken cancellationToken)
    {
        var path = FindFileInRepository(
            "samples", "Generator.UseConsole", "samples",
            "hello-world.png");
        var result = await RunCapturedAsync(
            ["step", path, "--piet-plus-plus"],
            cancellationToken: cancellationToken);
        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.Stdout.TrimEnd('\r', '\n'))
            .IsEqualTo("Hello, world!");
    }

    [Test]
    [NotInParallel]
    public async Task Step_PietPlusPlusInlineAndFile(
        CancellationToken cancellationToken)
    {
        // Piet++ extended color program from ProgramTests.
        var source = new string('0', 65) + "gS|"
            + new string(' ', 64) + "SSS|";
        var inline = await RunCapturedAsync(
            ["step", "--ascii-piet-text", source, "--piet-plus-plus"],
            cancellationToken: cancellationToken);
        await Assert.That(inline.ExitCode).IsEqualTo(0);
        await Assert.That(inline.Stdout).IsEqualTo("A");

        var path = Path.Combine(
            Path.GetTempPath(), $"{Guid.NewGuid():N}.appp");
        try
        {
            await File.WriteAllTextAsync(
                path, source, cancellationToken);
            var file = await RunCapturedAsync(
                ["step", path], cancellationToken: cancellationToken);
            await Assert.That(file.ExitCode).IsEqualTo(0);
            await Assert.That(file.Stdout).IsEqualTo("A");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Test]
    [NotInParallel]
    public async Task Step_PietPlusPlusParentStackDepth(
        CancellationToken cancellationToken)
    {
        // push-stack (8), then down (14) into the nested stack.
        var source = PietPlusPlusProgram((8, 1), (14, 1));
        var result = await RunCapturedAsync(
            ["step", "--ascii-piet-text", source, "--piet-plus-plus",
             "--steps", "2"],
            cancellationToken: cancellationToken);
        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.Stderr)
            .Contains("status: paused (steps 2/2)")
            .And.Contains("(parent stack depth 1)");
    }

    [Test]
    [NotInParallel]
    public async Task Step_StackTruncatedDisplay(
        CancellationToken cancellationToken)
    {
        var steps = Enumerable.Repeat((Push, 1), 257).ToArray();
        var result = await RunCapturedAsync(
            ["step", "--ascii-piet-text", Program(steps),
             "--steps", "257"],
            cancellationToken: cancellationToken);
        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.Stderr)
            .Contains("stack (depth 257):")
            .And.Contains("(truncated)");
    }

    [Test]
    [NotInParallel]
    public async Task Step_OutputLimit_TokenResumesRemainingOutput(
        CancellationToken cancellationToken)
    {
        var steps = Enumerable.Range(0, 10)
            .SelectMany(_ => new[] { (Push, 65), (OutChar, 1) })
            .ToArray();
        var limited = await RunCapturedAsync(
            ["step", "--ascii-piet-text", Program(steps),
             "--max-output-bytes", "3", "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(limited.ExitCode).IsEqualTo(0);
        var json = ParseJson(limited.Stdout);
        await Assert.That(json.GetProperty("status").GetString())
            .IsEqualTo("output_limit");
        await Assert.That(json.GetProperty("outputText").GetString())
            .IsEqualTo("AAA");
        await Assert.That(json.GetProperty("truncated").GetBoolean())
            .IsTrue();

        var resumed = await RunCapturedAsync(
            ["step", "--state", TokenFromJson(limited.Stdout)],
            cancellationToken: cancellationToken);
        await Assert.That(resumed.ExitCode).IsEqualTo(0);
        await Assert.That(resumed.Stdout).IsEqualTo("AAAAAAA");
    }

    [Test]
    [NotInParallel]
    public async Task Step_Timeout_Exit124(
        CancellationToken cancellationToken)
    {
        // 500k alternating blocks: far more steps than 1 ms allows.
        var source = Program(
            [.. Enumerable.Repeat((Push, 1), 500_000)]);
        var result = await RunCapturedAsync(
            ["step", "--ascii-piet-text", source,
             "--steps", "500000", "--timeout-ms", "1"],
            cancellationToken: cancellationToken);
        await Assert.That(result.ExitCode).IsEqualTo(124);
        await Assert.That(result.Stderr)
            .Contains("status: timeout")
            .And.Contains("error: Execution timed out after 1 ms.");
    }

    [Test]
    [NotInParallel]
    public async Task Step_ParseErrors_Exit1(
        CancellationToken cancellationToken)
    {
        var missing = await RunCapturedAsync(
            ["step", "no-such-program.png", "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(missing.ExitCode).IsEqualTo(1);
        await Assert.That(
                ParseJson(missing.Stdout)
                    .GetProperty("status").GetString())
            .IsEqualTo("parse_error");

        var nonAscii = await RunCapturedAsync(
            ["step", "--ascii-piet-text", "\u3000"],
            cancellationToken: cancellationToken);
        await Assert.That(nonAscii.ExitCode).IsEqualTo(1);
        await Assert.That(nonAscii.Stderr)
            .Contains("status: parse_error");
    }

    [Test]
    [NotInParallel]
    public async Task Step_CodelSizeImage(
        CancellationToken cancellationToken)
    {
        var path = Path.Combine(
            Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        try
        {
            using (var bitmap = new SKBitmap(4, 4))
            {
                for (var y = 0; y < 4; y++)
                for (var x = 0; x < 4; x++)
                    bitmap.SetPixel(x, y, x < 2
                        ? new SKColor(255, 192, 192)
                        : new SKColor(255, 0, 0));
                using var image = SKImage.FromBitmap(bitmap);
                using var data = image.Encode(
                    SKEncodedImageFormat.Png, 100)!;
                await File.WriteAllBytesAsync(
                    path, data.ToArray(), cancellationToken);
            }
            var result = await RunCapturedAsync(
                ["step", path, "--codel-size", "2", "--steps", "0"],
                cancellationToken: cancellationToken);
            await Assert.That(result.ExitCode).IsEqualTo(0);
            await Assert.That(result.Stderr)
                .Contains("block: light-red (size 2)");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Test]
    [NotInParallel]
    public async Task Step_Cancelled_ExitsQuietly()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var result = await RunCapturedAsync(
            ["step", "--ascii-piet-text", OutputCharProgram('A')],
            cancellationToken: cancellation.Token);
        await Assert.That(result.ExitCode).IsEqualTo(0);
    }

    [Test]
    [NotInParallel]
    public async Task Root_StateMaxSteps_ThenResumeToCompletion(
        CancellationToken cancellationToken)
    {
        var first = await RunCapturedAsync(
            ["step", "--ascii-piet-text", OutputCharProgram('A'),
             "--steps", "0", "--json"],
            cancellationToken: cancellationToken);
        var token = TokenFromJson(first.Stdout);

        var limited = await RunCapturedAsync(
            ["--state", token, "--max-steps", "1"],
            cancellationToken: cancellationToken);
        await Assert.That(limited.ExitCode).IsEqualTo(0);
        await Assert.That(limited.Stdout).IsEqualTo(string.Empty);
        await Assert.That(limited.Stderr)
            .Contains("status: step_limit (steps 1)")
            .And.Contains("stateToken: ");
        var nextToken = limited.Stderr
            .Split('\n')
            .Select(line => line.Trim())
            .Single(line => line.StartsWith(
                "stateToken: ", StringComparison.Ordinal))
            ["stateToken: ".Length..];

        var resumed = await RunCapturedAsync(
            ["--state", nextToken, "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(resumed.ExitCode).IsEqualTo(0);
        var json = ParseJson(resumed.Stdout);
        await Assert.That(json.GetProperty("status").GetString())
            .IsEqualTo("completed");
        await Assert.That(json.GetProperty("outputText").GetString())
            .IsEqualTo("A");
        await Assert.That(json.GetProperty("steps").GetInt64())
            .IsEqualTo(2);
    }

    [Test]
    [NotInParallel]
    public async Task Root_MaxStepsAndInputFromSource(
        CancellationToken cancellationToken)
    {
        var limited = await RunCapturedAsync(
            ["--ascii-piet-text", OutputCharProgram('A'),
             "--max-steps", "1", "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(limited.ExitCode).IsEqualTo(0);
        var json = ParseJson(limited.Stdout);
        await Assert.That(json.GetProperty("status").GetString())
            .IsEqualTo("step_limit");
        await Assert.That(json.GetProperty("stateToken").GetString())
            .IsNotNull();

        var echo = await RunCapturedAsync(
            ["--ascii-piet-text", Program((InChar, 1), (OutChar, 1)),
             "--input", "Z"],
            cancellationToken: cancellationToken);
        await Assert.That(echo.ExitCode).IsEqualTo(0);
        await Assert.That(echo.Stdout).IsEqualTo("Z");
        await Assert.That(echo.Stderr)
            .Contains("status: completed")
            .And.Contains("input consumed: 1");

        var stdin = await RunCapturedAsync(
            ["--ascii-piet-text", Program((InChar, 1), (OutChar, 1)),
             "--input", "-"],
            stdin: "Q", cancellationToken: cancellationToken);
        await Assert.That(stdin.Stdout).IsEqualTo("Q");

        // Inline source supplied with a token is checked against
        // the token by the core, as in step.
        var first = await RunCapturedAsync(
            ["step", "--ascii-piet-text", OutputCharProgram('A'),
             "--steps", "1", "--json"],
            cancellationToken: cancellationToken);
        var resumed = await RunCapturedAsync(
            ["--ascii-piet-text", OutputCharProgram('A'),
             "--state", TokenFromJson(first.Stdout)],
            cancellationToken: cancellationToken);
        await Assert.That(resumed.ExitCode).IsEqualTo(0);
        await Assert.That(resumed.Stdout).IsEqualTo("A");
    }

    [Test]
    [NotInParallel]
    public async Task Root_OutputLimit_NoTokenWithReason(
        CancellationToken cancellationToken)
    {
        var steps = Enumerable.Range(0, 10)
            .SelectMany(_ => new[] { (Push, 65), (OutChar, 1) })
            .ToArray();
        var result = await RunCapturedAsync(
            ["--ascii-piet-text", Program(steps),
             "--max-output-bytes", "3"],
            cancellationToken: cancellationToken);
        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.Stdout).IsEqualTo("AAA");
        await Assert.That(result.Stderr)
            .Contains("status: output_limit")
            .And.Contains("output truncated: true")
            .And.Contains("stateToken: (none)")
            .And.Contains("stateToken unavailable: ");
    }

    [Test]
    [NotInParallel]
    public async Task Root_LimitedValidationAndErrors(
        CancellationToken cancellationToken)
    {
        var asciiPiet = await RunCapturedAsync(
            ["--ascii-piet-text", "_", "--ascii-piet", "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(asciiPiet.ExitCode).IsEqualTo(1);
        await Assert.That(
                ParseJson(asciiPiet.Stdout)
                    .GetProperty("status").GetString())
            .IsEqualTo("invalid_request");

        var maxSteps = await RunCapturedAsync(
            ["--ascii-piet-text", "_", "--max-steps", "0", "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(maxSteps.ExitCode).IsEqualTo(1);
        await Assert.That(
                ParseJson(maxSteps.Stdout)
                    .GetProperty("status").GetString())
            .IsEqualTo("invalid_request");

        var bogus = await RunCapturedAsync(
            ["--state", "bogus", "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(bogus.ExitCode).IsEqualTo(1);
        await Assert.That(
                ParseJson(bogus.Stdout)
                    .GetProperty("status").GetString())
            .IsEqualTo("invalid_request");

        var jsonAlone = await RunCapturedAsync(
            ["--json"], cancellationToken: cancellationToken);
        await Assert.That(jsonAlone.ExitCode).IsEqualTo(1);
        await Assert.That(
                ParseJson(jsonAlone.Stdout)
                    .GetProperty("status").GetString())
            .IsEqualTo("invalid_request");

        var pathAndText = await RunCapturedAsync(
            ["program.png", "--ascii-piet-text", "_", "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(pathAndText.ExitCode).IsEqualTo(1);
        await Assert.That(
                ParseJson(pathAndText.Stdout)
                    .GetProperty("status").GetString())
            .IsEqualTo("invalid_request");

        var missing = await RunCapturedAsync(
            ["no-such-program.png", "--max-steps", "1", "--json"],
            cancellationToken: cancellationToken);
        await Assert.That(missing.ExitCode).IsEqualTo(1);
        await Assert.That(
                ParseJson(missing.Stdout)
                    .GetProperty("status").GetString())
            .IsEqualTo("parse_error");
    }

    [Test]
    [NotInParallel]
    public async Task Root_Timeout_Exit124(
        CancellationToken cancellationToken)
    {
        var source = Program(
            [.. Enumerable.Repeat((Push, 1), 500_000)]);
        var result = await RunCapturedAsync(
            ["--ascii-piet-text", source, "--timeout-ms", "1"],
            cancellationToken: cancellationToken);
        await Assert.That(result.ExitCode).IsEqualTo(124);
        await Assert.That(result.Stderr).Contains("status: timeout");
    }

    [Test]
    [NotInParallel]
    public async Task Root_Cancelled_ExitsQuietly()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var result = await RunCapturedAsync(
            ["--ascii-piet-text", OutputCharProgram('A'),
             "--max-steps", "100"],
            cancellationToken: cancellation.Token);
        await Assert.That(result.ExitCode).IsEqualTo(0);
    }

    [Test]
    [NotInParallel]
    public async Task Display_WaitingTruncatedAndUnavailableReason()
    {
        using var stdout = new StringWriter(new StringBuilder());
        using var stderr = new StringWriter(new StringBuilder());
        var originalOut = Console.Out;
        var originalError = Console.Error;
        try
        {
#pragma warning disable TUnit0055 // Do not overwrite the Console writer
            Console.SetOut(stdout);
            Console.SetError(stderr);
#pragma warning restore TUnit0055
            using var stackDocument = JsonDocument.Parse("[[1,2],3]");
            var step = new PietStepResult(
                "waiting_input", "out", 4, 10, true, 2,
                new PietStepWaitingForInput("int"),
                new PietStepState(
                    new PietStepPosition(1, 2), "down", "right",
                    "white", 3, null,
                    new PietStepLastStep(
                        null, "white", "red", 3,
                        new PietStepPosition(0, 2),
                        new PietStepPosition(1, 2)),
                    stackDocument.RootElement.Clone(),
                    300, 2, true),
                null, null, "too large");
            await Assert.That(
                    PietStepCommandActions.WriteStepResult(step, false))
                .IsEqualTo(3);

            var run = new PietRunResult(
                "runtime_error", string.Empty, true, "boom", 7, 1,
                null, "too large");
            await Assert.That(
                    PietStepCommandActions.WriteRunResult(run, false))
                .IsEqualTo(1);
        }
        finally
        {
#pragma warning disable TUnit0055 // Do not overwrite the Console writer
            Console.SetOut(originalOut);
            Console.SetError(originalError);
#pragma warning restore TUnit0055
        }
        await Assert.That(stdout.ToString()).IsEqualTo("out");
        await Assert.That(stderr.ToString())
            .Contains("waiting for input: int")
            .And.Contains("last: (no command) (white -> red")
            .And.Contains("stack (depth 300): [[1,2],3] (truncated)")
            .And.Contains("(parent stack depth 2)")
            .And.Contains("output truncated: true")
            .And.Contains("stateToken unavailable: too large")
            .And.Contains("status: runtime_error (steps 7)")
            .And.Contains("error: boom");
    }

    [Test]
    public async Task ExitCodeFor_AllStatuses()
    {
        await Assert.That(PietStepCommandActions.ExitCodeFor("completed")).IsEqualTo(0);
        await Assert.That(PietStepCommandActions.ExitCodeFor("paused")).IsEqualTo(0);
        await Assert.That(PietStepCommandActions.ExitCodeFor("step_limit")).IsEqualTo(0);
        await Assert.That(PietStepCommandActions.ExitCodeFor("output_limit")).IsEqualTo(0);
        await Assert.That(PietStepCommandActions.ExitCodeFor("waiting_input")).IsEqualTo(3);
        await Assert.That(PietStepCommandActions.ExitCodeFor("timeout")).IsEqualTo(124);
        await Assert.That(PietStepCommandActions.ExitCodeFor("invalid_request")).IsEqualTo(1);
        await Assert.That(PietStepCommandActions.ExitCodeFor("parse_error")).IsEqualTo(1);
        await Assert.That(PietStepCommandActions.ExitCodeFor("runtime_error")).IsEqualTo(1);
    }

    static string FindFileInRepository(params string[] relativeParts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(
                directory.FullName, Path.Combine(relativeParts));
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }
        throw new FileNotFoundException(
            $"Could not find file: {Path.Combine(relativeParts)}");
    }
}
