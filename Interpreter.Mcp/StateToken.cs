using Esolang.Piet.Processor;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Esolang.Piet.Interpreter.Mcp;

/// <summary>
/// Why a state token was rejected. The kinds map to distinct
/// <c>invalid_request</c> messages so a caller can tell a corrupted
/// token from a version or language mix-up and from a size limit.
/// </summary>
enum StateTokenErrorKind
{
    /// <summary>The token is not well-formed (bad encoding, checksum, or structure).</summary>
    Malformed,

    /// <summary>The token uses an unsupported format version.</summary>
    VersionMismatch,

    /// <summary>The token was issued for a different language.</summary>
    LanguageMismatch,

    /// <summary>The token or its expanded state exceeds a size limit.</summary>
    LimitExceeded,
}

/// <summary>
/// A state token was rejected. The message never contains token
/// content, so it is safe to return to the caller.
/// </summary>
sealed class StateTokenException(
    StateTokenErrorKind kind, string message) : Exception(message)
{
    /// <summary>Why the token was rejected.</summary>
    public StateTokenErrorKind Kind { get; } = kind;
}

/// <summary>
/// The state-token envelope shared by the Esolang-NET MCP servers:
/// a binary form
/// <c>[magic 'E' 'S'][version][language tag][flags][payload][CRC32]</c>
/// compressed with the smallest of no compression / raw Deflate /
/// Brotli and encoded as base58 (Bitcoin alphabet) so it can be
/// copied as a plain string. Flags bits 0-1 select the compression
/// (0 = none, 1 = Deflate, 2 = Brotli) and bit 2 records whether
/// the payload embeds the source; other bits are rejected. The
/// CRC32 (IEEE, little-endian) covers the header and the compressed
/// payload and detects corruption or copy truncation; it is not a
/// signature, so decoding validates the payload structure and all
/// state limits as if the token were hand-crafted. This code is
/// replicated per language repository with an identical format
/// specification (language tags: Brainfuck = 1, Piet = 2,
/// Funge = 3); only the payload differs per language.
/// </summary>
static class StateToken
{
    /// <summary>Language tag for Piet tokens.</summary>
    public const byte PietLanguageTag = 2;

    /// <summary>Maximum accepted token length in characters.</summary>
    public const int MaxTokenLength = 1_000_000;

    /// <summary>Maximum accepted expanded payload size in bytes.</summary>
    public const int MaxPayloadLength = 16 * 1024 * 1024;

    /// <summary>
    /// Largest compressed payload a token is issued for. Beyond this
    /// the token would be over ~175,000 characters (and base58
    /// encoding it disproportionately slow), so issuance is given up
    /// instead; embedding less (hash-only source) usually avoids it.
    /// </summary>
    public const int MaxIssuedCompressedLength = 128 * 1024;

    const byte FormatVersion = 1;
    const int HeaderLength = 5;
    const int CrcLength = 4;

    /// <summary>
    /// Encodes a payload as a state token, trying no compression,
    /// Deflate, and Brotli and keeping the smallest result (ties keep
    /// the simpler form). Returns <see langword="null"/> when even
    /// the smallest compressed form exceeds
    /// <see cref="MaxIssuedCompressedLength"/>.
    /// </summary>
    public static string? Encode(byte languageTag, bool includeSource, byte[] payload)
    {
        var method = 0;
        var compressed = payload;
        var deflated = Compress(payload, method: 1);
        if (deflated.Length < compressed.Length)
        {
            method = 1;
            compressed = deflated;
        }
        var brotlied = Compress(payload, method: 2);
        if (brotlied.Length < compressed.Length)
        {
            method = 2;
            compressed = brotlied;
        }
        if (compressed.Length > MaxIssuedCompressedLength)
            return null;

        var data = new byte[HeaderLength + compressed.Length + CrcLength];
        data[0] = (byte)'E';
        data[1] = (byte)'S';
        data[2] = FormatVersion;
        data[3] = languageTag;
        data[4] = (byte)(method | (includeSource ? 0b100 : 0));
        compressed.CopyTo(data, HeaderLength);
        var crc = Crc32(data.AsSpan(0, HeaderLength + compressed.Length));
        data[^4] = (byte)crc;
        data[^3] = (byte)(crc >> 8);
        data[^2] = (byte)(crc >> 16);
        data[^1] = (byte)(crc >> 24);
        return Base58Encode(data);
    }

