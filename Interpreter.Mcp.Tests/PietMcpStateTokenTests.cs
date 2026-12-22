using Esolang.Piet.Interpreter.Step;
using Esolang.Piet.Processor;

namespace Esolang.Piet.Interpreter.Mcp.Tests;

public class PietMcpStateTokenTests
{
    const int Push = 1;
    const int InInt = 14;
    const int InChar = 15;
    const int OutInt = 16;
    const int OutChar = 17;

    static string Program(params (int Command, int BlockSize)[] steps)
        => PietMcpToolsTests.Program(steps);

    static string OutputCharProgram(char c)
        => PietMcpToolsTests.OutputCharProgram(c);

    static string PietPlusPlusProgram(params (int Command, int BlockSize)[] steps)
        => PietMcpToolsTests.PietPlusPlusProgram(steps);

    [Test]
    public async Task StepAsync_PausedIssuesToken_ResumeCompletesWithoutSource()
    {
        var paused = await PietMcpTools.StepAsync(OutputCharProgram('A'), steps: 1);
        await Assert.That(paused.Status).IsEqualTo("paused");
        await Assert.That(paused.StateToken).IsNotNull();
        await Assert.That(paused.StateTokenUnavailableReason).IsNull();

        var completed = await PietMcpTools.StepAsync(
            state: paused.StateToken, advanceSteps: 10);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("A");
        await Assert.That(completed.Steps).IsEqualTo(2);
        await Assert.That(completed.RequestedSteps).IsEqualTo(11);
        await Assert.That(completed.StateToken).IsNull();
        await Assert.That(completed.StateTokenUnavailableReason).IsNull();
        await Assert.That(completed.State!.LastCommand).IsEqualTo("out-char");
    }

    [Test]
    public async Task StepAsync_StepsZeroToken_ResumeFromInitialState()
    {
        var initial = await PietMcpTools.StepAsync(OutputCharProgram('A'), steps: 0);
        await Assert.That(initial.Status).IsEqualTo("paused");
        await Assert.That(initial.StateToken).IsNotNull();

        var completed = await PietMcpTools.StepAsync(state: initial.StateToken);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("A");
        await Assert.That(completed.RequestedSteps)
            .IsEqualTo(PietMcpTools.DefaultAdvanceSteps);
    }

    [Test]
    public async Task StepAsync_AdvanceZero_ObservesResumedStateAndReissues()
    {
        var paused = await PietMcpTools.StepAsync(OutputCharProgram('A'), steps: 1);

        var observed = await PietMcpTools.StepAsync(
            state: paused.StateToken, advanceSteps: 0, input: "ignored");
        await Assert.That(observed.Status).IsEqualTo("paused");
        await Assert.That(observed.Steps).IsEqualTo(1);
        await Assert.That(observed.RequestedSteps).IsEqualTo(1);
        await Assert.That(observed.OutputText).IsEqualTo(string.Empty);
        await Assert.That(observed.InputConsumed).IsEqualTo(0);
        await Assert.That(observed.State!.Stack[0].GetInt32()).IsEqualTo(65);
        // The token does not carry the last step.
        await Assert.That(observed.State.LastStep).IsNull();
        await Assert.That(observed.StateToken).IsNotNull();

        var completed = await PietMcpTools.StepAsync(state: observed.StateToken);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("A");
    }

    [Test]
    public async Task StepAsync_ResumeOutputIsIncrementOnly()
    {
        var source = Program((Push, 'A'), (OutChar, 1), (Push, 'B'), (OutChar, 1));
        var paused = await PietMcpTools.StepAsync(source, steps: 2);
        await Assert.That(paused.OutputText).IsEqualTo("A");

        var completed = await PietMcpTools.StepAsync(state: paused.StateToken);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("B");
        await Assert.That(completed.Steps).IsEqualTo(4);
    }

    [Test]
    public async Task StepAsync_WaitingInputToken_AppendInputResumes()
    {
        var source = Program((InChar, 1), (InChar, 1), (OutChar, 1));
        var waiting = await PietMcpTools.StepAsync(source, input: "A");
        await Assert.That(waiting.Status).IsEqualTo("waiting_input");
        await Assert.That(waiting.StateToken).IsNotNull();
        await Assert.That(waiting.InputConsumed).IsEqualTo(1);

        var completed = await PietMcpTools.StepAsync(
            state: waiting.StateToken, input: "B");
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("B");
        await Assert.That(completed.InputConsumed).IsEqualTo(2);
        await Assert.That(completed.Steps).IsEqualTo(3);
    }

    [Test]
    public async Task StepAsync_WaitingIntToken_PartialLineMustBeResupplied()
    {
        var source = Program((InInt, 1), (OutInt, 1));
        var waiting = await PietMcpTools.StepAsync(source, input: "42");
        await Assert.That(waiting.Status).IsEqualTo("waiting_input");
        await Assert.That(waiting.InputConsumed).IsEqualTo(0);
        await Assert.That(waiting.StateToken).IsNotNull();

        // The partial line was not consumed and is not retained:
        // resuming re-supplies it completed.
        var stillWaiting = await PietMcpTools.StepAsync(
            state: waiting.StateToken, input: "3");
        await Assert.That(stillWaiting.Status).IsEqualTo("waiting_input");
        await Assert.That(stillWaiting.InputConsumed).IsEqualTo(0);
        await Assert.That(stillWaiting.StateToken).IsNotNull();

        var completed = await PietMcpTools.StepAsync(
            state: waiting.StateToken, input: "42\n");
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("42\n");
        await Assert.That(completed.InputConsumed).IsEqualTo(3);
    }

    [Test]
    public async Task StepAsync_ResumeInputClosed_EofPushesNothing()
    {
        var source = Program((InChar, 1), (OutChar, 1));
        var waiting = await PietMcpTools.StepAsync(source);
        await Assert.That(waiting.Status).IsEqualTo("waiting_input");

        var completed = await PietMcpTools.StepAsync(
            state: waiting.StateToken, inputClosed: true);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo(string.Empty);
        await Assert.That(completed.Steps).IsEqualTo(2);
    }

