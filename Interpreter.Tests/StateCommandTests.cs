using Esolang.Piet.Interpreter.Step;
using Esolang.Piet.Parser;
using Esolang.Piet.Processor;
using System.Text;
using System.Text.Json;

namespace Esolang.Piet.Interpreter.Tests;

public class StateCommandTests
{
    // Golden tokens shared with Processor.Tests: standard Piet with
    // embedded source, inputClosed, stack [-1, int.MinValue, 42] at
    // (3, 4) dp 2 cc 1, 12345 steps, 99 input consumed, 10x8; and
    // Piet++ hash-only with a shared graph stack and a parent.
    const string StandardToken =
        "7vCM7LXd8cJNJnRhnV77WarmBeKK1AhyLCDK3MEEPVy9DJCF";
    const string GraphToken =
        "CE1FM7xTgYsmvc3tEK9wnnfTeJBMT1uGqLJi2TAT33qiH3J96EzDvXoFiPYpztoT3Vo";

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

    static string EncodeToken(
        string source,
        LanguageType language,
        bool includeSource,
        PietResumeState resume,
        long inputConsumed = 0,
        bool inputClosed = false,
        int width = 1,
        int height = 1)
    {
        var token = PietStateToken.Encode(
            source, language, includeSource, resume, inputConsumed,
            inputClosed, width, height, out var reason);
        return token ?? throw new InvalidOperationException(reason);
    }

    static PietResumeState Resume(
        int x = 0,
        int y = 0,
        int directionPointer = 0,
        int codelChooser = 0,
        long steps = 0,
        PietResumeStack? stack = null,
        IReadOnlyList<PietResumeStack>? parents = null)
        => new(
            x, y, directionPointer, codelChooser, steps,
            stack ?? new PietResumeStack([]), parents);