    /// <summary>
    /// Decodes and validates a state token for the expected language,
    /// returning whether the payload embeds the source and the
    /// expanded payload. Throws <see cref="StateTokenException"/>
    /// with a caller-safe message on any rejection, and
    /// <see cref="OperationCanceledException"/> when
    /// <paramref name="cancellationToken"/> fires during the base58
    /// conversion of a long token.
    /// </summary>
    public static (bool IncludeSource, byte[] Payload) Decode(
        string token, byte expectedLanguageTag, CancellationToken cancellationToken)
    {
        if (token.Length > MaxTokenLength)
            throw new StateTokenException(
                StateTokenErrorKind.LimitExceeded,
                $"The state token exceeds the maximum length of {MaxTokenLength} characters.");
        if (token.Length == 0)
            throw Malformed("The state token is empty.");

        var data = Base58Decode(token, cancellationToken);
        if (data.Length < HeaderLength + CrcLength)
            throw Malformed("The state token is too short to be a state token.");
        if (data[0] != (byte)'E' || data[1] != (byte)'S')
            throw Malformed("The state token is not a state token (bad magic).");
        if (data[2] != FormatVersion)
            throw new StateTokenException(
                StateTokenErrorKind.VersionMismatch,
                "The state token uses an unsupported format version.");
        if (data[3] != expectedLanguageTag)
            throw new StateTokenException(
                StateTokenErrorKind.LanguageMismatch,
                $"The state token is for {LanguageName(data[3])}, not {LanguageName(expectedLanguageTag)}.");
        var flags = data[4];
        if ((flags & ~0b111) != 0)
            throw Malformed("The state token has unknown flag bits set.");
        var method = flags & 0b11;
        if (method == 3)
            throw Malformed("The state token uses an unknown compression method.");

        var storedCrc = (uint)(data[^4] | data[^3] << 8 | data[^2] << 16 | data[^1] << 24);
        if (storedCrc != Crc32(data.AsSpan(0, data.Length - CrcLength)))
            throw Malformed("The state token is corrupted (checksum mismatch).");

        var compressed = data[HeaderLength..^CrcLength];
        var payload = method == 0
            ? compressed.Length <= MaxPayloadLength
                ? compressed
                : throw PayloadTooLarge()
            : Decompress(compressed, method);
        return ((flags & 0b100) != 0, payload);
    }

    static StateTokenException Malformed(string message)
        => new(StateTokenErrorKind.Malformed, message);

    static StateTokenException PayloadTooLarge()
        => new(
            StateTokenErrorKind.LimitExceeded,
            "The state token expands beyond the maximum state size.");

    static string LanguageName(byte tag) => tag switch
    {
        1 => "Brainfuck",
        2 => "Piet",
        3 => "Funge",
        _ => "a different language",
    };

    static byte[] Compress(byte[] payload, int method)
    {
        using var output = new MemoryStream();
        if (method == 1)
        {
            using var stream = new DeflateStream(
                output, CompressionLevel.Optimal, leaveOpen: true);
            stream.Write(payload);
        }
        else
        {
            // Brotli quality trades token size against issuance time:
            // maximum quality for typical small states, less for the
            // rare huge payload where it would stall the call.
            var quality = payload.Length <= 64 * 1024 ? 11
                : payload.Length <= 512 * 1024 ? 9 : 6;
            using var stream = new BrotliStream(
                output,
                new BrotliCompressionOptions { Quality = quality },
                leaveOpen: true);
            stream.Write(payload);
        }
        return output.ToArray();
    }

