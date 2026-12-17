using Esolang.Piet.Parser;
using Esolang.Processor;
using TUnit.Assertions.Enums;

namespace Esolang.Piet.Processor.Tests;

public class PietStateTokenTests
{
    static async Task AssertStateTokenThrowsAsync(
        PietStateTokenErrorKind kind, Func<Task> action,
        string? messageContains = null, string? messageExcludes = null)
    {
        PietStateTokenException? caught = null;
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (PietStateTokenException ex)
        {
            caught = ex;
        }
        await Assert.That(caught).IsNotNull();
        await Assert.That(caught!.Kind).IsEqualTo(kind);
        if (messageContains is not null)
            await Assert.That(caught.Message).Contains(messageContains);
        if (messageExcludes is not null)
            await Assert.That(caught.Message)
                .DoesNotContain(messageExcludes);
    }

    static Task AssertStateTokenThrows(
        PietStateTokenErrorKind kind, Action action,
        string? messageContains = null, string? messageExcludes = null)
        => AssertStateTokenThrowsAsync(kind, () =>
        {
            action();
            return Task.CompletedTask;
        }, messageContains, messageExcludes);

    // Tokens issued by the pre-alpha.3 duplicated codec (format
    // version 1) must keep decoding identically through the shared
    // Esolang.Processor.Abstractions envelope; re-encoding the
    // uncompressed states reproduces the same token strings, and
    // the compressed state round-trips through a re-issued token.
    [Test]
    public async Task PietStateToken_DecodesPreAlpha3GoldenTokens()
    {
        // Standard Piet, source embedded, inputClosed, stack
        // [-1, int.MinValue, 42] at (3, 4) dp 2 cc 1, 12345 steps,
        // 99 input consumed, 10x8.
        const string standardToken =
            "7vCM7LXd8cJNJnRhnV77WarmBeKK1AhyLCDK3MEEPVy9DJCF";
        var standard = PietStateToken.Decode(standardToken);
        await Assert.That(standard.Source).IsEqualTo("source");
        await Assert.That(standard.Language).IsEqualTo(LanguageType.Piet);
        await Assert.That(standard.InputConsumed).IsEqualTo(99);
        await Assert.That(standard.InputClosed).IsTrue();
        await Assert.That(standard.Width).IsEqualTo(10);
        await Assert.That(standard.Height).IsEqualTo(8);
        await Assert.That(standard.Resume.X).IsEqualTo(3);
        await Assert.That(standard.Resume.Y).IsEqualTo(4);
        await Assert.That(standard.Resume.DirectionPointer).IsEqualTo(2);
        await Assert.That(standard.Resume.CodelChooser).IsEqualTo(1);
        await Assert.That(standard.Resume.Steps).IsEqualTo(12345);
        await Assert.That(standard.Resume.Stack.Values[0].IntValue)
            .IsEqualTo(-1);
        await Assert.That(standard.Resume.Stack.Values[1].IntValue)
            .IsEqualTo(int.MinValue);
        await Assert.That(standard.Resume.Stack.Values[2].IntValue)
            .IsEqualTo(42);
        var reissued = PietStateToken.Encode(
            "source", LanguageType.Piet, includeSource: true,
            standard.Resume, standard.InputConsumed,
            standard.InputClosed, standard.Width, standard.Height,
            out var reason);
        await Assert.That(reason).IsNull();
        await Assert.That(reissued).IsEqualTo(standardToken);

        // Piet++, hash-only, graph stack with sharing and a parent.
        const string graphToken =
            "CE1FM7xTgYsmvc3tEK9wnnfTeJBMT1uGqLJi2TAT33qiH3J96EzDvXoFiPYpztoT3Vo";
        var graph = PietStateToken.Decode(graphToken);
        await Assert.That(graph.Source).IsNull();
        await Assert.That(graph.Language)
            .IsEqualTo(LanguageType.PietPlusPlus);
        await Assert.That(graph.SourceHash!.AsSpan().SequenceEqual(
            PietStateToken.ComputeSourceHash(
                "pp", LanguageType.PietPlusPlus))).IsTrue();
        await Assert.That(graph.InputClosed).IsFalse();
        await Assert.That(graph.Width).IsEqualTo(4);
        await Assert.That(graph.Height).IsEqualTo(3);
        await Assert.That(graph.Resume.Steps).IsEqualTo(7);
        await Assert.That(graph.Resume.ParentStacks.Count).IsEqualTo(1);
        await Assert.That(graph.Resume.ParentStacks[0].Values[0].Stack)
            .IsSameReferenceAs(graph.Resume.Stack);
        await Assert.That(graph.Resume.Stack.Values[0].Stack)
            .IsSameReferenceAs(graph.Resume.Stack.Values[1].Stack);
        await Assert.That(
            graph.Resume.Stack.Values[0].Stack!.Values[0].IntValue)
            .IsEqualTo(5);
        var graphReissued = PietStateToken.Encode(
            "pp", LanguageType.PietPlusPlus, includeSource: false,
            graph.Resume, graph.InputConsumed, graph.InputClosed,
            graph.Width, graph.Height, out var graphReason);
        await Assert.That(graphReason).IsNull();
        await Assert.That(graphReissued).IsEqualTo(graphToken);

        // A large compressible embedded source (compressed
        // envelope): 5,000 'a' characters, empty stack, 10x8.
        var big = PietStateToken.Decode(
            "XXo5kyLPfEUffeBAKcPVeFvYgAwunfNHfjBw5wsDq7jK1vSVz");
        await Assert.That(big.Source).IsEqualTo(new string('a', 5000));
        await Assert.That(big.Language).IsEqualTo(LanguageType.Piet);
        await Assert.That(big.InputConsumed).IsEqualTo(0);
        await Assert.That(big.InputClosed).IsFalse();
        await Assert.That(big.Resume.X).IsEqualTo(0);
        await Assert.That(big.Resume.Y).IsEqualTo(0);
        await Assert.That(big.Resume.DirectionPointer).IsEqualTo(0);
        await Assert.That(big.Resume.CodelChooser).IsEqualTo(0);
        await Assert.That(big.Resume.Steps).IsEqualTo(0);
        await Assert.That(big.Resume.Stack.Values.Count).IsEqualTo(0);
        await Assert.That(big.Width).IsEqualTo(10);
        await Assert.That(big.Height).IsEqualTo(8);
        var bigReissued = PietStateToken.Encode(
            big.Source!, big.Language, includeSource: true,
            big.Resume, big.InputConsumed, big.InputClosed,
            big.Width, big.Height, out var bigReason);
        await Assert.That(bigReason).IsNull();
        var bigRoundTrip = PietStateToken.Decode(bigReissued!);
        await Assert.That(bigRoundTrip.Source).IsEqualTo(big.Source);
        await Assert.That(bigRoundTrip.Width).IsEqualTo(big.Width);
        await Assert.That(bigRoundTrip.Height).IsEqualTo(big.Height);
    }