    [Test]
    public async Task StepAsync_HashOnlyToken_RequiresMatchingSource()
    {
        var source = OutputCharProgram('A');
        var paused = await PietMcpTools.StepAsync(
            source, steps: 1, includeStateSource: false);
        await Assert.That(paused.StateToken).IsNotNull();

        var noSource = await PietMcpTools.StepAsync(state: paused.StateToken);
        await Assert.That(noSource.Status).IsEqualTo("invalid_request");
        await Assert.That(noSource.Error).Contains("source is required");
        await Assert.That(noSource.Steps).IsEqualTo(1);
        await Assert.That(noSource.RequestedSteps)
            .IsEqualTo(1 + PietMcpTools.DefaultAdvanceSteps);
        await Assert.That(noSource.StateToken).IsNull();
        await Assert.That(noSource.StateTokenUnavailableReason).IsNull();

        var wrongSource = await PietMcpTools.StepAsync(
            OutputCharProgram('B'), state: paused.StateToken);
        await Assert.That(wrongSource.Status).IsEqualTo("invalid_request");
        await Assert.That(wrongSource.Error).Contains("source hash");

        var wrongFormat = await PietMcpTools.StepAsync(
            source, format: "ascii-piet++", state: paused.StateToken);
        await Assert.That(wrongFormat.Status).IsEqualTo("invalid_request");
        await Assert.That(wrongFormat.Error).Contains("format does not match");

        var completed = await PietMcpTools.StepAsync(
            source, state: paused.StateToken);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("A");
    }

    [Test]
    public async Task StepAsync_EmbeddedToken_SourceAndFormatMustMatchWhenPassed()
    {
        var source = OutputCharProgram('A');
        var paused = await PietMcpTools.StepAsync(source, steps: 1);

        var wrongSource = await PietMcpTools.StepAsync(
            OutputCharProgram('B'), state: paused.StateToken);
        await Assert.That(wrongSource.Status).IsEqualTo("invalid_request");
        await Assert.That(wrongSource.Error).Contains("embedded");

        var wrongFormat = await PietMcpTools.StepAsync(
            format: "ascii-piet++", state: paused.StateToken);
        await Assert.That(wrongFormat.Status).IsEqualTo("invalid_request");
        await Assert.That(wrongFormat.Error).Contains("format does not match");

        var completed = await PietMcpTools.StepAsync(
            source, format: "ascii-piet", state: paused.StateToken);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("A");
    }

    [Test]
    public async Task StepAsync_StepsAndStateAreMutuallyExclusive()
    {
        var paused = await PietMcpTools.StepAsync(OutputCharProgram('A'), steps: 1);

        var both = await PietMcpTools.StepAsync(
            state: paused.StateToken, steps: 5);
        await Assert.That(both.Status).IsEqualTo("invalid_request");
        await Assert.That(both.Error).Contains("mutually exclusive");
        await Assert.That(both.RequestedSteps).IsEqualTo(5);
        await Assert.That(both.StateToken).IsNull();

        var advanceOnly = await PietMcpTools.StepAsync(
            OutputCharProgram('A'), advanceSteps: 5);
        await Assert.That(advanceOnly.Status).IsEqualTo("invalid_request");
        await Assert.That(advanceOnly.Error).Contains("advanceSteps");

        var negativeAdvance = await PietMcpTools.StepAsync(
            state: paused.StateToken, advanceSteps: -1);
        await Assert.That(negativeAdvance.Status).IsEqualTo("invalid_request");
        await Assert.That(negativeAdvance.RequestedSteps).IsEqualTo(0);
    }

    [Test]
    public async Task StepAsync_NoSourceNoState_IsInvalidRequest()
    {
        var result = await PietMcpTools.StepAsync();
        await Assert.That(result.Status).IsEqualTo("invalid_request");
        await Assert.That(result.Error).Contains("source is required");
        await Assert.That(result.StateToken).IsNull();

        var badFormat = await PietMcpTools.StepAsync(
            OutputCharProgram('A'), format: "png", state: "abc");
        await Assert.That(badFormat.Status).IsEqualTo("invalid_request");
        await Assert.That(badFormat.Error).Contains("format must be");

        var longSource = await PietMcpTools.StepAsync(
            new string('a', PietMcpTools.MaxSourceLength + 1), state: "abc");
        await Assert.That(longSource.Status).IsEqualTo("invalid_request");
        await Assert.That(longSource.Error).Contains("source must be at most");

        var longInput = await PietMcpTools.StepAsync(
            state: "abc", input: new string('x', PietMcpTools.MaxInputLength + 1));
        await Assert.That(longInput.Status).IsEqualTo("invalid_request");
        await Assert.That(longInput.Error).Contains("input must be at most");
    }

    [Test]
    public async Task StepAsync_TamperedAndGarbageTokensAreRejected()
    {
        var paused = await PietMcpTools.StepAsync(OutputCharProgram('A'), steps: 1);
        var token = paused.StateToken!;
        // Flip a character in the middle to a different base58 digit.
        var middle = token.Length / 2;
        var replacement = token[middle] == '2' ? '3' : '2';
        var tampered = token[..middle] + replacement + token[(middle + 1)..];

        var tamperedResult = await PietMcpTools.StepAsync(state: tampered);
        await Assert.That(tamperedResult.Status).IsEqualTo("invalid_request");
        await Assert.That(tamperedResult.StateToken).IsNull();
        // The error must not echo token content.
        await Assert.That(tamperedResult.Error).DoesNotContain(tampered);

        foreach (var garbage in new[] { "", "0OIl", "hello", "1111", "ES" })
        {
            var result = await PietMcpTools.StepAsync(state: garbage);
            await Assert.That(result.Status).IsEqualTo("invalid_request");
        }

        var tooLong = await PietMcpTools.StepAsync(
            state: new string('2', PietMcpTools.MaxStateTokenLength + 1));
        await Assert.That(tooLong.Status).IsEqualTo("invalid_request");
        await Assert.That(tooLong.Error).Contains("maximum length");

        var runTooLong = await PietMcpTools.RunAsync(
            state: new string('2', PietMcpTools.MaxStateTokenLength + 1));
        await Assert.That(runTooLong.Status).IsEqualTo("invalid_request");
        await Assert.That(runTooLong.Error).Contains("maximum length");
    }