    static byte[] Decompress(byte[] compressed, int method)
    {
        using var input = new MemoryStream(compressed);
        using Stream stream = method == 1
            ? new DeflateStream(input, CompressionMode.Decompress)
            : new BrotliStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        try
        {
            int read;
            while ((read = stream.Read(buffer)) > 0)
            {
                if (output.Length + read > MaxPayloadLength)
                    throw PayloadTooLarge();
                output.Write(buffer, 0, read);
            }
        }
        // DeflateStream reports corrupt input as InvalidDataException;
        // BrotliStream uses InvalidOperationException.
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException)
        {
            throw Malformed("The state token payload does not decompress.");
        }
        return output.ToArray();
    }

    // IEEE CRC32, table-driven.
    static readonly uint[] CrcTable = BuildCrcTable();

    static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (var i = 0; i < table.Length; i++)
        {
            var crc = (uint)i;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ crc >> 1 : crc >> 1;
            table[i] = crc;
        }
        return table;
    }

    public static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ crc >> 8;
        return crc ^ 0xFFFFFFFFu;
    }

    // Base58 (Bitcoin alphabet), implemented directly so it stays
    // Native AOT safe. Conversion is divide-and-conquer over
    // BigInteger: the naive digit-by-digit conversion is quadratic
    // with a large constant and would take seconds on the largest
    // tokens, while splitting the number (encode) or the string
    // (decode) in half keeps even a 1,000,000-character token fast.
    // Leading zero bytes map to leading '1' characters.
    const string Alphabet =
        "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz";

    static readonly sbyte[] AlphabetValues = BuildAlphabetValues();
    static readonly ConcurrentDictionary<int, BigInteger> PowersOf58 = new();

    static sbyte[] BuildAlphabetValues()
    {
        var values = new sbyte[128];
        Array.Fill(values, (sbyte)-1);
        for (var i = 0; i < Alphabet.Length; i++)
            values[Alphabet[i]] = (sbyte)i;
        return values;
    }

    static BigInteger PowerOf58(int exponent)
        // The cache is capped: exponents vary with token size, and a
        // long-lived server must not accumulate a large power for
        // every size it has ever seen.
        => PowersOf58.Count > 256
            ? BigInteger.Pow(58, exponent)
            : PowersOf58.GetOrAdd(exponent, static e => BigInteger.Pow(58, e));

    public static string Base58Encode(byte[] data)
    {
        var zeros = 0;
        while (zeros < data.Length && data[zeros] == 0)
            zeros++;
        if (zeros == data.Length)
            return new string('1', zeros);

        var number = new BigInteger(data, isUnsigned: true, isBigEndian: true);
        var digits = (int)(number.GetBitLength() / Math.Log2(58)) + 1;
        while (PowerOf58(digits) <= number)
            digits++;
        while (digits > 1 && PowerOf58(digits - 1) > number)
            digits--;

        var buffer = new char[zeros + digits];
        buffer.AsSpan(0, zeros).Fill('1');
        EncodeFixed(number, digits, buffer, zeros);
        return new string(buffer);
    }

    // Writes exactly `digits` base58 characters for a number below
    // 58^digits, zero-padded with '1' on the left.
    static void EncodeFixed(BigInteger number, int digits, char[] buffer, int offset)
    {
        if (digits <= 10)
        {
            var value = (ulong)number;
            for (var i = digits - 1; i >= 0; i--)
            {
                buffer[offset + i] = Alphabet[(int)(value % 58)];
                value /= 58;
            }
            return;
        }
        var half = digits / 2;
        var high = BigInteger.DivRem(number, PowerOf58(half), out var low);
        EncodeFixed(high, digits - half, buffer, offset);
        EncodeFixed(low, half, buffer, offset + digits - half);
    }

    public static byte[] Base58Decode(
        string token, CancellationToken cancellationToken)
    {
        var zeros = 0;
        while (zeros < token.Length && token[zeros] == '1')
            zeros++;
        for (var i = zeros; i < token.Length; i++)
        {
            var c = token[i];
            if (c >= 128 || AlphabetValues[c] < 0)
                throw Malformed(
                    "The state token contains characters outside the base58 alphabet.");
        }
        if (zeros == token.Length)
            return new byte[zeros];

        var number = DecodeRange(token, zeros, token.Length - zeros, cancellationToken);
        var bytes = number.ToByteArray(isUnsigned: true, isBigEndian: true);
        var result = new byte[zeros + bytes.Length];
        bytes.CopyTo(result, zeros);
        return result;
    }

    static BigInteger DecodeRange(
        string token, int start, int length, CancellationToken cancellationToken)
    {
        if (length <= 10)
        {
            ulong value = 0;
            for (var i = start; i < start + length; i++)
                value = value * 58 + (ulong)AlphabetValues[token[i]];
            return value;
        }
        cancellationToken.ThrowIfCancellationRequested();
        var half = length / 2;
        var high = DecodeRange(token, start, half, cancellationToken);
        var low = DecodeRange(token, start + half, length - half, cancellationToken);
        return high * PowerOf58(length - half) + low;
    }
}