    [Test]
    public async Task PietStateToken_DecodeRejectsEnvelopeErrors()
    {
        // Garbage / corrupted tokens are malformed, never echoing
        // token content.
        foreach (var garbage in new[] { "0OIl", "hello", "1111" })
        {
            await AssertStateTokenThrows(
                PietStateTokenErrorKind.Malformed,
                () => PietStateToken.Decode(garbage),
                messageContains: "malformed or corrupted",
                messageExcludes: garbage);
        }
        await AssertStateTokenThrows(
            PietStateTokenErrorKind.Malformed,
            () => PietStateToken.Decode(""),
            messageContains: "malformed or corrupted");

        // Crafted envelope tokens (valid CRC32, one zero payload
        // byte) for other languages and an unknown language tag.
        await AssertStateTokenThrows(
            PietStateTokenErrorKind.LanguageMismatch,
            () => PietStateToken.Decode("4ttygDxRwGVJQb"),
            messageContains: "is for Brainfuck, not Piet");
        await AssertStateTokenThrows(
            PietStateTokenErrorKind.LanguageMismatch,
            () => PietStateToken.Decode("4ttygJMPhQmvES"),
            messageContains: "is for Funge, not Piet");
        await AssertStateTokenThrows(
            PietStateTokenErrorKind.LanguageMismatch,
            () => PietStateToken.Decode("4ttygXYGwMH4YH"),
            messageContains: "is for a different language, not Piet");

        // Format version 2.
        await AssertStateTokenThrows(
            PietStateTokenErrorKind.VersionMismatch,
            () => PietStateToken.Decode("4ttyqxpvejuVfq"),
            messageContains: "unsupported format version");

        // Over the token length cap.
        await AssertStateTokenThrows(
            PietStateTokenErrorKind.LimitExceeded,
            () => PietStateToken.Decode(
                new string('2', PietStateToken.MaxTokenLength + 1)),
            messageContains: "exceeds the maximum length");
    }

    [Test]
    [NotInParallel]
    public async Task PietStateToken_DecodeRejectsExpandedPayloadOverLimit()
    {
        // A crafted token expanding past the payload cap is
        // rejected as limit excess, not malformed.
        var payload = new byte[PietStateToken.MaxPayloadLength + 1];
        using var compressed = new MemoryStream();
        using (var stream = new System.IO.Compression.DeflateStream(
            compressed, System.IO.Compression.CompressionLevel.Optimal,
            leaveOpen: true))
            stream.Write(payload);
        var data = new byte[5 + compressed.Length + 4];
        data[0] = (byte)'E';
        data[1] = (byte)'S';
        data[2] = 1;
        data[3] = (byte)StateTokenLanguage.Piet;
        data[4] = 0b101;
        compressed.ToArray().CopyTo(data, 5);
        var crc = StateTokenFormat.Crc32(data.AsSpan(0, data.Length - 4));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(
            data.AsSpan(^4), crc);
        var token = StateTokenBase58.Encode(data);
        await AssertStateTokenThrows(
            PietStateTokenErrorKind.LimitExceeded,
            () => PietStateToken.Decode(token),
            messageContains: "expands beyond the maximum state size");
    }

    [Test]
    [NotInParallel]
    public async Task PietStateToken_EncodeGivesUpOnOversizedTokens()
    {
        var resume = new PietResumeState(
            0, 0, 0, 0, 0, new PietResumeStack([]));

        // An incompressible embedded source whose compressed form
        // exceeds the issuance cap gives up instead of issuing a
        // huge token; hash-only issuance still works.
        var random = new Random(9);
        var source = new string(
            [.. Enumerable.Range(0, 200_000)
                .Select(_ => (char)random.Next(32, 127))]);
        var token = PietStateToken.Encode(
            source, LanguageType.Piet, includeSource: true,
            resume, 0, false, 10, 8, out var reason);
        await Assert.That(token).IsNull();
        await Assert.That(reason).Contains("too large");
        token = PietStateToken.Encode(
            source, LanguageType.Piet, includeSource: false,
            resume, 0, false, 10, 8, out reason);
        await Assert.That(token).IsNotNull();
        await Assert.That(reason).IsNull();

        // A payload past the expanded-size cap is never issued,
        // however well it would compress: the maximum stack of
        // 5-byte varints expands beyond 16 MB.
        var wide = new PietResumeState(
            0, 0, 0, 0, 0,
            new PietResumeStack(
                [.. Enumerable.Repeat(
                    new PietResumeValue(int.MaxValue),
                    PietStateTokenPayload.MaxStackElements)]));
        token = PietStateToken.Encode(
            "s", LanguageType.Piet, includeSource: true,
            wide, 0, false, 10, 8, out reason);
        await Assert.That(token).IsNull();
        await Assert.That(reason).Contains("too large");
    }