    // Fixed envelope-crafted tokens (valid CRC32, one zero payload
    // byte) that the Piet encoder would never issue; the envelope
    // checks reject them before the payload is read.
    const string BrainfuckToken = "4ttygDxRwGVJQb";
    const string FungeToken = "4ttygJMPhQmvES";
    const string UnknownLanguageToken = "4ttygXYGwMH4YH";
    const string Version2Token = "4ttyqxpvejuVfq";
    const string UnknownFlagsToken = "4ttygGBuMksXCm";
    const string UnknownCompressionToken = "4ttygGBQWPzKSC";
    const string CorruptDeflateToken = "6muGoUNoUG97bDa74f";
    const string BadMagicToken = "28Cz4bApvoQ4T";
    // A Piet token whose language byte was flipped to Brainfuck
    // without fixing the checksum: corruption, not a language mix-up.
    const string LanguageTamperedToken = "4ttygDxRxh4KJM";

    [Test]
    public async Task StepAsync_OtherLanguageAndVersionTokensAreRejected()
    {
        var languageResult = await PietMcpTools.StepAsync(state: BrainfuckToken);
        await Assert.That(languageResult.Status).IsEqualTo("invalid_request");
        await Assert.That(languageResult.Error).Contains("Brainfuck");
        await Assert.That(languageResult.Error).Contains("not Piet");

        var fungeResult = await PietMcpTools.StepAsync(state: FungeToken);
        await Assert.That(fungeResult.Error).Contains("Funge");

        var unknownResult = await PietMcpTools.StepAsync(state: UnknownLanguageToken);
        await Assert.That(unknownResult.Error).Contains("different language");

        var versionResult = await PietMcpTools.StepAsync(state: Version2Token);
        await Assert.That(versionResult.Status).IsEqualTo("invalid_request");
        await Assert.That(versionResult.Error).Contains("unsupported format version");
    }

    [Test]
    public async Task StepAsync_CraftedEnvelopeErrorsAreRejected()
    {
        // Envelope malformations share one caller-safe message
        // from the common decoder; the distinct messages are for
        // version mismatch, language mismatch, and limit excess.
        var unknownFlags = await PietMcpTools.StepAsync(state: UnknownFlagsToken);
        await Assert.That(unknownFlags.Error).Contains("malformed or corrupted");

        var unknownCompression = await PietMcpTools.StepAsync(
            state: UnknownCompressionToken);
        await Assert.That(unknownCompression.Error)
            .Contains("malformed or corrupted");

        var badMagic = await PietMcpTools.StepAsync(state: BadMagicToken);
        await Assert.That(badMagic.Error).Contains("malformed or corrupted");

        var corrupt = await PietMcpTools.StepAsync(state: CorruptDeflateToken);
        await Assert.That(corrupt.Error).Contains("malformed or corrupted");

        var tampered = await PietMcpTools.StepAsync(state: LanguageTamperedToken);
        await Assert.That(tampered.Error).Contains("malformed or corrupted");
    }

    [Test]
    public async Task StepAsync_IncludeStateSourceInheritsTokenForm()
    {
        var source = Program((Push, 'A'), (OutChar, 1), (Push, 'B'), (OutChar, 1));
        var paused = await PietMcpTools.StepAsync(
            source, steps: 1, includeStateSource: false);
        await Assert.That(paused.StateToken).IsNotNull();

        // Resuming without repeating includeStateSource keeps the
        // issued token hash-only.
        var advanced = await PietMcpTools.StepAsync(
            source, state: paused.StateToken, advanceSteps: 2);
        await Assert.That(advanced.Status).IsEqualTo("paused");
        await Assert.That(advanced.OutputText).IsEqualTo("A");
        await Assert.That(advanced.StateToken).IsNotNull();

        var noSource = await PietMcpTools.StepAsync(state: advanced.StateToken);
        await Assert.That(noSource.Status).IsEqualTo("invalid_request");
        await Assert.That(noSource.Error).Contains("source is required");

        var completed = await PietMcpTools.StepAsync(
            source, state: advanced.StateToken);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("B");
    }