/// <summary>
/// Writes a state-token payload: integers as LEB128 varints
/// (unsigned plain, signed zigzag), strings as a length varint plus
/// UTF-8, arrays as an element-count varint plus the elements.
/// </summary>
sealed class StateTokenPayloadWriter
{
    readonly MemoryStream stream = new();

    /// <summary>Writes an unsigned LEB128 varint.</summary>
    public void WriteUnsigned(ulong value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }
        stream.WriteByte((byte)value);
    }

    /// <summary>Writes a signed integer as a zigzag LEB128 varint.</summary>
    public void WriteSigned(long value)
        => WriteUnsigned((ulong)(value << 1) ^ (ulong)(value >> 63));

    /// <summary>Writes a string as a length varint plus UTF-8 bytes.</summary>
    public void WriteString(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteUnsigned((ulong)bytes.Length);
        stream.Write(bytes);
    }

    /// <summary>Writes raw bytes without a length prefix.</summary>
    public void WriteBytes(ReadOnlySpan<byte> bytes) => stream.Write(bytes);

    /// <summary>The finished payload.</summary>
    public byte[] ToArray() => stream.ToArray();
}

/// <summary>
/// Reads a state-token payload written by
/// <see cref="StateTokenPayloadWriter"/>, rejecting truncated,
/// overlong, or overflowing varints, invalid UTF-8, lengths beyond
/// the remaining payload, and trailing bytes. A token is
/// caller-controlled, so every field is validated before it sizes
/// an allocation.
/// </summary>
sealed class StateTokenPayloadReader(byte[] payload)
{
    static readonly Encoding StrictUtf8 = new UTF8Encoding(
        encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    int position;

    /// <summary>Bytes not yet read.</summary>
    public int Remaining => payload.Length - position;

    /// <summary>Reads an unsigned LEB128 varint in canonical form.</summary>
    public ulong ReadUnsigned()
    {
        ulong result = 0;
        for (var i = 0; ; i++)
        {
            if (position >= payload.Length)
                throw Malformed("The state token payload is truncated.");
            var b = payload[position++];
            if (i == 9 && b > 1)
                throw Malformed("The state token payload contains an overflowing integer.");
            result |= (ulong)(b & 0x7F) << 7 * i;
            if (b < 0x80)
            {
                if (i + 1 != MinimalLength(result))
                    throw Malformed("The state token payload contains an overlong integer.");
                return result;
            }
        }
    }

    static int MinimalLength(ulong value)
    {
        var length = 1;
        while (value >= 0x80)
        {
            value >>= 7;
            length++;
        }
        return length;
    }

    /// <summary>Reads a zigzag LEB128 varint.</summary>
    public long ReadSigned()
    {
        var value = ReadUnsigned();
        return (long)(value >> 1) ^ -(long)(value & 1);
    }

    /// <summary>
    /// Reads a length-prefixed UTF-8 string of at most
    /// <paramref name="maxBytes"/> bytes.
    /// </summary>
    public string ReadString(int maxBytes)
    {
        var length = ReadUnsigned();
        if (length > (ulong)maxBytes)
            throw new StateTokenException(
                StateTokenErrorKind.LimitExceeded,
                "The state token contains a string beyond the maximum length.");
        if (length > (ulong)Remaining)
            throw Malformed("The state token payload is truncated.");
        try
        {
            var value = StrictUtf8.GetString(payload, position, (int)length);
            position += (int)length;
            return value;
        }
        catch (DecoderFallbackException)
        {
            throw Malformed("The state token contains invalid UTF-8.");
        }
    }

    /// <summary>Reads exactly <paramref name="count"/> raw bytes.</summary>
    public byte[] ReadBytes(int count)
    {
        if (count > Remaining)
            throw Malformed("The state token payload is truncated.");
        var bytes = payload[position..(position + count)];
        position += count;
        return bytes;
    }

    /// <summary>Rejects any bytes left over after the payload.</summary>
    public void EnsureFullyConsumed()
    {
        if (Remaining != 0)
            throw Malformed("The state token payload has trailing bytes.");
    }

    static StateTokenException Malformed(string message)
        => new(StateTokenErrorKind.Malformed, message);
}

/// <summary>
/// The decoded Piet state-token payload: the source (embedded) or
/// its hash, the format, the resumable interpreter state, and the
/// cumulative consumed-input count.
/// </summary>
sealed record PietTokenData(
    string? Source,
    bool PietPlusPlus,
    byte[]? SourceHash,
    PietResumeState Resume,
    long InputConsumed);

/// <summary>
/// The Piet state-token payload layout (format version 1):
/// <c>format tag (0 = ascii-piet, 1 = ascii-piet++), source string
/// or 16-byte source hash, x, y, dp, cc, steps, inputConsumed,
/// stack</c>. The hash is the first 16 bytes of SHA-256 over
/// <c>UTF-8(format name) + 0x00 + UTF-8(source)</c>, so it binds
/// both the source text and its format. The standard Piet stack is
/// an element count plus zigzag integers. The Piet++ stack is a
/// graph table preserving stack identity: a node count, then each
/// node as an element count plus elements (tag 0 = zigzag integer,
/// tag 1 = node index), then the current-stack node index and the
/// parent node indices outermost first. Nodes are ordered by first
/// reach from the parents (outermost first) and then the current
/// stack. Restore limits bound the stack depth, node count, total
/// element count, nesting depth, and parent depth; issuance gives
/// up beyond the same limits so an issued token always restores.
/// </summary>
static class PietStateTokenPayload
{
    /// <summary>Maximum Piet++ stack nodes in a token.</summary>
    public const int MaxStackNodes = 1_000_000;