    [Test]
    [NotInParallel]
    public async Task State_StandardToken_WritesShortKeyEnvelope(
        CancellationToken cancellationToken)
    {
        var result = await RunCapturedAsync(
            ["state", StandardToken],
            cancellationToken: cancellationToken);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.Stderr).IsEqualTo(string.Empty);
        // Steps are hoisted to st and not repeated in x; sy/cu are
        // absent for standard Piet.
        await Assert.That(result.Stdout.TrimEnd()).IsEqualTo(
            """{"v":1,"lg":2,"sr":"source","wd":10,"ht":8,"st":12345,"ic":99,"cl":true,"x":{"p":[3,4],"dp":2,"cc":1,"s":[-1,-2147483648,42]}}""");
    }

    [Test]
    [NotInParallel]
    public async Task State_GraphToken_WritesNodeTableWithReferences(
        CancellationToken cancellationToken)
    {
        var result = await RunCapturedAsync(
            ["state", GraphToken],
            cancellationToken: cancellationToken);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.Stderr).IsEqualTo(string.Empty);
        // Hash-only (sh, no sr), sy in the MCP format spelling, and
        // the graph form mirroring the payload node table: node 0
        // is the parent holding a reference to the current stack
        // (node 1), which holds the shared node 2 twice.
        await Assert.That(result.Stdout.TrimEnd()).IsEqualTo(
            """{"v":1,"lg":2,"sh":"6a1bcab6070bbf48888c2906034d8fbc","sy":"ascii-piet++","wd":4,"ht":3,"st":7,"x":{"n":[[[1]],[[2],[2]],[5]],"c":1,"pa":[0]}}""");
    }

    [Test]
    [NotInParallel]
    public async Task State_TokenFromStdin_TrimsWhitespace(
        CancellationToken cancellationToken)
    {
        var result = await RunCapturedAsync(
            ["state", "-"],
            stdin: $"  {StandardToken}\n",
            cancellationToken: cancellationToken);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.Stdout)
            .Contains("\"lg\":2")
            .And.Contains("\"sr\":\"source\"");
    }

    [Test]
    [NotInParallel]
    public async Task State_InvalidToken_ErrorOnStderrExit1(
        CancellationToken cancellationToken)
    {
        var result = await RunCapturedAsync(
            ["state", "bogus"],
            cancellationToken: cancellationToken);

        await Assert.That(result.ExitCode).IsEqualTo(1);
        await Assert.That(result.Stdout).IsEqualTo(string.Empty);
        await Assert.That(result.Stderr)
            .Contains("error: The state token is malformed or corrupted.");
    }

    [Test]
    [NotInParallel]
    public async Task State_PreCancelled_ExitsQuietly()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var result = await RunCapturedAsync(
            ["state", StandardToken],
            cancellationToken: cancellation.Token);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.Stdout).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Convert_InitialStandardState_OmitsDefaults()
    {
        var token = EncodeToken(
            "a", LanguageType.Piet, includeSource: true, Resume());

        var result = PietStateTokenJson.ConvertToken(token);

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.Error).IsNull();
        // st/ic/cl and every x default (p [0,0], dp/cc 0, empty s)
        // are omitted.
        await Assert.That(result.State!.Value.GetRawText()).IsEqualTo(
            """{"v":1,"lg":2,"sr":"a","wd":1,"ht":1,"x":{}}""");
    }

    [Test]
    public async Task Convert_InitialPietPlusPlusState_OmitsDefaultGraph()
    {
        var token = EncodeToken(
            "1", LanguageType.PietPlusPlus, includeSource: true,
            Resume());

        var result = PietStateTokenJson.ConvertToken(token);

        await Assert.That(result.Status).IsEqualTo("completed");
        // sy names Piet++; the single empty current stack with no
        // parents is the default graph, so n/c/pa are all omitted.
        await Assert.That(result.State!.Value.GetRawText()).IsEqualTo(
            """{"v":1,"lg":2,"sr":"1","sy":"ascii-piet++","wd":1,"ht":1,"x":{}}""");
    }

    [Test]
    public async Task Convert_HashOnlyStandardState_HashHexNoSyntax()
    {
        var token = EncodeToken(
            "a", LanguageType.Piet, includeSource: false,
            Resume(y: 0, steps: 3), inputConsumed: 2);

        var result = PietStateTokenJson.ConvertToken(token);

        var state = result.State!.Value;
        await Assert.That(state.TryGetProperty("sr", out _)).IsFalse();
        await Assert.That(state.TryGetProperty("sy", out _)).IsFalse();
        await Assert.That(state.GetProperty("sh").GetString())
            .IsEqualTo(Convert.ToHexStringLower(
                PietStateToken.ComputeSourceHash(
                    "a", LanguageType.Piet)));
        await Assert.That(state.GetProperty("st").GetInt64())
            .IsEqualTo(3);
        await Assert.That(state.GetProperty("ic").GetInt64())
            .IsEqualTo(2);
        await Assert.That(state.TryGetProperty("cl", out _)).IsFalse();
    }

    [Test]
    public async Task Convert_PietPlusPlusCurrentIsNodeZero_OmitsCurrentAndParents()
    {
        var nested = new PietResumeStack([new PietResumeValue(9)]);
        var current = new PietResumeStack(
            [new PietResumeValue(nested), new PietResumeValue(7)]);
        var token = EncodeToken(
            "1", LanguageType.PietPlusPlus, includeSource: true,
            Resume(x: 0, y: 0, stack: current));

        var result = PietStateTokenJson.ConvertToken(token);

        var x = result.State!.Value.GetProperty("x");
        await Assert.That(x.GetProperty("n").GetRawText())
            .IsEqualTo("[[[1],7],[9]]");
        await Assert.That(x.TryGetProperty("c", out _)).IsFalse();
        await Assert.That(x.TryGetProperty("pa", out _)).IsFalse();
    }

    [Test]
    public async Task FromData_StandardLanguageWithNestedStack_UsesGraphForm()
    {
        // No issued standard-Piet token can carry this, but a
        // hand-built data value must not lose the nesting.
        var nested = new PietResumeStack([new PietResumeValue(1)]);
        var data = new PietStateTokenData(
            "a", LanguageType.Piet, null,
            Resume(
                stack: new PietResumeStack(
                    [new PietResumeValue(nested)])),
            0, false, 1, 1);

        var envelope = PietStateTokenJson.FromData(data);

        await Assert.That(envelope.Syntax).IsNull();
        await Assert.That(envelope.State.Stack).IsNull();
        await Assert.That(envelope.State.Nodes).IsNotNull();
        await Assert.That(envelope.State.Nodes![0][0].IsReference)
            .IsTrue();
        await Assert.That(envelope.State.Nodes[0][0].Value)
            .IsEqualTo(1);
        await Assert.That(envelope.State.Nodes[1][0].IsReference)
            .IsFalse();
        await Assert.That(envelope.State.Nodes[1][0].Value)
            .IsEqualTo(1);
    }

    [Test]
    public async Task Convert_InvalidToken_InvalidRequest()
    {
        var result = PietStateTokenJson.ConvertToken("bogus");

        await Assert.That(result.Status).IsEqualTo("invalid_request");
        await Assert.That(result.State).IsNull();
        await Assert.That(result.Error)
            .Contains("malformed or corrupted");
    }

    [Test]
    public async Task ConvertTimed_TimeoutOverride_TimeoutResult()
    {
        using var timeout = new CancellationTokenSource();
        await timeout.CancelAsync();

        var result = PietStateTokenJson.ConvertTokenTimed(
            StandardToken, timeoutMs: 5000, CancellationToken.None,
            timeout.Token);

        await Assert.That(result.Status).IsEqualTo("timeout");
        await Assert.That(result.State).IsNull();
        await Assert.That(result.Error)
            .Contains("timed out after 5000 ms");
    }

    [Test]
    public async Task ConvertTimed_CallerCancelled_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var cancelled = false;
        try
        {
            PietStateTokenJson.ConvertTokenTimed(
                StandardToken, timeoutMs: 5000, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        await Assert.That(cancelled).IsTrue();
    }

    [Test]
    public async Task StateJsonValue_RoundTripsThroughJson()
    {
        var integer = JsonSerializer.Deserialize(
            "-3", PietStepJsonContext.Default.PietStateJsonValue);
        await Assert.That(integer.IsReference).IsFalse();
        await Assert.That(integer.Value).IsEqualTo(-3);
        await Assert.That(JsonSerializer.Serialize(
            integer, PietStepJsonContext.Default.PietStateJsonValue))
            .IsEqualTo("-3");

        var reference = JsonSerializer.Deserialize(
            "[12]", PietStepJsonContext.Default.PietStateJsonValue);
        await Assert.That(reference.IsReference).IsTrue();
        await Assert.That(reference.Value).IsEqualTo(12);
        await Assert.That(JsonSerializer.Serialize(
            reference, PietStepJsonContext.Default.PietStateJsonValue))
            .IsEqualTo("[12]");

        await Assert.That(
            PietStateJsonValue.FromInt(4).IsReference).IsFalse();
        await Assert.That(
            PietStateJsonValue.FromReference(4).Value).IsEqualTo(4);
    }

    [Test]
    [Arguments("true")]
    [Arguments("[]")]
    [Arguments("[1,2]")]
    [Arguments("[\"x\"]")]
    public async Task StateJsonValue_InvalidForm_Throws(string json)
    {
        var threw = false;
        try
        {
            JsonSerializer.Deserialize(
                json, PietStepJsonContext.Default.PietStateJsonValue);
        }
        catch (JsonException)
        {
            threw = true;
        }
        await Assert.That(threw).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task State_StdinTooLong_ErrorOnStderrExit1(
        CancellationToken cancellationToken)
    {
        var result = await RunCapturedAsync(
            ["state", "-"],
            stdin: new string('a', PietStateToken.MaxTokenLength + 65_537),
            cancellationToken: cancellationToken);

        await Assert.That(result.ExitCode).IsEqualTo(1);
        await Assert.That(result.Stdout).IsEqualTo(string.Empty);
        await Assert.That(result.Stderr)
            .Contains("exceeds the maximum length");
    }

    [Test]
    public async Task Convert_PietPlusPlusFlatNonEmptyStack_NodeTableOnly()
    {
        var token = EncodeToken(
            "1", LanguageType.PietPlusPlus, includeSource: true,
            Resume(
                y: 0,
                stack: new PietResumeStack([new PietResumeValue(7)])));

        var result = PietStateTokenJson.ConvertToken(token);

        var x = result.State!.Value.GetProperty("x");
        await Assert.That(x.GetProperty("n").GetRawText())
            .IsEqualTo("[[7]]");
        await Assert.That(x.TryGetProperty("c", out _)).IsFalse();
        await Assert.That(x.TryGetProperty("pa", out _)).IsFalse();
        await Assert.That(x.TryGetProperty("p", out _)).IsFalse();
    }

    [Test]
    public async Task Convert_PietPlusPlusEmptyStackAsOwnParent_KeepsTable()
    {
        var empty = new PietResumeStack([]);
        var token = EncodeToken(
            "1", LanguageType.PietPlusPlus, includeSource: true,
            Resume(stack: empty, parents: [empty]));

        var result = PietStateTokenJson.ConvertToken(token);

        var x = result.State!.Value.GetProperty("x");
        await Assert.That(x.GetProperty("n").GetRawText())
            .IsEqualTo("[[]]");
        await Assert.That(x.TryGetProperty("c", out _)).IsFalse();
        await Assert.That(x.GetProperty("pa").GetRawText())
            .IsEqualTo("[0]");
    }

    [Test]
    public async Task FromData_StandardLanguageWithParents_UsesGraphForm()
    {
        var parent = new PietResumeStack([new PietResumeValue(3)]);
        var data = new PietStateTokenData(
            "a", LanguageType.Piet, null,
            Resume(y: 5, parents: [parent]),
            0, false, 1, 6);

        var envelope = PietStateTokenJson.FromData(data);

        await Assert.That(envelope.State.Position).IsEquivalentTo([0, 5]);
        await Assert.That(envelope.State.Nodes).IsNotNull();
        await Assert.That(envelope.State.Parents).IsEquivalentTo([0]);
        await Assert.That(envelope.State.Current).IsEqualTo(1);
    }

    [Test]
    public async Task ConvertTimed_Success_CompletedResult()
    {
        var result = PietStateTokenJson.ConvertTokenTimed(
            StandardToken, timeoutMs: 5000, CancellationToken.None);

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.State).IsNotNull();
    }

    [Test]
    public async Task StateJson_DeserializesEnvelope()
    {
        var envelope = JsonSerializer.Deserialize(
            """{"v":1,"lg":2,"sy":"ascii-piet++","wd":4,"ht":3,"st":7,"x":{"n":[[[1]],[[2],[2]],[5]],"c":1,"pa":[0]}}""",
            PietStepJsonContext.Default.PietStateJson);

        await Assert.That(envelope).IsNotNull();
        await Assert.That(envelope!.Language).IsEqualTo(2);
        await Assert.That(envelope.Syntax).IsEqualTo("ascii-piet++");
        await Assert.That(envelope.Steps).IsEqualTo(7);
        await Assert.That(envelope.State.Current).IsEqualTo(1);
        await Assert.That(envelope.State.Parents![0]).IsEqualTo(0);
        await Assert.That(envelope.State.Nodes![1][1].IsReference)
            .IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task State_FromJsonArgument_WritesToken(
        CancellationToken cancellationToken)
    {
        var result = await RunCapturedAsync(
            ["state", "--from-json",
             """{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"x":{"s":[1,2]}}"""],
            cancellationToken: cancellationToken);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.Stderr).IsEqualTo(string.Empty);
        var data = PietStateToken.Decode(
            result.Stdout.Trim(), cancellationToken);
        await Assert.That(data.Source).IsEqualTo("ab");
        await Assert.That(data.Resume.Stack.Values
            .Select(static value => value.IntValue))
            .IsEquivalentTo([1, 2]);
    }

    [Test]
    [NotInParallel]
    public async Task State_FromJsonStdin_WritesToken(
        CancellationToken cancellationToken)
    {
        var result = await RunCapturedAsync(
            ["state", "--from-json", "-"],
            stdin: """{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[[1]],[5]]}}""" + "\n",
            cancellationToken: cancellationToken);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.Stderr).IsEqualTo(string.Empty);
        var data = PietStateToken.Decode(
            result.Stdout.Trim(), cancellationToken);
        await Assert.That(data.Language)
            .IsEqualTo(LanguageType.PietPlusPlus);
        await Assert.That(
            data.Resume.Stack.Values[0].Stack!.Values[0].IntValue)
            .IsEqualTo(5);
    }

    [Test]
    [NotInParallel]
    public async Task State_FromJsonHashOnly_ErrorOnStderrExit1(
        CancellationToken cancellationToken)
    {
        var result = await RunCapturedAsync(
            ["state", "--from-json",
             """{"v":1,"lg":2,"sh":"6a1bcab6070bbf48888c2906034d8fbc","wd":2,"ht":1,"x":{}}"""],
            cancellationToken: cancellationToken);

        await Assert.That(result.ExitCode).IsEqualTo(1);
        await Assert.That(result.Stdout).IsEqualTo(string.Empty);
        await Assert.That(result.Stderr).Contains("error: ")
            .And.Contains("hash-only");
    }

    [Test]
    [NotInParallel]
    public async Task State_FromJsonStdinTooLong_ErrorOnStderrExit1(
        CancellationToken cancellationToken)
    {
        var result = await RunCapturedAsync(
            ["state", "--from-json", "-"],
            stdin: new string(
                'a', PietStateTokenJson.MaxJsonLength + 65_537),
            cancellationToken: cancellationToken);

        await Assert.That(result.ExitCode).IsEqualTo(1);
        await Assert.That(result.Stdout).IsEqualTo(string.Empty);
        await Assert.That(result.Stderr)
            .Contains("state JSON exceeds the maximum length");
    }

    [Test]
    [NotInParallel]
    public async Task State_FromJsonPreCancelled_ExitsQuietly()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var result = await RunCapturedAsync(
            ["state", "--from-json",
             """{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[1]]}}"""],
            cancellationToken: cancellation.Token);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.Stdout).IsEqualTo(string.Empty);
    }
}
