using Esolang.Piet.Parser;
using System.Text;
using TUnit.Assertions.Enums;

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