    /// <summary>Maximum total stack elements in a token.</summary>
    public const int MaxStackElements = 4_000_000;

    /// <summary>Maximum Piet++ nesting depth in a token.</summary>
    public const int MaxNestingDepth = 100_000;

    /// <summary>Maximum Piet++ parent-stack depth in a token.</summary>
    public const int MaxParentDepth = 100_000;

    /// <summary>Source hash length in bytes.</summary>
    public const int SourceHashLength = 16;

    /// <summary>
    /// The source hash stored in hash-only tokens: the first
    /// <see cref="SourceHashLength"/> bytes of SHA-256 over
    /// <c>UTF-8(format name) + 0x00 + UTF-8(source)</c>.
    /// </summary>
    public static byte[] ComputeSourceHash(string source, bool pietPlusPlus)
    {
        var format = pietPlusPlus
            ? PietMcpTools.AsciiPietPlusPlusFormat
            : PietMcpTools.AsciiPietFormat;
        var bytes = Encoding.UTF8.GetBytes(format + '\0' + source);
        return SHA256.HashData(bytes)[..SourceHashLength];
    }

    /// <summary>
    /// Encodes a payload, or returns a null payload with the reason
    /// issuance was given up (self-containing or over-limit stack).
    /// </summary>
    public static (byte[]? Payload, string? UnavailableReason) Encode(
        string source,
        bool pietPlusPlus,
        bool includeSource,
        PietResumeState resume,
        long inputConsumed)
    {
        var writer = new StateTokenPayloadWriter();
        writer.WriteUnsigned(pietPlusPlus ? 1UL : 0UL);
        if (includeSource)
            writer.WriteString(source);
        else
            writer.WriteBytes(ComputeSourceHash(source, pietPlusPlus));
        writer.WriteUnsigned((ulong)resume.X);
        writer.WriteUnsigned((ulong)resume.Y);
        writer.WriteUnsigned((ulong)resume.DirectionPointer);
        writer.WriteUnsigned((ulong)resume.CodelChooser);
        writer.WriteUnsigned((ulong)resume.Steps);
        writer.WriteUnsigned((ulong)inputConsumed);

        var unavailable = pietPlusPlus
            ? WriteGraphStack(writer, resume)
            : WriteStandardStack(writer, resume);
        return unavailable is null
            ? (writer.ToArray(), null)
            : (null, unavailable);
    }