    [Test]
    public async Task StepAsync_PietPlusPlusParentStackTokenRoundTrip()
    {
        // push-stack, down, push 7, push-up, up.
        var source = PietPlusPlusProgram((8, 1), (14, 1), (4, 7), (13, 1), (10, 1));
        var paused = await PietMcpTools.StepAsync(
            source, format: "ascii-piet++", steps: 3);
        await Assert.That(paused.Status).IsEqualTo("paused");
        await Assert.That(paused.State!.ParentStackDepth).IsEqualTo(1);
        await Assert.That(paused.StateToken).IsNotNull();

        // Format and source come from the token.
        var completed = await PietMcpTools.StepAsync(state: paused.StateToken);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.Steps).IsEqualTo(5);
        await Assert.That(completed.State!.ParentStackDepth).IsEqualTo(0);
        await Assert.That(completed.State.StackDepth).IsEqualTo(2);
        await Assert.That(completed.State.Stack[0].GetArrayLength()).IsEqualTo(0);
        await Assert.That(completed.State.Stack[1].GetInt32()).IsEqualTo(7);
    }

    [Test]
    public async Task StepAsync_PietPlusPlusSelfContainingStackIssuesNoToken()
    {
        // push-stack, dup, dup, push-down makes the stack contain
        // itself; a following push keeps the program from completing
        // at that point.
        var source = PietPlusPlusProgram((8, 1), (1, 1), (1, 1), (2, 1), (4, 1));
        var paused = await PietMcpTools.StepAsync(
            source, format: "ascii-piet++", steps: 4);
        await Assert.That(paused.Status).IsEqualTo("paused");
        await Assert.That(paused.StateToken).IsNull();
        await Assert.That(paused.StateTokenUnavailableReason)
            .Contains("contains itself");

        // Re-execution still advances past it.
        var completed = await PietMcpTools.StepAsync(
            source, format: "ascii-piet++", steps: 100);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.StateToken).IsNull();
        await Assert.That(completed.StateTokenUnavailableReason).IsNull();
    }

    [Test]
    public async Task StepAsync_OutputLimitToken_ResumeWithLargerLimit()
    {
        var source = Program((Push, 42), (OutInt, 1));
        var limited = await PietMcpTools.StepAsync(source, maxOutputBytes: 1);
        await Assert.That(limited.Status).IsEqualTo("output_limit");
        await Assert.That(limited.StateToken).IsNotNull();

        var completed = await PietMcpTools.StepAsync(
            state: limited.StateToken, maxOutputBytes: 100);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("42\n");
        await Assert.That(completed.Steps).IsEqualTo(2);
    }

    [Test]
    public async Task StepAsync_RuntimeErrorToken_RetriesSameStep()
    {
        var source = Program((InInt, 1), (InInt, 1), (6, 1), (OutInt, 1));
        var failed = await PietMcpTools.StepAsync(
            source, input: "-2147483648\n-1\n");
        await Assert.That(failed.Status).IsEqualTo("runtime_error");
        await Assert.That(failed.StateToken).IsNotNull();

        var retried = await PietMcpTools.StepAsync(state: failed.StateToken);
        await Assert.That(retried.Status).IsEqualTo("runtime_error");
        await Assert.That(retried.Steps).IsEqualTo(2);
        await Assert.That(retried.StateToken).IsNotNull();
    }

    [Test]
    [NotInParallel]
    public async Task StepAsync_TimeoutToken_ResumeAdvances()
    {
        // The budget only has to outlast parsing the 4-codel
        // source and taking the first step; the loop itself never
        // terminates, so the timeout outcome does not race the
        // machine speed. 2s (not 300ms) keeps a starved CI runner
        // from spending the whole budget before the first step.
        var timedOut = await PietMcpTools.StepAsync(
            "lNkJ", steps: PietMcpTools.MaxStepsCap, timeoutMs: 2_000);
        await Assert.That(timedOut.Status).IsEqualTo("timeout");
        await Assert.That(timedOut.StateToken).IsNotNull();

        var advanced = await PietMcpTools.StepAsync(
            state: timedOut.StateToken, advanceSteps: 10, timeoutMs: 30_000);
        await Assert.That(advanced.Status).IsEqualTo("paused");
        await Assert.That(advanced.Steps).IsEqualTo(timedOut.Steps + 10);
        await Assert.That(advanced.StateToken).IsNotNull();
    }

    [Test]
    public async Task StepAsync_AdvanceStepsOverCap_ClampsRequestedSteps()
    {
        var paused = await PietMcpTools.StepAsync(OutputCharProgram('A'), steps: 1);
        var completed = await PietMcpTools.StepAsync(
            state: paused.StateToken,
            advanceSteps: PietMcpTools.MaxStepsCap + 1);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.RequestedSteps)
            .IsEqualTo(1 + PietMcpTools.MaxStepsCap);
    }

    [Test]
    public async Task StepAsync_CraftedTokenDimensionsMismatch_IsInvalid()
    {
        // The source parses wider than the token's stored
        // dimensions: no issued token can disagree with itself
        // this way (the converted text only trims trailing black).
        var resume = new PietResumeState(
            0, 0, 0, 0, 7, new PietResumeStack([]));
        var token = PietStateToken.Encode(
            OutputCharProgram('A'), Esolang.Piet.Parser.LanguageType.Piet,
            includeSource: true, resume, inputConsumed: 3,
            inputClosed: false, width: 10, height: 2, out _)!;

        var result = await PietMcpTools.StepAsync(state: token, advanceSteps: 5);
        await Assert.That(result.Status).IsEqualTo("invalid_request");
        await Assert.That(result.Error).Contains("dimensions do not match");
        await Assert.That(result.Steps).IsEqualTo(7);
        await Assert.That(result.InputConsumed).IsEqualTo(3);
        await Assert.That(result.RequestedSteps).IsEqualTo(12);

        var runResult = await PietMcpTools.RunAsync(state: token);
        await Assert.That(runResult.Status).IsEqualTo("invalid_request");
        await Assert.That(runResult.Error).Contains("dimensions do not match");
        await Assert.That(runResult.Steps).IsEqualTo(7);
        await Assert.That(runResult.InputConsumed).IsEqualTo(3);
    }

    [Test]
    public async Task StepAsync_TokenDimensionsPadTrimmedSource()
    {
        // A token issued elsewhere (for example by the CLI from an
        // image) stores the converted text plus the program
        // dimensions: the text trims trailing black columns, and
        // resuming pads them back, so a position in the padded
        // black area is inside the program.
        var resume = new PietResumeState(
            99, 4, 0, 0, 7, new PietResumeStack([]));
        var token = PietStateToken.Encode(
            OutputCharProgram('A'), Esolang.Piet.Parser.LanguageType.Piet,
            includeSource: true, resume, inputConsumed: 3,
            inputClosed: false, width: 100, height: 5, out _)!;

        var observed = await PietMcpTools.StepAsync(
            state: token, advanceSteps: 0);
        await Assert.That(observed.Status).IsEqualTo("paused");
        await Assert.That(observed.State!.Position.X).IsEqualTo(99);
        await Assert.That(observed.State.Position.Y).IsEqualTo(4);
        await Assert.That(observed.State.BlockColor).IsEqualTo("black");
        await Assert.That(observed.Steps).IsEqualTo(7);
        await Assert.That(observed.InputConsumed).IsEqualTo(3);
    }

    [Test]
    public async Task StepAsync_CraftedTokenParseError_ReportsBaseCounts()
    {
        var resume = new PietResumeState(
            0, 0, 0, 0, 7, new PietResumeStack([]));
        var token = PietStateToken.Encode(
            "xyz", Esolang.Piet.Parser.LanguageType.Piet,
            includeSource: true, resume, inputConsumed: 3,
            inputClosed: false, width: 10, height: 10, out _)!;

        var result = await PietMcpTools.StepAsync(state: token);
        await Assert.That(result.Status).IsEqualTo("parse_error");
        await Assert.That(result.Steps).IsEqualTo(7);
        await Assert.That(result.InputConsumed).IsEqualTo(3);
        await Assert.That(result.State).IsNull();
        await Assert.That(result.StateToken).IsNull();
    }

    [Test]
    public async Task StepAsync_ExpandedSourceOverCodelCap_IsInvalid()
    {
        // One long row plus many short rows pads to a huge rectangle.
        var source = new string('a', 100_000) + "A"
            + string.Concat(Enumerable.Repeat("aA", 100));

        var reexecuted = await PietMcpTools.StepAsync(source, steps: 1);
        await Assert.That(reexecuted.Status).IsEqualTo("invalid_request");
        await Assert.That(reexecuted.Error).Contains("expands to more than");

        var resume = new PietResumeState(
            0, 0, 0, 0, 0, new PietResumeStack([]));
        var token = PietStateToken.Encode(
            source, Esolang.Piet.Parser.LanguageType.Piet,
            includeSource: true, resume, inputConsumed: 0,
            inputClosed: false, width: 1000, height: 1000, out _)!;
        var resumed = await PietMcpTools.StepAsync(state: token);
        await Assert.That(resumed.Status).IsEqualTo("invalid_request");
        await Assert.That(resumed.Error).Contains("expands to more than");
    }

    [Test]
    [NotInParallel]
    public async Task StepAsync_LargeIncompressibleSource_TokenTooLargeUnlessHashOnly()
    {
        // 300,000 codels of near-random valid ascii-piet characters:
        // the embedded-source token would exceed the issuance size
        // cap, the hash-only token is small.
        var random = new Random(42);
        const string chars = "abcdefijklmnqrstuv ?";
        var source = new string(
            [.. Enumerable.Range(0, 300_000)
                .Select(_ => chars[random.Next(chars.Length)])]);

        var embedded = await PietMcpTools.StepAsync(source, steps: 0);
        await Assert.That(embedded.Status).IsEqualTo("paused");
        await Assert.That(embedded.StateToken).IsNull();
        await Assert.That(embedded.StateTokenUnavailableReason)
            .Contains("too large");

        var hashOnly = await PietMcpTools.StepAsync(
            source, steps: 0, includeStateSource: false);
        await Assert.That(hashOnly.StateToken).IsNotNull();
        var observed = await PietMcpTools.StepAsync(
            source, state: hashOnly.StateToken, advanceSteps: 0);
        await Assert.That(observed.Status).IsEqualTo("paused");
    }

    [Test]
    public async Task StepCore_TimeoutDuringTokenDecode_ReportsTimeout()
    {
        var paused = await PietMcpTools.StepAsync(OutputCharProgram('A'), steps: 1);
        var result = await PietMcpTools.StepCore(
            source: null, formatPietPlusPlus: null, input: string.Empty,
            steps: null, advanceSteps: 5, state: paused.StateToken,
            includeStateSource: true, inputClosed: false,
            timeoutMs: PietMcpTools.DefaultTimeoutMs,
            maxOutputBytes: PietMcpTools.DefaultMaxOutputBytes,
            cancellationToken: CancellationToken.None,
            timeoutTokenOverride: new CancellationToken(canceled: true));

        await Assert.That(result.Status).IsEqualTo("timeout");
        await Assert.That(result.RequestedSteps).IsEqualTo(5);
        await Assert.That(result.State).IsNull();
        await Assert.That(result.StateToken).IsNull();
    }
    [Test]
    [NotInParallel]
    public async Task IssueStateToken_PayloadOverLimitReportsReason()
    {
        // A state nested past the token limit: capture succeeds but
        // payload encoding gives up, and issuance reports the reason.
        var stack = new PietResumeStack([]);
        for (var i = 0; i < PietStateToken.MaxNestingDepth + 1; i++)
            stack = new PietResumeStack([new PietResumeValue(stack)]);
        var program = new Esolang.Piet.Parser.PietProgram(
            1, 1, [Esolang.Piet.Parser.PietColor.Red]);
        var context = new PietContext(
            program, Esolang.Piet.Parser.LanguageType.PietPlusPlus,
            new PietResumeState(0, 0, 0, 0, 0, stack));

        var (token, reason) = PietMcpTools.IssueStateToken(
            context,
            new PietStepState(
                new PietStepPosition(0, 0), "right", "left", "r0g0b1", 1,
                null, null,
                System.Text.Json.JsonDocument.Parse("[]").RootElement.Clone(),
                1, 0, true),
            "s", pietPlusPlus: true,
            includeStateSource: true, inputConsumed: 0,
            inputClosed: false, width: 1, height: 1);
        await Assert.That(token).IsNull();
        await Assert.That(reason).Contains("too large");

        // The snapshot pre-checks reject over-limit parent depth and
        // standard stack depth without capturing the full state.
        static PietStepState Snapshot(long stackDepth, int parentDepth)
            => new(
                new PietStepPosition(0, 0), "right", "left", "red", 1,
                null, null,
                System.Text.Json.JsonDocument.Parse("[]").RootElement.Clone(),
                stackDepth, parentDepth, true);
        var (parentToken, parentReason) = PietMcpTools.IssueStateToken(
            context,
            Snapshot(0, PietStateToken.MaxParentDepth + 1),
            "s", pietPlusPlus: true,
            includeStateSource: true, inputConsumed: 0,
            inputClosed: false, width: 1, height: 1);
        await Assert.That(parentToken).IsNull();
        await Assert.That(parentReason).Contains("too large");

        var (stackToken, stackReason) = PietMcpTools.IssueStateToken(
            context,
            Snapshot(PietStateToken.MaxStackElements + 1L, 0),
            "s", pietPlusPlus: false,
            includeStateSource: true, inputConsumed: 0,
            inputClosed: false, width: 1, height: 1);
        await Assert.That(stackToken).IsNull();
        await Assert.That(stackReason).Contains("too large");

        // The core issuance path (piet_run, no display snapshot)
        // pre-checks the actual stack depth the same way, without
        // copying the over-limit stack.
        var hugeContext = new PietContext(
            program, Esolang.Piet.Parser.LanguageType.Piet,
            new PietResumeState(0, 0, 0, 0, 0,
                new PietResumeStack(
                [
                    .. Enumerable.Range(
                        0, PietStateToken.MaxStackElements + 1)
                        .Select(static _ => new PietResumeValue(1)),
                ])));
        var (hugeToken, hugeReason) = PietMcpTools.IssueStateToken(
            hugeContext, Snapshot(0, 0), "s", pietPlusPlus: false,
            includeStateSource: true, inputConsumed: 0,
            inputClosed: false, width: 1, height: 1);
        await Assert.That(hugeToken).IsNull();
        await Assert.That(hugeReason).Contains("too large");
    }

    [Test]
    public async Task StepAsync_InputClosedPersistsAcrossResume()
    {
        // Pause after declaring the input closed; resuming without
        // repeating inputClosed must keep EOF behavior, and
        // appending input must be rejected.
        var source = Program((InChar, 1), (InChar, 1), (OutChar, 1));
        var paused = await PietMcpTools.StepAsync(
            source, input: "A", steps: 1, inputClosed: true);
        await Assert.That(paused.Status).IsEqualTo("paused");
        await Assert.That(paused.InputConsumed).IsEqualTo(1);
        await Assert.That(paused.StateToken).IsNotNull();

        var completed = await PietMcpTools.StepAsync(
            state: paused.StateToken, advanceSteps: 10);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("A");
        await Assert.That(completed.Steps).IsEqualTo(3);
        await Assert.That(completed.InputConsumed).IsEqualTo(1);

        var appended = await PietMcpTools.StepAsync(
            state: paused.StateToken, input: "B", advanceSteps: 10);
        await Assert.That(appended.Status).IsEqualTo("invalid_request");
        await Assert.That(appended.Error).Contains("inputClosed");
        await Assert.That(appended.Steps).IsEqualTo(1);
        await Assert.That(appended.RequestedSteps).IsEqualTo(11);
        await Assert.That(appended.InputConsumed).IsEqualTo(1);
        await Assert.That(appended.StateToken).IsNull();

        // Observing the resumed state reissues a token that is
        // still closed.
        var observed = await PietMcpTools.StepAsync(
            state: paused.StateToken, advanceSteps: 0);
        await Assert.That(observed.Status).IsEqualTo("paused");
        var appendedAgain = await PietMcpTools.StepAsync(
            state: observed.StateToken, input: "B", advanceSteps: 10);
        await Assert.That(appendedAgain.Status)
            .IsEqualTo("invalid_request");
        await Assert.That(appendedAgain.Error).Contains("inputClosed");
    }

    [Test]
    public async Task RunAsync_StepZeroInitialToken_RunsToCompletion()
    {
        // The flow the state argument exists for: take an initial
        // token with piet_step steps=0, then execute it with
        // piet_run without passing the source again.
        var initial = await PietMcpTools.StepAsync(
            OutputCharProgram('A'), steps: 0);
        await Assert.That(initial.Status).IsEqualTo("paused");
        await Assert.That(initial.StateToken).IsNotNull();

        var completed = await PietMcpTools.RunAsync(
            state: initial.StateToken);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("A");
        await Assert.That(completed.Steps).IsEqualTo(2);
        await Assert.That(completed.InputConsumed).IsEqualTo(0);
        await Assert.That(completed.StateToken).IsNull();
        await Assert.That(completed.StateTokenUnavailableReason).IsNull();
    }

    [Test]
    public async Task RunAsync_StepLimitToken_ResumeContinuesWithIncrement()
    {
        var source = Program((Push, 'A'), (OutChar, 1), (Push, 'B'), (OutChar, 1));
        var limited = await PietMcpTools.RunAsync(source, maxSteps: 2);
        await Assert.That(limited.Status).IsEqualTo("step_limit");
        await Assert.That(limited.OutputText).IsEqualTo("A");
        await Assert.That(limited.Steps).IsEqualTo(2);
        await Assert.That(limited.StateToken).IsNotNull();
        await Assert.That(limited.StateTokenUnavailableReason).IsNull();

        // maxSteps is this call's additional budget; outputText is
        // only the increment and steps stay cumulative.
        var completed = await PietMcpTools.RunAsync(
            state: limited.StateToken, maxSteps: 10);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("B");
        await Assert.That(completed.Steps).IsEqualTo(4);
        await Assert.That(completed.StateToken).IsNull();

        // piet_run declares the input complete, so its token is
        // issued with inputClosed and rejects appended input in
        // both tools.
        var appendedRun = await PietMcpTools.RunAsync(
            state: limited.StateToken, input: "x");
        await Assert.That(appendedRun.Status)
            .IsEqualTo("invalid_request");
        await Assert.That(appendedRun.Error).Contains("inputClosed");
        await Assert.That(appendedRun.Steps).IsEqualTo(2);
        var appendedStep = await PietMcpTools.StepAsync(
            state: limited.StateToken, input: "x", advanceSteps: 10);
        await Assert.That(appendedStep.Status)
            .IsEqualTo("invalid_request");
        await Assert.That(appendedStep.Error).Contains("inputClosed");
    }

    [Test]
    public async Task RunAsync_ResumeAppendsInputBeyondConsumed()
    {
        var source = Program((InChar, 1), (InChar, 1), (OutChar, 1));
        var waiting = await PietMcpTools.StepAsync(source, input: "A");
        await Assert.That(waiting.Status).IsEqualTo("waiting_input");
        await Assert.That(waiting.InputConsumed).IsEqualTo(1);

        var completed = await PietMcpTools.RunAsync(
            state: waiting.StateToken, input: "B");
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("B");
        await Assert.That(completed.Steps).IsEqualTo(3);
        await Assert.That(completed.InputConsumed).IsEqualTo(2);
    }

    [Test]
    public async Task RunAsync_HashOnlyToken_RequiresMatchingSource()
    {
        var source = OutputCharProgram('A');
        var paused = await PietMcpTools.StepAsync(
            source, steps: 1, includeStateSource: false);
        await Assert.That(paused.StateToken).IsNotNull();

        var noSource = await PietMcpTools.RunAsync(state: paused.StateToken);
        await Assert.That(noSource.Status).IsEqualTo("invalid_request");
        await Assert.That(noSource.Error).Contains("source is required");
        await Assert.That(noSource.Steps).IsEqualTo(1);
        await Assert.That(noSource.StateToken).IsNull();

        var wrongSource = await PietMcpTools.RunAsync(
            OutputCharProgram('B'), state: paused.StateToken);
        await Assert.That(wrongSource.Status).IsEqualTo("invalid_request");
        await Assert.That(wrongSource.Error).Contains("source hash");

        var wrongFormat = await PietMcpTools.RunAsync(
            source, format: "ascii-piet++", state: paused.StateToken);
        await Assert.That(wrongFormat.Status).IsEqualTo("invalid_request");
        await Assert.That(wrongFormat.Error).Contains("format does not match");

        var completed = await PietMcpTools.RunAsync(
            source, state: paused.StateToken);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("A");
        await Assert.That(completed.Steps).IsEqualTo(2);
    }

    [Test]
    public async Task RunAsync_EmbeddedToken_SourceAndFormatMustMatch()
    {
        var source = OutputCharProgram('A');
        var paused = await PietMcpTools.StepAsync(source, steps: 1);

        var wrongSource = await PietMcpTools.RunAsync(
            OutputCharProgram('B'), state: paused.StateToken);
        await Assert.That(wrongSource.Status).IsEqualTo("invalid_request");
        await Assert.That(wrongSource.Error).Contains("embedded");

        var wrongFormat = await PietMcpTools.RunAsync(
            format: "ascii-piet++", state: paused.StateToken);
        await Assert.That(wrongFormat.Status).IsEqualTo("invalid_request");
        await Assert.That(wrongFormat.Error).Contains("format does not match");

        var completed = await PietMcpTools.RunAsync(
            source, format: "ascii-piet", state: paused.StateToken);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("A");
    }

    [Test]
    public async Task RunAsync_NoSourceNoStateAndGarbageToken_AreInvalid()
    {
        var noSource = await PietMcpTools.RunAsync();
        await Assert.That(noSource.Status).IsEqualTo("invalid_request");
        await Assert.That(noSource.Error).Contains("source is required");
        await Assert.That(noSource.StateToken).IsNull();

        var garbage = await PietMcpTools.RunAsync(state: "hello");
        await Assert.That(garbage.Status).IsEqualTo("invalid_request");
        await Assert.That(garbage.Steps).IsEqualTo(0);
        await Assert.That(garbage.StateToken).IsNull();

        var badFormat = await PietMcpTools.RunAsync(
            OutputCharProgram('A'), format: "png", state: "abc");
        await Assert.That(badFormat.Status).IsEqualTo("invalid_request");
        await Assert.That(badFormat.Error).Contains("format must be");

        var longSource = await PietMcpTools.RunAsync(
            new string('a', PietMcpTools.MaxSourceLength + 1), state: "abc");
        await Assert.That(longSource.Status).IsEqualTo("invalid_request");
        await Assert.That(longSource.Error).Contains("source must be at most");

        var longInput = await PietMcpTools.RunAsync(
            state: "abc", input: new string('x', PietMcpTools.MaxInputLength + 1));
        await Assert.That(longInput.Status).IsEqualTo("invalid_request");
        await Assert.That(longInput.Error).Contains("input must be at most");
    }

    [Test]
    public async Task RunAsync_OutputLimitIssuesNoTokenWithReason()
    {
        // outputText keeps the fitting prefix of the incomplete
        // step's output, so a boundary token would duplicate it on
        // resume; the reason points at piet_step instead.
        var limited = await PietMcpTools.RunAsync(
            Program((Push, 42), (OutInt, 1)), maxOutputBytes: 1);
        await Assert.That(limited.Status).IsEqualTo("output_limit");
        await Assert.That(limited.OutputText).IsEqualTo("4");
        await Assert.That(limited.Truncated).IsTrue();
        await Assert.That(limited.StateToken).IsNull();
        await Assert.That(limited.StateTokenUnavailableReason)
            .Contains("output_limit");
        await Assert.That(limited.StateTokenUnavailableReason)
            .Contains("piet_step");
    }

    [Test]
    public async Task RunAsync_RuntimeErrorToken_RetriesSameStep()
    {
        var source = Program((InInt, 1), (InInt, 1), (6, 1), (OutInt, 1));
        var failed = await PietMcpTools.RunAsync(
            source, input: "-2147483648\n-1\n");
        await Assert.That(failed.Status).IsEqualTo("runtime_error");
        await Assert.That(failed.Steps).IsEqualTo(2);
        await Assert.That(failed.InputConsumed).IsEqualTo(15);
        await Assert.That(failed.StateToken).IsNotNull();

        var retried = await PietMcpTools.RunAsync(state: failed.StateToken);
        await Assert.That(retried.Status).IsEqualTo("runtime_error");
        await Assert.That(retried.Steps).IsEqualTo(2);
        await Assert.That(retried.InputConsumed).IsEqualTo(15);
        await Assert.That(retried.StateToken).IsNotNull();
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_TimeoutToken_ResumeAdvances()
    {
        // The budget only has to outlast parsing the 4-codel
        // source and taking the first step; the loop itself never
        // terminates, so the timeout outcome does not race the
        // machine speed. 2s (not 300ms) keeps a starved CI runner
        // from spending the whole budget before the first step.
        var timedOut = await PietMcpTools.RunAsync(
            "lNkJ", timeoutMs: 2_000, maxSteps: PietMcpTools.MaxStepsCap);
        await Assert.That(timedOut.Status).IsEqualTo("timeout");
        await Assert.That(timedOut.StateToken).IsNotNull();

        var limited = await PietMcpTools.RunAsync(
            state: timedOut.StateToken, maxSteps: 10, timeoutMs: 30_000);
        await Assert.That(limited.Status).IsEqualTo("step_limit");
        await Assert.That(limited.Steps).IsEqualTo(timedOut.Steps + 10);
        await Assert.That(limited.StateToken).IsNotNull();
    }

    [Test]
    public async Task RunAsync_IncludeStateSourceInheritsTokenForm()
    {
        var source = Program((Push, 'A'), (OutChar, 1), (Push, 'B'), (OutChar, 1));
        var limited = await PietMcpTools.RunAsync(
            source, maxSteps: 1, includeStateSource: false);
        await Assert.That(limited.Status).IsEqualTo("step_limit");
        await Assert.That(limited.StateToken).IsNotNull();

        var noSource = await PietMcpTools.RunAsync(state: limited.StateToken);
        await Assert.That(noSource.Status).IsEqualTo("invalid_request");
        await Assert.That(noSource.Error).Contains("source is required");

        // Resuming without repeating includeStateSource keeps the
        // issued token hash-only.
        var advanced = await PietMcpTools.RunAsync(
            source, state: limited.StateToken, maxSteps: 2);
        await Assert.That(advanced.Status).IsEqualTo("step_limit");
        await Assert.That(advanced.OutputText).IsEqualTo("A");
        await Assert.That(advanced.Steps).IsEqualTo(3);
        await Assert.That(advanced.StateToken).IsNotNull();

        var stillNoSource = await PietMcpTools.RunAsync(
            state: advanced.StateToken);
        await Assert.That(stillNoSource.Status)
            .IsEqualTo("invalid_request");
        await Assert.That(stillNoSource.Error)
            .Contains("source is required");

        var completed = await PietMcpTools.RunAsync(
            source, state: advanced.StateToken);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("B");
        await Assert.That(completed.Steps).IsEqualTo(4);
    }

    [Test]
    public async Task RunCore_TimeoutDuringTokenDecode_ReportsTimeout()
    {
        var paused = await PietMcpTools.StepAsync(
            OutputCharProgram('A'), steps: 1);
        var result = await PietMcpTools.RunCore(
            source: null, formatPietPlusPlus: null, input: string.Empty,
            maxSteps: PietMcpTools.DefaultMaxSteps,
            timeoutMs: PietMcpTools.DefaultTimeoutMs,
            maxOutputBytes: PietMcpTools.DefaultMaxOutputBytes,
            state: paused.StateToken, includeStateSource: null,
            cancellationToken: CancellationToken.None,
            timeoutTokenOverride: new CancellationToken(canceled: true));

        await Assert.That(result.Status).IsEqualTo("timeout");
        await Assert.That(result.Steps).IsEqualTo(0);
        await Assert.That(result.StateToken).IsNull();
        await Assert.That(result.StateTokenUnavailableReason).IsNull();
    }

    [Test]
    public async Task RunAsync_StepLimitWithUnconsumedInput_TokenStaysOpen()
    {
        // piet_run declares its input complete for the call, but a
        // token stopped before consuming it all must stay open:
        // the token does not retain the unconsumed remainder, so
        // the caller re-supplies it when resuming.
        var source = Program((Push, 'A'), (OutChar, 1), (InChar, 1), (OutChar, 1));
        var limited = await PietMcpTools.RunAsync(
            source, input: "B", maxSteps: 2);
        await Assert.That(limited.Status).IsEqualTo("step_limit");
        await Assert.That(limited.OutputText).IsEqualTo("A");
        await Assert.That(limited.InputConsumed).IsEqualTo(0);
        await Assert.That(limited.StateToken).IsNotNull();

        var completed = await PietMcpTools.RunAsync(
            state: limited.StateToken, input: "B");
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("B");
        await Assert.That(completed.InputConsumed).IsEqualTo(1);
        await Assert.That(completed.Steps).IsEqualTo(4);
    }


    [Test]
    public async Task StepAsync_InputClosedWithUnconsumedInput_TokenStaysOpen()
    {
        // Declaring the input complete while part of it is still
        // unconsumed at the stop point must not lose the remainder:
        // the token stays open, the remainder is re-supplied on
        // resume, and the declaration is stored once it is consumed.
        var source = Program((InChar, 1), (InChar, 1), (OutChar, 1));
        var paused = await PietMcpTools.StepAsync(
            source, input: "AB", steps: 1, inputClosed: true);
        await Assert.That(paused.Status).IsEqualTo("paused");
        await Assert.That(paused.InputConsumed).IsEqualTo(1);
        await Assert.That(paused.StateToken).IsNotNull();

        var completed = await PietMcpTools.StepAsync(
            state: paused.StateToken, input: "B", advanceSteps: 10,
            inputClosed: true);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("B");
        await Assert.That(completed.InputConsumed).IsEqualTo(2);

        // The same holds when observing the initial state.
        var initial = await PietMcpTools.StepAsync(
            source, input: "AB", steps: 0, inputClosed: true);
        await Assert.That(initial.Status).IsEqualTo("paused");
        var fromInitial = await PietMcpTools.StepAsync(
            state: initial.StateToken, input: "AB", advanceSteps: 10,
            inputClosed: true);
        await Assert.That(fromInitial.Status).IsEqualTo("completed");
        await Assert.That(fromInitial.OutputText).IsEqualTo("B");
    }

    [Test]
    public async Task RunAsync_ResumeOutputLimit_IncrementAndNoToken()
    {
        var source = Program((Push, 'A'), (OutChar, 1), (Push, 42), (OutInt, 1));
        var limited = await PietMcpTools.RunAsync(source, maxSteps: 2);
        await Assert.That(limited.Status).IsEqualTo("step_limit");
        await Assert.That(limited.StateToken).IsNotNull();

        var outputLimited = await PietMcpTools.RunAsync(
            state: limited.StateToken, maxOutputBytes: 2);
        await Assert.That(outputLimited.Status).IsEqualTo("output_limit");
        await Assert.That(outputLimited.OutputText).IsEqualTo("42");
        await Assert.That(outputLimited.Truncated).IsTrue();
        await Assert.That(outputLimited.Steps).IsEqualTo(3);
        await Assert.That(outputLimited.StateToken).IsNull();
        await Assert.That(outputLimited.StateTokenUnavailableReason)
            .Contains("output_limit");
    }

    [Test]
    public async Task RunToken_StepResumeContinues()
    {
        var source = Program((Push, 'A'), (OutChar, 1), (Push, 'B'), (OutChar, 1));
        var limited = await PietMcpTools.RunAsync(source, maxSteps: 2);
        await Assert.That(limited.Status).IsEqualTo("step_limit");
        await Assert.That(limited.StateToken).IsNotNull();

        var completed = await PietMcpTools.StepAsync(
            state: limited.StateToken, advanceSteps: 10);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("B");
        await Assert.That(completed.Steps).IsEqualTo(4);
    }

    [Test]
    public async Task RunAsync_PietPlusPlusTokenResume()
    {
        // push 65, out-char in Piet++ command numbering.
        var source = PietPlusPlusProgram((4, 'A'), (26, 1));
        var limited = await PietMcpTools.RunAsync(
            source, format: "ascii-piet++", maxSteps: 1);
        await Assert.That(limited.Status).IsEqualTo("step_limit");
        await Assert.That(limited.StateToken).IsNotNull();

        var completed = await PietMcpTools.RunAsync(
            state: limited.StateToken);
        await Assert.That(completed.Status).IsEqualTo("completed");
        await Assert.That(completed.OutputText).IsEqualTo("A");
        await Assert.That(completed.Steps).IsEqualTo(2);
    }

}