    [Test]
    public async Task PietPayload_DecodeRejectsTruncatedAndBadStrings()
    {
        // Empty payload: the format tag itself is missing.
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, []));

        // Embedded source beyond the byte cap.
        var longSource = new StateTokenPayloadWriter();
        longSource.WriteUnsigned(0);
        longSource.WriteString(
            new string('a', PietStateToken.MaxSourceLength + 1));
        await AssertStateTokenThrows(PietStateTokenErrorKind.LimitExceeded,
            () => PietStateTokenPayload.Decode(true, longSource.ToArray()));

        // Invalid UTF-8 in the embedded source.
        var badUtf8 = new StateTokenPayloadWriter();
        badUtf8.WriteUnsigned(0);
        badUtf8.WriteUnsigned(1);
        badUtf8.WriteRawBytes([0xFF]);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, badUtf8.ToArray()));

        // Hash-only payload truncated inside the source hash.
        var truncatedHash = new StateTokenPayloadWriter();
        truncatedHash.WriteUnsigned(0);
        truncatedHash.WriteRawBytes([1, 2, 3]);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(
                false, truncatedHash.ToArray()));
    }

    [Test]
    public async Task PietPayload_RoundTripsStandardAndGraph()
    {
        var standard = new PietResumeState(
            3, 4, 2, 1, 12345,
            new PietResumeStack(
                [new PietResumeValue(-1), new PietResumeValue(int.MinValue)]));
        var (payload, reason) = PietStateTokenPayload.Encode(
            "source", pietPlusPlus: false, includeSource: true,
            standard, inputConsumed: 99, inputClosed: true,
            width: 10, height: 8);
        await Assert.That(reason).IsNull();
        var decoded = PietStateTokenPayload.Decode(true, payload!);
        await Assert.That(decoded.Source).IsEqualTo("source");
        await Assert.That(decoded.PietPlusPlus).IsFalse();
        await Assert.That(decoded.SourceHash).IsNull();
        await Assert.That(decoded.InputConsumed).IsEqualTo(99);
        await Assert.That(decoded.InputClosed).IsTrue();
        await Assert.That(decoded.Width).IsEqualTo(10);
        await Assert.That(decoded.Height).IsEqualTo(8);
        await Assert.That(decoded.Resume.X).IsEqualTo(3);
        await Assert.That(decoded.Resume.Y).IsEqualTo(4);
        await Assert.That(decoded.Resume.DirectionPointer).IsEqualTo(2);
        await Assert.That(decoded.Resume.CodelChooser).IsEqualTo(1);
        await Assert.That(decoded.Resume.Steps).IsEqualTo(12345);
        await Assert.That(decoded.Resume.Stack.Values[0].IntValue).IsEqualTo(-1);
        await Assert.That(decoded.Resume.Stack.Values[1].IntValue)
            .IsEqualTo(int.MinValue);

        // Graph with sharing and a parent stack.
        var shared = new PietResumeStack([new PietResumeValue(5)]);
        var current = new PietResumeStack(
            [new PietResumeValue(shared), new PietResumeValue(shared)]);
        var parent = new PietResumeStack([new PietResumeValue(current)]);
        var graph = new PietResumeState(0, 0, 0, 0, 7, current, [parent]);
        var (graphPayload, _) = PietStateTokenPayload.Encode(
            "pp", pietPlusPlus: true, includeSource: false,
            graph, inputConsumed: 0, inputClosed: false,
            width: 4, height: 3);
        var graphDecoded = PietStateTokenPayload.Decode(false, graphPayload!);
        await Assert.That(graphDecoded.Source).IsNull();
        await Assert.That(graphDecoded.PietPlusPlus).IsTrue();
        await Assert.That(graphDecoded.SourceHash).IsNotNull();
        await Assert.That(graphDecoded.SourceHash!.Length)
            .IsEqualTo(PietStateTokenPayload.SourceHashLength);
        await Assert.That(graphDecoded.InputClosed).IsFalse();
        await Assert.That(graphDecoded.Width).IsEqualTo(4);
        await Assert.That(graphDecoded.Height).IsEqualTo(3);
        var resume = graphDecoded.Resume;
        await Assert.That(resume.ParentStacks.Count).IsEqualTo(1);
        await Assert.That(resume.ParentStacks[0].Values[0].Stack)
            .IsSameReferenceAs(resume.Stack);
        await Assert.That(resume.Stack.Values[0].Stack)
            .IsSameReferenceAs(resume.Stack.Values[1].Stack);
        await Assert.That(resume.Stack.Values[0].Stack!.Values[0].IntValue)
            .IsEqualTo(5);
    }

    [Test]
    public async Task PietPayload_SourceHashBindsFormat()
    {
        var piet = PietStateTokenPayload.ComputeSourceHash("abc", false);
        var pietPlusPlus = PietStateTokenPayload.ComputeSourceHash("abc", true);
        await Assert.That(piet.AsSpan().SequenceEqual(pietPlusPlus)).IsFalse();
        await Assert.That(piet.Length)
            .IsEqualTo(PietStateTokenPayload.SourceHashLength);
    }

    // Writes a payload header (format, source, dimensions,
    // position, counts, input-closed flag) so crafted stack
    // sections can follow.
    static StateTokenPayloadWriter HeaderWriter(
        ulong formatTag = 0, ulong width = 10, ulong height = 10,
        ulong x = 0, ulong y = 0, ulong dp = 0,
        ulong cc = 0, ulong steps = 0, ulong inputConsumed = 0,
        ulong inputClosed = 0)
    {
        var writer = new StateTokenPayloadWriter();
        writer.WriteUnsigned(formatTag);
        writer.WriteString("s");
        writer.WriteUnsigned(width);
        writer.WriteUnsigned(height);
        writer.WriteUnsigned(x);
        writer.WriteUnsigned(y);
        writer.WriteUnsigned(dp);
        writer.WriteUnsigned(cc);
        writer.WriteUnsigned(steps);
        writer.WriteUnsigned(inputConsumed);
        writer.WriteUnsigned(inputClosed);
        return writer;
    }

    [Test]
    public async Task PietPayload_DecodeRejectsBadHeaderFields()
    {
        var badFormat = HeaderWriter(formatTag: 2);
        badFormat.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, badFormat.ToArray()));

        var badX = HeaderWriter(x: (ulong)int.MaxValue + 1);
        badX.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, badX.ToArray()));

        var badY = HeaderWriter(y: (ulong)int.MaxValue + 1);
        badY.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, badY.ToArray()));

        var badDp = HeaderWriter(dp: 4);
        badDp.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, badDp.ToArray()));

        var badCc = HeaderWriter(cc: 2);
        badCc.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, badCc.ToArray()));

        var badSteps = HeaderWriter(steps: ulong.MaxValue);
        badSteps.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.LimitExceeded,
            () => PietStateTokenPayload.Decode(true, badSteps.ToArray()));

        var badInput = HeaderWriter(inputConsumed: ulong.MaxValue);
        badInput.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.LimitExceeded,
            () => PietStateTokenPayload.Decode(true, badInput.ToArray()));

        // Trailing bytes after an otherwise valid payload.
        var trailing = HeaderWriter();
        trailing.WriteUnsigned(0);
        trailing.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, trailing.ToArray()));
    }

    [Test]
    public async Task PietPayload_DecodeRejectsBadStandardStack()
    {
        var overLimit = HeaderWriter();
        overLimit.WriteUnsigned(PietStateTokenPayload.MaxStackElements + 1UL);
        await AssertStateTokenThrows(PietStateTokenErrorKind.LimitExceeded,
            () => PietStateTokenPayload.Decode(true, overLimit.ToArray()));

        var truncated = HeaderWriter();
        truncated.WriteUnsigned(5);
        truncated.WriteSigned(1);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, truncated.ToArray()));

        var outOfRangeInt = HeaderWriter();
        outOfRangeInt.WriteUnsigned(1);
        outOfRangeInt.WriteSigned((long)int.MaxValue + 1);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, outOfRangeInt.ToArray()));
    }

    [Test]
    public async Task PietPayload_DecodeRejectsBadGraphStack()
    {
        static StateTokenPayloadWriter GraphHeader() => HeaderWriter(formatTag: 1);

        var noNodes = GraphHeader();
        noNodes.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, noNodes.ToArray()));

        var truncatedNodes = GraphHeader();
        truncatedNodes.WriteUnsigned(100);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, truncatedNodes.ToArray()));

        var tooManyNodes = GraphHeader();
        tooManyNodes.WriteUnsigned(PietStateTokenPayload.MaxStackNodes + 1UL);
        await AssertStateTokenThrows(PietStateTokenErrorKind.LimitExceeded,
            () => PietStateTokenPayload.Decode(true, tooManyNodes.ToArray()));

        var tooManyElements = GraphHeader();
        tooManyElements.WriteUnsigned(1);
        tooManyElements.WriteUnsigned(PietStateTokenPayload.MaxStackElements + 1UL);
        await AssertStateTokenThrows(PietStateTokenErrorKind.LimitExceeded,
            () => PietStateTokenPayload.Decode(true, tooManyElements.ToArray()));

        var truncatedElements = GraphHeader();
        truncatedElements.WriteUnsigned(1);
        truncatedElements.WriteUnsigned(100);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, truncatedElements.ToArray()));

        var badTag = GraphHeader();
        badTag.WriteUnsigned(1);
        badTag.WriteUnsigned(1);
        badTag.WriteUnsigned(2);
        badTag.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, badTag.ToArray()));

        var badReference = GraphHeader();
        badReference.WriteUnsigned(1);
        badReference.WriteUnsigned(1);
        badReference.WriteUnsigned(1);
        badReference.WriteUnsigned(5);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, badReference.ToArray()));

        var badCurrent = GraphHeader();
        badCurrent.WriteUnsigned(1);
        badCurrent.WriteUnsigned(0);
        badCurrent.WriteUnsigned(3);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, badCurrent.ToArray()));

        var tooManyParents = GraphHeader();
        tooManyParents.WriteUnsigned(1);
        tooManyParents.WriteUnsigned(0);
        tooManyParents.WriteUnsigned(0);
        tooManyParents.WriteUnsigned(PietStateTokenPayload.MaxParentDepth + 1UL);
        await AssertStateTokenThrows(PietStateTokenErrorKind.LimitExceeded,
            () => PietStateTokenPayload.Decode(true, tooManyParents.ToArray()));

        var truncatedParents = GraphHeader();
        truncatedParents.WriteUnsigned(1);
        truncatedParents.WriteUnsigned(0);
        truncatedParents.WriteUnsigned(0);
        truncatedParents.WriteUnsigned(10);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, truncatedParents.ToArray()));

        // Element counts that would overflow a running total are
        // still classified as limit excess.
        var overflowingCount = GraphHeader();
        overflowingCount.WriteUnsigned(2);
        overflowingCount.WriteUnsigned(1);
        overflowingCount.WriteUnsigned(0);
        overflowingCount.WriteSigned(0);
        overflowingCount.WriteUnsigned(ulong.MaxValue);
        await AssertStateTokenThrows(PietStateTokenErrorKind.LimitExceeded,
            () => PietStateTokenPayload.Decode(true, overflowingCount.ToArray()));

        // Self-referencing node.
        var cyclic = GraphHeader();
        cyclic.WriteUnsigned(1);
        cyclic.WriteUnsigned(1);
        cyclic.WriteUnsigned(1);
        cyclic.WriteUnsigned(0);
        cyclic.WriteUnsigned(0);
        cyclic.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, cyclic.ToArray()));

        // A node unreachable from current/parents.
        var unreachable = GraphHeader();
        unreachable.WriteUnsigned(2);
        unreachable.WriteUnsigned(0);
        unreachable.WriteUnsigned(0);
        unreachable.WriteUnsigned(0);
        unreachable.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, unreachable.ToArray()));
    }

    [Test]
    [NotInParallel]
    public async Task PietPayload_DecodeRejectsExcessiveNesting()
    {
        // A chain of nodes each holding the next, deeper than the cap.
        var depth = PietStateTokenPayload.MaxNestingDepth + 1;
        var writer = HeaderWriter(formatTag: 1);
        writer.WriteUnsigned((ulong)depth);
        for (var i = 0; i < depth - 1; i++)
        {
            writer.WriteUnsigned(1);
            writer.WriteUnsigned(1);
            writer.WriteUnsigned((ulong)(i + 1));
        }
        writer.WriteUnsigned(0);
        writer.WriteUnsigned(0);
        writer.WriteUnsigned(0);

        await AssertStateTokenThrows(PietStateTokenErrorKind.LimitExceeded,
            () => PietStateTokenPayload.Decode(true, writer.ToArray()));
    }

    [Test]
    [NotInParallel]
    public async Task PietPayload_EncodeGivesUpOnOverLimitStates()
    {
        // Parent depth over the cap.
        var empty = new PietResumeStack([]);
        var manyParents = new PietResumeState(
            0, 0, 0, 0, 0, empty,
            [.. Enumerable.Repeat(empty, PietStateTokenPayload.MaxParentDepth + 1)]);
        var (payload, reason) = PietStateTokenPayload.Encode(
            "s", pietPlusPlus: true, includeSource: true, manyParents, 0, inputClosed: false, width: 10, height: 10);
        await Assert.That(payload).IsNull();
        await Assert.That(reason).Contains("too large");

        // Nesting deeper than the cap.
        var stack = new PietResumeStack([]);
        for (var i = 0; i < PietStateTokenPayload.MaxNestingDepth + 1; i++)
            stack = new PietResumeStack([new PietResumeValue(stack)]);
        var deep = new PietResumeState(0, 0, 0, 0, 0, stack);
        (payload, reason) = PietStateTokenPayload.Encode(
            "s", pietPlusPlus: true, includeSource: true, deep, 0, inputClosed: false, width: 10, height: 10);
        await Assert.That(payload).IsNull();
        await Assert.That(reason).Contains("too large");

        // Total elements over the cap (graph form).
        var wide = new PietResumeState(
            0, 0, 0, 0, 0,
            new PietResumeStack(
                [.. Enumerable.Repeat(
                    new PietResumeValue(0),
                    PietStateTokenPayload.MaxStackElements + 1)]));
        (payload, reason) = PietStateTokenPayload.Encode(
            "s", pietPlusPlus: true, includeSource: true, wide, 0, inputClosed: false, width: 10, height: 10);
        await Assert.That(payload).IsNull();
        await Assert.That(reason).Contains("too large");

        // Standard stack over the cap.
        (payload, reason) = PietStateTokenPayload.Encode(
            "s", pietPlusPlus: false, includeSource: true, wide, 0, inputClosed: false, width: 10, height: 10);
        await Assert.That(payload).IsNull();
        await Assert.That(reason).Contains("too large");
    }

    [Test]
    [NotInParallel]
    public async Task PietPayload_EncodeGivesUpOnTooManyNodes()
    {
        var root = new PietResumeStack(
            [.. Enumerable.Range(0, PietStateTokenPayload.MaxStackNodes + 1)
                .Select(_ => new PietResumeValue(new PietResumeStack([])))]);
        var state = new PietResumeState(0, 0, 0, 0, 0, root);
        var (payload, reason) = PietStateTokenPayload.Encode(
            "s", pietPlusPlus: true, includeSource: true, state, 0, inputClosed: false, width: 10, height: 10);
        await Assert.That(payload).IsNull();
        await Assert.That(reason).Contains("too large");
    }

    [Test]
    public async Task PietPayload_EncodeSelfContainingAndStandardMisuse()
    {
        // A cyclic graph (built through the internal shell) is
        // refused with the self-containing reason.
        var shell = new PietResumeStack();
        shell.MutableValues.Add(new PietResumeValue(shell));
        var cyclic = new PietResumeState(0, 0, 0, 0, 0, shell);
        var (payload, reason) = PietStateTokenPayload.Encode(
            "s", pietPlusPlus: true, includeSource: true, cyclic, 0, inputClosed: false, width: 10, height: 10);
        await Assert.That(payload).IsNull();
        await Assert.That(reason).Contains("contains itself");

        // Standard encoding of a nested state is a caller error.
        var nested = new PietResumeState(
            0, 0, 0, 0, 0,
            new PietResumeStack([new PietResumeValue(new PietResumeStack([]))]));
        var thrown = false;
        try
        {
            PietStateTokenPayload.Encode(
                "s", pietPlusPlus: false, includeSource: true, nested, 0, inputClosed: false, width: 10, height: 10);
        }
        catch (ArgumentException)
        {
            thrown = true;
        }
        await Assert.That(thrown).IsTrue();
    }

    [Test]
    public async Task PietStateToken_PublicEncodeDecodeRoundTrip()
    {
        var resume = new PietResumeState(
            1, 2, 3, 1, 40,
            new PietResumeStack([new PietResumeValue(-7)]));
        var token = PietStateToken.Encode(
            "source", LanguageType.Piet, includeSource: true,
            resume, inputConsumed: 12, inputClosed: true,
            width: 5, height: 4, out var reason);
        await Assert.That(token).IsNotNull();
        await Assert.That(reason).IsNull();

        var decoded = PietStateToken.Decode(token!);
        await Assert.That(decoded.Source).IsEqualTo("source");
        await Assert.That(decoded.Language).IsEqualTo(LanguageType.Piet);
        await Assert.That(decoded.SourceHash).IsNull();
        await Assert.That(decoded.InputConsumed).IsEqualTo(12);
        await Assert.That(decoded.InputClosed).IsTrue();
        await Assert.That(decoded.Width).IsEqualTo(5);
        await Assert.That(decoded.Height).IsEqualTo(4);
        await Assert.That(decoded.Resume.Steps).IsEqualTo(40);
        await Assert.That(decoded.Resume.Stack.Values[0].IntValue).IsEqualTo(-7);

        var hashToken = PietStateToken.Encode(
            "source", LanguageType.PietPlusPlus, includeSource: false,
            new PietResumeState(0, 0, 0, 0, 0, new PietResumeStack([])),
            inputConsumed: 0, inputClosed: false,
            width: 1, height: 1, out _);
        var hashDecoded = PietStateToken.Decode(hashToken!);
        await Assert.That(hashDecoded.Source).IsNull();
        await Assert.That(hashDecoded.Language)
            .IsEqualTo(LanguageType.PietPlusPlus);
        await Assert.That(hashDecoded.InputClosed).IsFalse();
        await Assert.That(hashDecoded.Width).IsEqualTo(1);
        await Assert.That(hashDecoded.Height).IsEqualTo(1);
        await Assert.That(hashDecoded.SourceHash!.AsSpan().SequenceEqual(
            PietStateToken.ComputeSourceHash(
                "source", LanguageType.PietPlusPlus))).IsTrue();
    }

    [Test]
    public async Task PietStateToken_PublicArgumentValidation()
    {
        var resume = new PietResumeState(
            0, 0, 0, 0, 0, new PietResumeStack([]));
        await AssertThrowsAsync<ArgumentNullException>(() =>
        {
            PietStateToken.Encode(
                null!, LanguageType.Piet, true, resume, 0, false, 10, 10, out _);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentNullException>(() =>
        {
            PietStateToken.Encode(
                "s", LanguageType.Piet, true, null!, 0, false, 10, 10, out _);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.Encode(
                "s", LanguageType.Piet, true, resume, -1, false, 10, 10, out _);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentNullException>(() =>
        {
            PietStateToken.Decode(null!);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentNullException>(() =>
        {
            PietStateToken.ComputeSourceHash(null!, LanguageType.Piet);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.Encode(
                "s", (LanguageType)9, true, resume, 0, false, 10, 10, out _);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.ComputeSourceHash("s", (LanguageType)9);
            return Task.CompletedTask;
        });

        // Counts and embedded sources beyond the decode caps give
        // up issuance instead of producing an undecodable token.
        var hugeSteps = new PietResumeState(
            0, 0, 0, 0, long.MaxValue, new PietResumeStack([]));
        var token = PietStateToken.Encode(
            "s", LanguageType.Piet, true, hugeSteps, 0, false, 10, 10, out var reason);
        await Assert.That(token).IsNull();
        await Assert.That(reason).Contains("too large");

        token = PietStateToken.Encode(
            "s", LanguageType.Piet, true, resume, long.MaxValue, false, 10, 10, out reason);
        await Assert.That(token).IsNull();
        await Assert.That(reason).Contains("too large");

        var longSource = new string('a', PietStateToken.MaxTokenLength + 1);
        token = PietStateToken.Encode(
            longSource, LanguageType.Piet, true, resume, 0, false, 10, 10, out reason);
        await Assert.That(token).IsNull();
        await Assert.That(reason).Contains("too large");
        // The same source hash-only encodes fine.
        token = PietStateToken.Encode(
            longSource, LanguageType.Piet, false, resume, 0, false, 10, 10, out reason);
        await Assert.That(token).IsNotNull();
        await Assert.That(reason).IsNull();
    }


    [Test]
    public async Task PietPayload_DecodeRejectsBadDimensionsAndInputClosed()
    {
        var zeroWidth = HeaderWriter(width: 0);
        zeroWidth.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, zeroWidth.ToArray()));

        var zeroHeight = HeaderWriter(height: 0);
        zeroHeight.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, zeroHeight.ToArray()));

        var wideWidth = HeaderWriter(
            width: PietStateToken.MaxProgramCodels + 1UL);
        wideWidth.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.LimitExceeded,
            () => PietStateTokenPayload.Decode(true, wideWidth.ToArray()));

        // Each dimension fits alone, but the rectangle does not.
        var hugeRectangle = HeaderWriter(width: 1001, height: 1000);
        hugeRectangle.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.LimitExceeded,
            () => PietStateTokenPayload.Decode(true, hugeRectangle.ToArray()));

        var xOutside = HeaderWriter(width: 3, x: 3);
        xOutside.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, xOutside.ToArray()));

        var yOutside = HeaderWriter(height: 3, y: 3);
        yOutside.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, yOutside.ToArray()));

        var badInputClosed = HeaderWriter(inputClosed: 2);
        badInputClosed.WriteUnsigned(0);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateTokenPayload.Decode(true, badInputClosed.ToArray()));
    }

    [Test]
    public async Task PietStateToken_EncodeValidatesDimensions()
    {
        var resume = new PietResumeState(
            0, 0, 0, 0, 0, new PietResumeStack([]));
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.Encode(
                "s", LanguageType.Piet, true, resume, 0, false, 0, 10,
                out _);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.Encode(
                "s", LanguageType.Piet, true, resume, 0, false, 10, 0,
                out _);
            return Task.CompletedTask;
        });

        var outsideX = new PietResumeState(
            10, 0, 0, 0, 0, new PietResumeStack([]));
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            PietStateToken.Encode(
                "s", LanguageType.Piet, true, outsideX, 0, false, 10, 10,
                out _);
            return Task.CompletedTask;
        });
        var outsideY = new PietResumeState(
            0, 10, 0, 0, 0, new PietResumeStack([]));
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            PietStateToken.Encode(
                "s", LanguageType.Piet, true, outsideY, 0, false, 10, 10,
                out _);
            return Task.CompletedTask;
        });

        // A program over the codel cap gives up issuance instead of
        // producing a token Decode would reject.
        var token = PietStateToken.Encode(
            "s", LanguageType.Piet, true, resume, 0, false,
            PietStateToken.MaxProgramCodels + 1, 1, out var reason);
        await Assert.That(token).IsNull();
        await Assert.That(reason).Contains("too large");
        token = PietStateToken.Encode(
            "s", LanguageType.Piet, true, resume, 0, false,
            1001, 1000, out reason);
        await Assert.That(token).IsNull();
        await Assert.That(reason).Contains("too large");
    }

    [Test]
    public async Task PietStateToken_ProgramEncodeRestoreRoundTrip()
    {
        // Trailing black columns and an all-black middle row: the
        // converted text trims the columns, and the stored
        // dimensions restore the original rectangle.
        var program = new PietProgram(4, 3,
        [
            PietColor.Red, PietColor.Black, PietColor.Black, PietColor.Black,
            PietColor.Black, PietColor.Black, PietColor.Black, PietColor.Black,
            PietColor.Black, PietColor.Blue, PietColor.Black, PietColor.Black,
        ]);
        var resume = new PietResumeState(
            3, 2, 0, 0, 5, new PietResumeStack([]));
        var token = PietStateToken.Encode(
            program, LanguageType.Piet, includeSource: true,
            resume, inputConsumed: 2, inputClosed: true, out var reason);
        await Assert.That(token).IsNotNull();
        await Assert.That(reason).IsNull();

        var decoded = PietStateToken.Decode(token!);
        await Assert.That(decoded.Source).IsEqualTo(
            PietStateToken.FormatSource(program, LanguageType.Piet));
        await Assert.That(decoded.Width).IsEqualTo(4);
        await Assert.That(decoded.Height).IsEqualTo(3);
        await Assert.That(decoded.InputClosed).IsTrue();
        var restored = PietStateToken.RestoreProgram(decoded);
        await Assert.That(restored.Width).IsEqualTo(program.Width);
        await Assert.That(restored.Height).IsEqualTo(program.Height);
        await Assert.That(restored.Codels).IsEquivalentTo(
            program.Codels, CollectionOrdering.Matching);
        // Supplying the same converted text again is accepted.
        var restoredWithSource = PietStateToken.RestoreProgram(
            decoded, decoded.Source);
        await Assert.That(restoredWithSource.Codels).IsEquivalentTo(
            program.Codels, CollectionOrdering.Matching);
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            PietStateToken.RestoreProgram(decoded, "different");
            return Task.CompletedTask;
        });

        // Hash-only: the converted text must be supplied again, as
        // produced by FormatSource.
        var hashToken = PietStateToken.Encode(
            program, LanguageType.Piet, includeSource: false,
            resume, inputConsumed: 2, inputClosed: false, out _);
        var hashDecoded = PietStateToken.Decode(hashToken!);
        await Assert.That(hashDecoded.Source).IsNull();
        await Assert.That(hashDecoded.InputClosed).IsFalse();
        var hashRestored = PietStateToken.RestoreProgram(
            hashDecoded,
            PietStateToken.FormatSource(program, LanguageType.Piet));
        await Assert.That(hashRestored.Codels).IsEquivalentTo(
            program.Codels, CollectionOrdering.Matching);
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            PietStateToken.RestoreProgram(hashDecoded);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            PietStateToken.RestoreProgram(hashDecoded, "different");
            return Task.CompletedTask;
        });
    }

    [Test]
    public async Task PietStateToken_PietPlusPlusProgramRoundTripKeepsBlackRows()
    {
        // All-black leading, middle, and trailing rows plus trailing
        // black columns. A bare row marker per black row would be
        // dropped on re-parsing and shift the rows below it; the
        // converted text writes a black codel for those rows.
        var program = new PietProgram(3, 5,
        [
            (PietColor)0, (PietColor)0, (PietColor)0,
            (PietColor)1, (PietColor)0, (PietColor)0,
            (PietColor)0, (PietColor)0, (PietColor)0,
            (PietColor)0, (PietColor)2, (PietColor)0,
            (PietColor)0, (PietColor)0, (PietColor)0,
        ]);
        var text = PietStateToken.FormatSource(
            program, LanguageType.PietPlusPlus);
        await Assert.That(text).IsEqualTo(" |0| | 1| |");

        var resume = new PietResumeState(
            2, 4, 0, 0, 0, new PietResumeStack([]));
        var token = PietStateToken.Encode(
            program, LanguageType.PietPlusPlus, includeSource: true,
            resume, inputConsumed: 0, inputClosed: false, out _);
        var decoded = PietStateToken.Decode(token!);
        await Assert.That(decoded.Source).IsEqualTo(text);
        await Assert.That(decoded.Width).IsEqualTo(3);
        await Assert.That(decoded.Height).IsEqualTo(5);
        var restored = PietStateToken.RestoreProgram(decoded);
        await Assert.That(restored.Width).IsEqualTo(3);
        await Assert.That(restored.Height).IsEqualTo(5);
        await Assert.That(restored.Codels).IsEquivalentTo(
            program.Codels, CollectionOrdering.Matching);
    }

    [Test]
    public async Task PietStateToken_FormatSourceValidation()
    {
        await AssertThrowsAsync<ArgumentNullException>(() =>
        {
            PietStateToken.FormatSource(null!, LanguageType.Piet);
            return Task.CompletedTask;
        });
        var program = new PietProgram(1, 1, [PietColor.Red]);
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.FormatSource(program, (LanguageType)9);
            return Task.CompletedTask;
        });
        // An empty program converts to empty text in both formats.
        var empty = new PietProgram(0, 0, []);
        await Assert.That(PietStateToken.FormatSource(
            empty, LanguageType.Piet)).IsEqualTo(string.Empty);
        await Assert.That(PietStateToken.FormatSource(
            empty, LanguageType.PietPlusPlus)).IsEqualTo(string.Empty);
        // Colors outside the language's range and codel-count
        // mismatches surface from the formatters.
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.FormatSource(
                new PietProgram(1, 1, [(PietColor)63]),
                LanguageType.Piet);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            PietStateToken.FormatSource(
                new PietProgram(2, 2, [PietColor.Red]),
                LanguageType.PietPlusPlus);
            return Task.CompletedTask;
        });

        // The program Encode overload validates through the same
        // conversion and the text Encode.
        var resume = new PietResumeState(
            0, 0, 0, 0, 0, new PietResumeStack([]));
        await AssertThrowsAsync<ArgumentNullException>(() =>
        {
            PietStateToken.Encode(
                (PietProgram)null!, LanguageType.Piet, true, resume,
                0, false, out _);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentNullException>(() =>
        {
            PietStateToken.Encode(
                program, LanguageType.Piet, true, null!,
                0, false, out _);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.Encode(
                empty, LanguageType.Piet, true, resume,
                0, false, out _);
            return Task.CompletedTask;
        });
    }

    [Test]
    public async Task PietStateToken_ExpandProgramValidationAndPadding()
    {
        var program = new PietProgram(2, 1,
            [PietColor.Red, PietColor.Blue]);
        await AssertThrowsAsync<ArgumentNullException>(() =>
        {
            PietStateToken.ExpandProgram(null!, 2, 1);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.ExpandProgram(program, 0, 1);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.ExpandProgram(program, 2, 0);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            PietStateToken.ExpandProgram(program, 1, 1);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            PietStateToken.ExpandProgram(
                new PietProgram(1, 2, [PietColor.Red, PietColor.Blue]),
                2, 1);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            PietStateToken.ExpandProgram(
                new PietProgram(2, 2, [PietColor.Red]), 2, 2);
            return Task.CompletedTask;
        });

        // Dimension products that would overflow int are rejected
        // instead of wrapping into a misleading allocation size.
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            PietStateToken.ExpandProgram(program, int.MaxValue, 2);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            PietStateToken.ExpandProgram(
                new PietProgram(50000, 50000, []), 50000, 50000);
            return Task.CompletedTask;
        });

        await AssertThrowsAsync<ArgumentException>(() =>
        {
            PietStateToken.ExpandProgram(
                new PietProgram(-1, -1, [PietColor.Red]), 1, 1);
            return Task.CompletedTask;
        });

        var same = PietStateToken.ExpandProgram(program, 2, 1);
        await Assert.That(same).IsSameReferenceAs(program);

        var padded = PietStateToken.ExpandProgram(program, 4, 2);
        await Assert.That(padded.Width).IsEqualTo(4);
        await Assert.That(padded.Height).IsEqualTo(2);
        await Assert.That(padded.Codels).IsEquivalentTo(
            (PietColor[])
            [
                PietColor.Red, PietColor.Blue,
                PietColor.Black, PietColor.Black,
                PietColor.Black, PietColor.Black,
                PietColor.Black, PietColor.Black,
            ],
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task PietStateToken_RestoreProgramRejectsBadTokens()
    {
        await AssertThrowsAsync<ArgumentNullException>(() =>
        {
            PietStateToken.RestoreProgram(null!);
            return Task.CompletedTask;
        });

        var resume = new PietResumeState(
            0, 0, 0, 0, 0, new PietResumeStack([]));
        // Embedded source that does not parse as its format.
        var unparsable = PietStateToken.Decode(PietStateToken.Encode(
            "xyz", LanguageType.Piet, true, resume, 0, false, 10, 10,
            out _)!);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateToken.RestoreProgram(unparsable));
        var unparsablePlusPlus = PietStateToken.Decode(
            PietStateToken.Encode(
                "!", LanguageType.PietPlusPlus, true, resume, 0, false,
                10, 10, out _)!);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateToken.RestoreProgram(unparsablePlusPlus));
        // Non-ASCII source text.
        var nonAscii = PietStateToken.Decode(PietStateToken.Encode(
            "é", LanguageType.Piet, true, resume, 0, false, 10, 10,
            out _)!);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateToken.RestoreProgram(nonAscii));
        // Source parses wider than the token dimensions.
        var tooWide = PietStateToken.Decode(PietStateToken.Encode(
            "lNkJ", LanguageType.Piet, true, resume, 0, false, 1, 2,
            out _)!);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateToken.RestoreProgram(tooWide));

        // Cancellation propagates instead of becoming malformed.
        var valid = PietStateToken.Decode(PietStateToken.Encode(
            "lNkJ", LanguageType.Piet, true, resume, 0, false, 2, 2,
            out _)!);
        await AssertThrowsAsync<OperationCanceledException>(() =>
        {
            PietStateToken.RestoreProgram(
                valid, cancellationToken: new CancellationToken(true));
            return Task.CompletedTask;
        });
    }


    [Test]
    public async Task PietStateToken_RestoreProgramBoundsExpansion()
    {
        // A crafted token whose source would expand far beyond the
        // stored dimensions (one long row plus many short rows) is
        // rejected before parsing pads it into a huge rectangle.
        var resume = new PietResumeState(
            0, 0, 0, 0, 0, new PietResumeStack([]));
        var wideSource = new string('l', 50_000) + "L"
            + string.Concat(Enumerable.Repeat("lL", 50_000));
        var wide = PietStateToken.Decode(PietStateToken.Encode(
            wideSource, LanguageType.Piet, true, resume, 0, false,
            1, 1, out _)!);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateToken.RestoreProgram(wide));

        var widePlusPlusSource = new string('0', 50_000) + "|"
            + string.Concat(Enumerable.Repeat("0|", 50_000));
        var widePlusPlus = PietStateToken.Decode(PietStateToken.Encode(
            widePlusPlusSource, LanguageType.PietPlusPlus, true,
            resume, 0, false, 1, 1, out _)!);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateToken.RestoreProgram(widePlusPlus));

        // Height overflow in both formats.
        var tall = PietStateToken.Decode(PietStateToken.Encode(
            string.Concat(Enumerable.Repeat("lL", 100)),
            LanguageType.Piet, true, resume, 0, false, 10, 10, out _)!);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateToken.RestoreProgram(tall));
        var tallPlusPlus = PietStateToken.Decode(PietStateToken.Encode(
            string.Concat(Enumerable.Repeat("0|", 100)),
            LanguageType.PietPlusPlus, true, resume, 0, false,
            10, 10, out _)!);
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => PietStateToken.RestoreProgram(tallPlusPlus));

        // Newlines in the stored text are ignored by both the
        // dimension bound and the parsers.
        var withNewlines = PietStateToken.Decode(PietStateToken.Encode(
            "lL\nlL", LanguageType.Piet, true, resume, 0, false,
            2, 2, out _)!);
        var restoredNewlines = PietStateToken.RestoreProgram(withNewlines);
        await Assert.That(restoredNewlines.Width).IsEqualTo(2);
        await Assert.That(restoredNewlines.Height).IsEqualTo(2);
        var plusPlusNewlines = PietStateToken.Decode(
            PietStateToken.Encode(
                "0|\n0|", LanguageType.PietPlusPlus, true, resume,
                0, false, 1, 2, out _)!);
        var restoredPlusPlus =
            PietStateToken.RestoreProgram(plusPlusNewlines);
        await Assert.That(restoredPlusPlus.Height).IsEqualTo(2);

        // Directly constructed token data is validated too.
        var badLanguage = new PietStateTokenData(
            "lL", (LanguageType)9, null, resume, 0, false, 2, 1);
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.RestoreProgram(badLanguage);
            return Task.CompletedTask;
        });
        var badWidth = new PietStateTokenData(
            "lL", LanguageType.Piet, null, resume, 0, false, 0, 1);
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.RestoreProgram(badWidth);
            return Task.CompletedTask;
        });
        var badHeight = new PietStateTokenData(
            "lL", LanguageType.Piet, null, resume, 0, false, 2, 0);
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.RestoreProgram(badHeight);
            return Task.CompletedTask;
        });
    }

    [Test]
    public async Task PietStateToken_AllBlackProgramsRoundTrip()
    {
        foreach (var language in new[]
            { LanguageType.Piet, LanguageType.PietPlusPlus })
        {
            var program = new PietProgram(3, 3,
                [.. Enumerable.Repeat(PietColor.Black, 9)]);
            var resume = new PietResumeState(
                2, 2, 0, 0, 0, new PietResumeStack([]));
            var token = PietStateToken.Encode(
                program, language, includeSource: true,
                resume, inputConsumed: 0, inputClosed: false, out _);
            var restored = PietStateToken.RestoreProgram(
                PietStateToken.Decode(token!));
            await Assert.That(restored.Width).IsEqualTo(3);
            await Assert.That(restored.Height).IsEqualTo(3);
            await Assert.That(restored.Codels).IsEquivalentTo(
                program.Codels, CollectionOrdering.Matching);
        }

        // Standard Piet with all-black leading and trailing rows.
        var standard = new PietProgram(3, 4,
        [
            PietColor.Black, PietColor.Black, PietColor.Black,
            PietColor.Red, PietColor.Black, PietColor.Black,
            PietColor.Black, PietColor.Blue, PietColor.Black,
            PietColor.Black, PietColor.Black, PietColor.Black,
        ]);
        var standardToken = PietStateToken.Encode(
            standard, LanguageType.Piet, includeSource: true,
            new PietResumeState(0, 0, 0, 0, 0, new PietResumeStack([])),
            inputConsumed: 0, inputClosed: false, out _);
        var standardRestored = PietStateToken.RestoreProgram(
            PietStateToken.Decode(standardToken!));
        await Assert.That(standardRestored.Codels).IsEquivalentTo(
            standard.Codels, CollectionOrdering.Matching);
    }

    [Test]
    public async Task PietStateToken_ProgramEncodeValidation()
    {
        var program = new PietProgram(2, 2,
            [PietColor.Red, PietColor.Blue, PietColor.Green, PietColor.Cyan]);
        var resume = new PietResumeState(
            0, 0, 0, 0, 0, new PietResumeStack([]));
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.Encode(
                program, (LanguageType)9, true, resume, 0, false,
                out _);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.Encode(
                program, LanguageType.Piet, true, resume, -1, false,
                out _);
            return Task.CompletedTask;
        });
        var outside = new PietResumeState(
            2, 0, 0, 0, 0, new PietResumeStack([]));
        await AssertThrowsAsync<ArgumentException>(() =>
        {
            PietStateToken.Encode(
                program, LanguageType.Piet, true, outside, 0, false,
                out _);
            return Task.CompletedTask;
        });

        // Over the codel cap, issuance is given up before the
        // program is formatted to text.
        var huge = new PietProgram(1001, 1000,
            [.. Enumerable.Repeat(PietColor.Black, 1001 * 1000)]);
        var token = PietStateToken.Encode(
            huge, LanguageType.Piet, true, resume, 0, false,
            out var reason);
        await Assert.That(token).IsNull();
        await Assert.That(reason).Contains("too large");

        var hugeSteps = new PietResumeState(
            0, 0, 0, 0, long.MaxValue, new PietResumeStack([]));
        token = PietStateToken.Encode(
            program, LanguageType.Piet, true, hugeSteps, 0, false,
            out reason);
        await Assert.That(token).IsNull();
        await Assert.That(reason).Contains("too large");
    }

    static async Task AssertThrowsAsync<TException>(Func<Task> action)
        where TException : Exception
    {
        var thrown = false;
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (TException)
        {
            thrown = true;
        }
        await Assert.That(thrown).IsTrue();
    }
}