    static string? WriteStandardStack(
        StateTokenPayloadWriter writer, PietResumeState resume)
    {
        if (resume.ParentStacks.Count > 0
            || resume.Stack.Values.Any(static value => value.IsStack))
            throw new ArgumentException(
                "A standard Piet state must not hold nested stacks or parent stacks.",
                nameof(resume));
        if (resume.Stack.Values.Count > MaxStackElements)
            return TooLargeReason();
        writer.WriteUnsigned((ulong)resume.Stack.Values.Count);
        foreach (var value in resume.Stack.Values)
            writer.WriteSigned(value.IntValue);
        return null;
    }

    static string? WriteGraphStack(
        StateTokenPayloadWriter writer, PietResumeState resume)
    {
        if (resume.ParentStacks.Count > MaxParentDepth)
            return TooLargeReason();

        // Collect the reachable nodes in first-reach order (parents
        // outermost first, then the current stack), computing each
        // node's nesting depth bottom-up. The explicit stack keeps
        // deep nesting off the call stack; a node re-encountered
        // while still being visited means the stack contains itself.
        var indices = new Dictionary<PietResumeStack, int>();
        var order = new List<PietResumeStack>();
        var depths = new Dictionary<PietResumeStack, int>();
        var visiting = new HashSet<PietResumeStack>();
        long totalElements = 0;
        var pending = new Stack<(PietResumeStack Node, bool Finish)>();
        foreach (var root in resume.ParentStacks.Append(resume.Stack))
        {
            if (indices.ContainsKey(root))
                continue;
            pending.Push((root, false));
            while (pending.Count > 0)
            {
                var (node, finish) = pending.Pop();
                if (finish)
                {
                    visiting.Remove(node);
                    var depth = 1;
                    foreach (var value in node.Values)
                    {
                        if (value.IsStack)
                            depth = Math.Max(depth, depths[value.Stack!] + 1);
                    }
                    if (depth > MaxNestingDepth)
                        return TooLargeReason();
                    depths[node] = depth;
                    continue;
                }
                if (visiting.Contains(node))
                    return SelfContainingReason();
                if (indices.ContainsKey(node))
                    continue;
                if (order.Count >= MaxStackNodes)
                    return TooLargeReason();
                indices[node] = order.Count;
                order.Add(node);
                totalElements += node.Values.Count;
                if (totalElements > MaxStackElements)
                    return TooLargeReason();
                visiting.Add(node);
                pending.Push((node, true));
                for (var i = node.Values.Count - 1; i >= 0; i--)
                {
                    if (node.Values[i].IsStack)
                        pending.Push((node.Values[i].Stack!, false));
                }
            }
        }

        writer.WriteUnsigned((ulong)order.Count);
        foreach (var node in order)
        {
            writer.WriteUnsigned((ulong)node.Values.Count);
            foreach (var value in node.Values)
            {
                if (value.IsStack)
                {
                    writer.WriteUnsigned(1);
                    writer.WriteUnsigned((ulong)indices[value.Stack!]);
                }
                else
                {
                    writer.WriteUnsigned(0);
                    writer.WriteSigned(value.IntValue);
                }
            }
        }
        writer.WriteUnsigned((ulong)indices[resume.Stack]);
        writer.WriteUnsigned((ulong)resume.ParentStacks.Count);
        foreach (var parent in resume.ParentStacks)
            writer.WriteUnsigned((ulong)indices[parent]);
        return null;
    }

