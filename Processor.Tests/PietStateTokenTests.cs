using Esolang.Piet.Parser;
using System.Text;

namespace Esolang.Piet.Processor.Tests;

public class PietStateTokenTests
{
    static async Task AssertStateTokenThrowsAsync(
        PietStateTokenErrorKind kind, Func<Task> action)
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
    }

    static Task AssertStateTokenThrows(
        PietStateTokenErrorKind kind, Action action)
        => AssertStateTokenThrowsAsync(kind, () =>
        {
            action();
            return Task.CompletedTask;
        });

    [Test]
    public async Task Crc32_KnownVector()
    {
        await Assert.That(StateTokenEnvelope.Crc32(Encoding.ASCII.GetBytes("123456789")))
            .IsEqualTo(0xCBF43926u);
        await Assert.That(StateTokenEnvelope.Crc32([])).IsEqualTo(0u);
    }

    [Test]
    public async Task Base58_KnownVectorsAndLeadingZeros()
    {
        await Assert.That(StateTokenEnvelope.Base58Encode([])).IsEqualTo(string.Empty);
        await Assert.That(StateTokenEnvelope.Base58Encode([0])).IsEqualTo("1");
        await Assert.That(StateTokenEnvelope.Base58Encode([0, 0, 0])).IsEqualTo("111");
        await Assert.That(StateTokenEnvelope.Base58Encode(Encoding.ASCII.GetBytes("hello world")))
            .IsEqualTo("StV1DL6CwTryKyV");
        await Assert.That(StateTokenEnvelope.Base58Encode([0, 0, 1])).IsEqualTo("112");
        // 32 needs one digit although the bit-length estimate says two.
        await Assert.That(StateTokenEnvelope.Base58Encode([32])).IsEqualTo("Z");

        await Assert.That(StateTokenEnvelope.Base58Decode("", CancellationToken.None))
            .IsEmpty();
        await Assert.That(StateTokenEnvelope.Base58Decode("111", CancellationToken.None))
            .IsEquivalentTo((byte[])[0, 0, 0]);
        await Assert.That(StateTokenEnvelope.Base58Decode("112", CancellationToken.None))
            .IsEquivalentTo((byte[])[0, 0, 1]);
        await Assert.That(Encoding.ASCII.GetString(
            StateTokenEnvelope.Base58Decode("StV1DL6CwTryKyV", CancellationToken.None)))
            .IsEqualTo("hello world");
    }

    [Test]
    [NotInParallel]
    public async Task Base58_RoundTripsVariousSizes()
    {
        var random = new Random(1234);
        foreach (var size in new[] { 1, 2, 9, 10, 11, 57, 100, 1000, 20000 })
        {
            var data = new byte[size];
            random.NextBytes(data);
            var encoded = StateTokenEnvelope.Base58Encode(data);
            var decoded = StateTokenEnvelope.Base58Decode(encoded, CancellationToken.None);
            await Assert.That(decoded).IsEquivalentTo(data);
        }

        // Leading zero bytes survive the round trip.
        var withZeros = new byte[] { 0, 0, 0, 5, 6, 7 };
        await Assert.That(StateTokenEnvelope.Base58Decode(
            StateTokenEnvelope.Base58Encode(withZeros), CancellationToken.None))
            .IsEquivalentTo(withZeros);
    }

    [Test]
    public async Task Base58_InvalidCharactersRejected()
    {
        foreach (var token in new[] { "0", "O", "I", "l", "abc!", "あ" })
        {
            await AssertStateTokenThrows(
                PietStateTokenErrorKind.Malformed,
                () => StateTokenEnvelope.Base58Decode(token, CancellationToken.None));
        }
    }

    [Test]
    public async Task Base58Decode_CancellationThrows()
    {
        var data = new byte[5000];
        new Random(7).NextBytes(data);
        var token = StateTokenEnvelope.Base58Encode(data);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var cancelled = false;
        try
        {
            StateTokenEnvelope.Base58Decode(token, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        await Assert.That(cancelled).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task Envelope_RoundTripsAndSelectsCompression()
    {
        // Small incompressible payload: no compression wins.
        var small = new byte[] { 1, 2, 3, 4, 5 };
        var smallToken = StateTokenEnvelope.Encode(2, includeSource: true, small)!;
        var (smallInclude, smallPayload) = StateTokenEnvelope.Decode(
            smallToken, 2, CancellationToken.None);
        await Assert.That(smallInclude).IsTrue();
        await Assert.That(smallPayload).IsEquivalentTo(small);
        var smallData = StateTokenEnvelope.Base58Decode(smallToken, CancellationToken.None);
        await Assert.That(smallData[4] & 0b11).IsEqualTo(0);

        // Large compressible payload: a compressed form wins and the
        // token is far shorter than the payload.
        var large = new byte[100_000];
        Array.Fill(large, (byte)'a');
        var largeToken = StateTokenEnvelope.Encode(2, includeSource: false, large)!;
        await Assert.That(largeToken.Length).IsLessThan(1000);
        var (largeInclude, largePayload) = StateTokenEnvelope.Decode(
            largeToken, 2, CancellationToken.None);
        await Assert.That(largeInclude).IsFalse();
        await Assert.That(largePayload).IsEquivalentTo(large);
        var largeData = StateTokenEnvelope.Base58Decode(largeToken, CancellationToken.None);
        await Assert.That(largeData[4] & 0b11).IsNotEqualTo(0);

        // Medium payload exercises the middle Brotli quality tier.
        var medium = new byte[200_000];
        new Random(3).NextBytes(medium.AsSpan(0, 1000));
        for (var i = 1000; i < medium.Length; i++)
            medium[i] = medium[i % 1000];
        var mediumToken = StateTokenEnvelope.Encode(2, includeSource: true, medium);
        await Assert.That(mediumToken).IsNotNull();
        var (_, mediumPayload) = StateTokenEnvelope.Decode(
            mediumToken!, 2, CancellationToken.None);
        await Assert.That(mediumPayload).IsEquivalentTo(medium);
    }

    [Test]
    [NotInParallel]
    public async Task Envelope_TooLargeCompressedPayloadReturnsNull()
    {
        var payload = new byte[200_000];
        new Random(9).NextBytes(payload);
        await Assert.That(StateTokenEnvelope.Encode(2, true, payload)).IsNull();
    }

    [Test]
    [NotInParallel]
    public async Task Envelope_ExpandedPayloadOverLimitRejected()
    {
        // Issuance refuses a payload past the expanded-size cap even
        // though it would compress to almost nothing, so an issued
        // token always decodes.
        var payload = new byte[StateTokenEnvelope.MaxPayloadLength + 1];
        await Assert.That(StateTokenEnvelope.Encode(2, true, payload)).IsNull();

        // A crafted token expanding past the cap is rejected.
        using var compressed = new MemoryStream();
        using (var stream = new System.IO.Compression.DeflateStream(
            compressed, System.IO.Compression.CompressionLevel.Optimal,
            leaveOpen: true))
            stream.Write(payload);
        var data = new byte[5 + compressed.Length + 4];
        data[0] = (byte)'E';
        data[1] = (byte)'S';
        data[2] = 1;
        data[3] = 2;
        data[4] = 0b101;
        compressed.ToArray().CopyTo(data, 5);
        var crc = StateTokenEnvelope.Crc32(data.AsSpan(0, data.Length - 4));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(
            data.AsSpan(^4), crc);
        var token = StateTokenEnvelope.Base58Encode(data);
        await AssertStateTokenThrows(
            PietStateTokenErrorKind.LimitExceeded,
            () => StateTokenEnvelope.Decode(token, 2, CancellationToken.None));
    }

    [Test]
    public async Task Envelope_BrotliCorruptPayloadRejected()
    {
        // Brotli method with garbage payload and a valid checksum.
        var data = new byte[5 + 4 + 4];
        data[0] = (byte)'E';
        data[1] = (byte)'S';
        data[2] = 1;
        data[3] = 2;
        data[4] = 0b110;
        data[5] = 0xFF;
        data[6] = 0xFF;
        data[7] = 0xFF;
        data[8] = 0xFF;
        var crc = StateTokenEnvelope.Crc32(data.AsSpan(0, 9));
        data[9] = (byte)crc;
        data[10] = (byte)(crc >> 8);
        data[11] = (byte)(crc >> 16);
        data[12] = (byte)(crc >> 24);
        var token = StateTokenEnvelope.Base58Encode(data);

        await AssertStateTokenThrows(
            PietStateTokenErrorKind.Malformed,
            () => StateTokenEnvelope.Decode(token, 2, CancellationToken.None));
    }

    [Test]
    public async Task PayloadWriterReader_RoundTrips()
    {
        var writer = new StateTokenPayloadWriter();
        foreach (var value in new ulong[]
            { 0, 1, 127, 128, 300, 16384, uint.MaxValue, ulong.MaxValue })
            writer.WriteUnsigned(value);
        foreach (var value in new long[]
            { 0, -1, 1, -64, 63, int.MinValue, int.MaxValue, long.MinValue, long.MaxValue })
            writer.WriteSigned(value);
        writer.WriteString("ascii-piet++");
        writer.WriteString(string.Empty);
        writer.WriteBytes([9, 8, 7]);

        var reader = new StateTokenPayloadReader(writer.ToArray());
        foreach (var value in new ulong[]
            { 0, 1, 127, 128, 300, 16384, uint.MaxValue, ulong.MaxValue })
            await Assert.That(reader.ReadUnsigned()).IsEqualTo(value);
        foreach (var value in new long[]
            { 0, -1, 1, -64, 63, int.MinValue, int.MaxValue, long.MinValue, long.MaxValue })
            await Assert.That(reader.ReadSigned()).IsEqualTo(value);
        await Assert.That(reader.ReadString(100)).IsEqualTo("ascii-piet++");
        await Assert.That(reader.ReadString(100)).IsEqualTo(string.Empty);
        await Assert.That(reader.ReadBytes(3)).IsEquivalentTo((byte[])[9, 8, 7]);
        reader.EnsureFullyConsumed();
        await Assert.That(reader.Remaining).IsEqualTo(0);
    }

    [Test]
    public async Task PayloadReader_RejectsMalformedInput()
    {
        // Truncated varint.
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => new StateTokenPayloadReader([0x80]).ReadUnsigned());
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => new StateTokenPayloadReader([]).ReadUnsigned());
        // Overlong varint (0 encoded in two bytes).
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => new StateTokenPayloadReader([0x80, 0x00]).ReadUnsigned());
        // Overflowing varint (tenth byte too large / continuation).
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => new StateTokenPayloadReader(
                [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x02])
                .ReadUnsigned());
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => new StateTokenPayloadReader(
                [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01])
                .ReadUnsigned());
        // String longer than the caller's limit.
        var longString = new StateTokenPayloadWriter();
        longString.WriteString("0123456789");
        await AssertStateTokenThrows(PietStateTokenErrorKind.LimitExceeded,
            () => new StateTokenPayloadReader(longString.ToArray()).ReadString(5));
        // String length beyond the remaining payload.
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => new StateTokenPayloadReader([10, (byte)'a']).ReadString(100));
        // Invalid UTF-8.
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => new StateTokenPayloadReader([1, 0xFF]).ReadString(100));
        // Raw bytes beyond the remaining payload.
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            () => new StateTokenPayloadReader([1]).ReadBytes(2));
        // Trailing bytes.
        var trailing = new StateTokenPayloadReader([1, 2]);
        trailing.ReadUnsigned();
        await AssertStateTokenThrows(PietStateTokenErrorKind.Malformed,
            trailing.EnsureFullyConsumed);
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
            standard, inputConsumed: 99);
        await Assert.That(reason).IsNull();
        var decoded = PietStateTokenPayload.Decode(true, payload!);
        await Assert.That(decoded.Source).IsEqualTo("source");
        await Assert.That(decoded.PietPlusPlus).IsFalse();
        await Assert.That(decoded.SourceHash).IsNull();
        await Assert.That(decoded.InputConsumed).IsEqualTo(99);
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
            graph, inputConsumed: 0);
        var graphDecoded = PietStateTokenPayload.Decode(false, graphPayload!);
        await Assert.That(graphDecoded.Source).IsNull();
        await Assert.That(graphDecoded.PietPlusPlus).IsTrue();
        await Assert.That(graphDecoded.SourceHash).IsNotNull();
        await Assert.That(graphDecoded.SourceHash!.Length)
            .IsEqualTo(PietStateTokenPayload.SourceHashLength);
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

    // Writes a payload header (format, source, position, counts) so
    // crafted stack sections can follow.
    static StateTokenPayloadWriter HeaderWriter(
        ulong formatTag = 0, ulong x = 0, ulong y = 0, ulong dp = 0,
        ulong cc = 0, ulong steps = 0, ulong inputConsumed = 0)
    {
        var writer = new StateTokenPayloadWriter();
        writer.WriteUnsigned(formatTag);
        writer.WriteString("s");
        writer.WriteUnsigned(x);
        writer.WriteUnsigned(y);
        writer.WriteUnsigned(dp);
        writer.WriteUnsigned(cc);
        writer.WriteUnsigned(steps);
        writer.WriteUnsigned(inputConsumed);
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
            "s", pietPlusPlus: true, includeSource: true, manyParents, 0);
        await Assert.That(payload).IsNull();
        await Assert.That(reason).Contains("too large");

        // Nesting deeper than the cap.
        var stack = new PietResumeStack([]);
        for (var i = 0; i < PietStateTokenPayload.MaxNestingDepth + 1; i++)
            stack = new PietResumeStack([new PietResumeValue(stack)]);
        var deep = new PietResumeState(0, 0, 0, 0, 0, stack);
        (payload, reason) = PietStateTokenPayload.Encode(
            "s", pietPlusPlus: true, includeSource: true, deep, 0);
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
            "s", pietPlusPlus: true, includeSource: true, wide, 0);
        await Assert.That(payload).IsNull();
        await Assert.That(reason).Contains("too large");

        // Standard stack over the cap.
        (payload, reason) = PietStateTokenPayload.Encode(
            "s", pietPlusPlus: false, includeSource: true, wide, 0);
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
            "s", pietPlusPlus: true, includeSource: true, state, 0);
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
            "s", pietPlusPlus: true, includeSource: true, cyclic, 0);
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
                "s", pietPlusPlus: false, includeSource: true, nested, 0);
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
            resume, inputConsumed: 12, out var reason);
        await Assert.That(token).IsNotNull();
        await Assert.That(reason).IsNull();

        var decoded = PietStateToken.Decode(token!);
        await Assert.That(decoded.Source).IsEqualTo("source");
        await Assert.That(decoded.Language).IsEqualTo(LanguageType.Piet);
        await Assert.That(decoded.SourceHash).IsNull();
        await Assert.That(decoded.InputConsumed).IsEqualTo(12);
        await Assert.That(decoded.Resume.Steps).IsEqualTo(40);
        await Assert.That(decoded.Resume.Stack.Values[0].IntValue).IsEqualTo(-7);

        var hashToken = PietStateToken.Encode(
            "source", LanguageType.PietPlusPlus, includeSource: false,
            new PietResumeState(0, 0, 0, 0, 0, new PietResumeStack([])),
            inputConsumed: 0, out _);
        var hashDecoded = PietStateToken.Decode(hashToken!);
        await Assert.That(hashDecoded.Source).IsNull();
        await Assert.That(hashDecoded.Language)
            .IsEqualTo(LanguageType.PietPlusPlus);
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
                null!, LanguageType.Piet, true, resume, 0, out _);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentNullException>(() =>
        {
            PietStateToken.Encode(
                "s", LanguageType.Piet, true, null!, 0, out _);
            return Task.CompletedTask;
        });
        await AssertThrowsAsync<ArgumentOutOfRangeException>(() =>
        {
            PietStateToken.Encode(
                "s", LanguageType.Piet, true, resume, -1, out _);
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
                "s", (LanguageType)9, true, resume, 0, out _);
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
            "s", LanguageType.Piet, true, hugeSteps, 0, out var reason);
        await Assert.That(token).IsNull();
        await Assert.That(reason).Contains("too large");

        token = PietStateToken.Encode(
            "s", LanguageType.Piet, true, resume, long.MaxValue, out reason);
        await Assert.That(token).IsNull();
        await Assert.That(reason).Contains("too large");

        var longSource = new string('a', PietStateToken.MaxTokenLength + 1);
        token = PietStateToken.Encode(
            longSource, LanguageType.Piet, true, resume, 0, out reason);
        await Assert.That(token).IsNull();
        await Assert.That(reason).Contains("too large");
        // The same source hash-only encodes fine.
        token = PietStateToken.Encode(
            longSource, LanguageType.Piet, false, resume, 0, out reason);
        await Assert.That(token).IsNotNull();
        await Assert.That(reason).IsNull();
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