    static string SelfContainingReason()
        => "The Piet++ stack contains itself, so no state token can be " +
           "issued for this state. Continue with the re-execution form " +
           "(source plus a larger steps total) instead.";

    static string TooLargeReason()
        => "The interpreter state is too large to issue as a state token. " +
           "Continue with the re-execution form (source plus a larger " +
           "steps total), or retry with includeStateSource set to false " +
           "if the source is large.";

    /// <summary>
    /// Decodes and validates a payload. Throws
    /// <see cref="StateTokenException"/> on any rejection; the
    /// position is additionally checked against the program by the
    /// caller once the source is resolved.
    /// </summary>
    public static PietTokenData Decode(bool includeSource, byte[] payload)
    {
        var reader = new StateTokenPayloadReader(payload);
        var formatTag = reader.ReadUnsigned();
        if (formatTag > 1)
            throw Malformed("The state token contains an unknown format tag.");
        var pietPlusPlus = formatTag == 1;
        var source = includeSource
            ? reader.ReadString(PietMcpTools.MaxSourceLength)
            : null;
        var sourceHash = includeSource
            ? null
            : reader.ReadBytes(SourceHashLength);

        var x = ReadPosition(reader, "x");
        var y = ReadPosition(reader, "y");
        var directionPointer = reader.ReadUnsigned();
        if (directionPointer > 3)
            throw Malformed("The state token contains an out-of-range direction pointer.");
        var codelChooser = reader.ReadUnsigned();
        if (codelChooser > 1)
            throw Malformed("The state token contains an out-of-range codel chooser.");
        var steps = reader.ReadUnsigned();
        if (steps > (ulong)(long.MaxValue - PietMcpTools.MaxStepsCap))
            throw Limit("The state token step count exceeds the maximum.");
        var inputConsumed = reader.ReadUnsigned();
        if (inputConsumed > (ulong)(long.MaxValue - PietMcpTools.MaxInputLength))
            throw Limit("The state token input count exceeds the maximum.");

        var resume = pietPlusPlus
            ? ReadGraphStack(reader, x, y, (int)directionPointer, (int)codelChooser, (long)steps)
            : ReadStandardStack(reader, x, y, (int)directionPointer, (int)codelChooser, (long)steps);
        reader.EnsureFullyConsumed();
        return new PietTokenData(
            source, pietPlusPlus, sourceHash, resume, (long)inputConsumed);
    }

    static int ReadPosition(StateTokenPayloadReader reader, string axis)
    {
        var value = reader.ReadUnsigned();
        if (value > int.MaxValue)
            throw Malformed($"The state token contains an out-of-range {axis} position.");
        return (int)value;
    }

    static PietResumeState ReadStandardStack(
        StateTokenPayloadReader reader,
        int x, int y, int directionPointer, int codelChooser, long steps)
    {
        var count = reader.ReadUnsigned();
        if (count > MaxStackElements)
            throw Limit("The state token stack exceeds the maximum size.");
        if (count > (ulong)reader.Remaining)
            throw Malformed("The state token payload is truncated.");
        var values = new List<PietResumeValue>((int)count);
        for (var i = 0UL; i < count; i++)
            values.Add(new PietResumeValue(ReadStackInt(reader)));
        return new PietResumeState(
            x, y, directionPointer, codelChooser, steps,
            new PietResumeStack(values));
    }

    static PietResumeState ReadGraphStack(
        StateTokenPayloadReader reader,
        int x, int y, int directionPointer, int codelChooser, long steps)
    {
        var nodeCount = reader.ReadUnsigned();
        if (nodeCount > MaxStackNodes)
            throw Limit("The state token stack exceeds the maximum size.");
        if (nodeCount == 0)
            throw Malformed("The state token contains no stack.");
        // Every node takes at least one byte (its element count), so
        // a larger count cannot fit the remaining payload; check
        // before allocating the node table.
        if (nodeCount > (ulong)reader.Remaining)
            throw Malformed("The state token payload is truncated.");
        var nodes = new PietResumeStack[(int)nodeCount];
        for (var i = 0; i < nodes.Length; i++)
            nodes[i] = new PietResumeStack();

        long totalElements = 0;
        foreach (var node in nodes)
        {
            var count = reader.ReadUnsigned();
            totalElements += (long)Math.Min(count, (ulong)long.MaxValue);
            if (totalElements > MaxStackElements)
                throw Limit("The state token stack exceeds the maximum size.");
            // Every element takes at least two bytes (tag plus value),
            // so a larger count cannot fit the remaining payload.
            if (count > (ulong)(reader.Remaining / 2))
                throw Malformed("The state token payload is truncated.");
            for (var i = 0UL; i < count; i++)
            {
                var tag = reader.ReadUnsigned();
                if (tag == 0)
                    node.MutableValues.Add(new PietResumeValue(ReadStackInt(reader)));
                else if (tag == 1)
                    node.MutableValues.Add(
                        new PietResumeValue(nodes[ReadNodeIndex(reader, nodes.Length)]));
                else
                    throw Malformed("The state token contains an unknown stack value tag.");
            }
        }

        var current = nodes[ReadNodeIndex(reader, nodes.Length)];
        var parentCount = reader.ReadUnsigned();
        if (parentCount > MaxParentDepth)
            throw Limit("The state token parent depth exceeds the maximum.");
        if (parentCount > (ulong)reader.Remaining)
            throw Malformed("The state token payload is truncated.");
        var parents = new List<PietResumeStack>((int)parentCount);
        for (var i = 0UL; i < parentCount; i++)
            parents.Add(nodes[ReadNodeIndex(reader, nodes.Length)]);

        ValidateGraph(nodes, current, parents);
        return new PietResumeState(
            x, y, directionPointer, codelChooser, steps, current, parents);
    }

    static int ReadNodeIndex(StateTokenPayloadReader reader, int nodeCount)
    {
        var index = reader.ReadUnsigned();
        if (index >= (ulong)nodeCount)
            throw Malformed("The state token contains an out-of-range stack reference.");
        return (int)index;
    }

    static int ReadStackInt(StateTokenPayloadReader reader)
    {
        var value = reader.ReadSigned();
        if (value is < int.MinValue or > int.MaxValue)
            throw Malformed("The state token contains an out-of-range stack integer.");
        return (int)value;
    }

    // Rejects cyclic graphs (issuance never produces one), nesting
    // beyond the limit, and nodes unreachable from the current and
    // parent stacks.
    static void ValidateGraph(
        PietResumeStack[] nodes,
        PietResumeStack current,
        List<PietResumeStack> parents)
    {
        var depths = new Dictionary<PietResumeStack, int>();
        var visiting = new HashSet<PietResumeStack>();
        var pending = new Stack<(PietResumeStack Node, bool Finish)>();
        foreach (var root in parents.Append(current))
        {
            if (depths.ContainsKey(root))
                continue;
            pending.Push((root, false));
            while (pending.Count > 0)
            {
                var (node, finish) = pending.Pop();
                if (finish)
                {
                    visiting.Remove(node);
                    var depth = 1;
                    foreach (var value in node.Values)
                    {
                        if (value.IsStack)
                            depth = Math.Max(depth, depths[value.Stack!] + 1);
                    }
                    if (depth > MaxNestingDepth)
                        throw Limit("The state token nesting depth exceeds the maximum.");
                    depths[node] = depth;
                    continue;
                }
                if (visiting.Contains(node))
                    throw Malformed("The state token stack contains itself.");
                if (depths.ContainsKey(node))
                    continue;
                visiting.Add(node);
                pending.Push((node, true));
                foreach (var value in node.Values)
                {
                    if (value.IsStack)
                        pending.Push((value.Stack!, false));
                }
            }
        }
        if (depths.Count != nodes.Length)
            throw Malformed("The state token contains unreachable stack nodes.");
    }

    static StateTokenException Malformed(string message)
        => new(StateTokenErrorKind.Malformed, message);

    static StateTokenException Limit(string message)
        => new(StateTokenErrorKind.LimitExceeded, message);
}
