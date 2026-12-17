using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Text;

namespace Esolang.Piet.Processor;

/// <summary>
/// The state-token envelope shared by the Esolang-NET language
/// implementations (MCP servers and CLIs):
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
/// Funge = 3); only the payload differs per language. The public
/// entry point is <see cref="PietStateToken"/>.
/// </summary>
static class StateTokenEnvelope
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
    public static string? Encode(
        byte languageTag, bool includeSource, byte[] payload,
        CancellationToken cancellationToken = default)
    {
        // Never issue a token Decode would reject for expanding
        // beyond the payload cap, however well it compresses.
        if (payload.Length > MaxPayloadLength)
            return null;
        cancellationToken.ThrowIfCancellationRequested();
        var method = 0;
        var compressed = payload;
        var deflated = Compress(payload, method: 1, cancellationToken);
        if (deflated.Length < compressed.Length)
        {
            method = 1;
            compressed = deflated;
        }
        cancellationToken.ThrowIfCancellationRequested();
        var brotlied = Compress(payload, method: 2, cancellationToken);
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
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(^4), crc);
        cancellationToken.ThrowIfCancellationRequested();
        return Base58Encode(data, cancellationToken);
    }

    /// <summary>
    /// Decodes and validates a state token for the expected language,
    /// returning whether the payload embeds the source and the
    /// expanded payload. Throws <see cref="PietStateTokenException"/>
    /// with a caller-safe message on any rejection, and
    /// <see cref="OperationCanceledException"/> when
    /// <paramref name="cancellationToken"/> fires during the base58
    /// conversion of a long token.
    /// </summary>
    public static (bool IncludeSource, byte[] Payload) Decode(
        string token, byte expectedLanguageTag, CancellationToken cancellationToken)
    {
        if (token.Length > MaxTokenLength)
            throw new PietStateTokenException(
                PietStateTokenErrorKind.LimitExceeded,
                $"The state token exceeds the maximum length of {MaxTokenLength} characters.");
        if (token.Length == 0)
            throw Malformed("The state token is empty.");

        var data = Base58Decode(token, cancellationToken);
        if (data.Length < HeaderLength + CrcLength)
            throw Malformed("The state token is too short to be a state token.");
        if (data[0] != (byte)'E' || data[1] != (byte)'S')
            throw Malformed("The state token is not a state token (bad magic).");
        // Checksum before interpreting the header, so a corrupted
        // version/language/flags byte reports as corruption rather
        // than as a version or language mismatch.
        var storedCrc = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(^4));
        if (storedCrc != Crc32(data.AsSpan(0, data.Length - CrcLength)))
            throw Malformed("The state token is corrupted (checksum mismatch).");
        if (data[2] != FormatVersion)
            throw new PietStateTokenException(
                PietStateTokenErrorKind.VersionMismatch,
                "The state token uses an unsupported format version.");
        if (data[3] != expectedLanguageTag)
            throw new PietStateTokenException(
                PietStateTokenErrorKind.LanguageMismatch,
                $"The state token is for {LanguageName(data[3])}, not {LanguageName(expectedLanguageTag)}.");
        var flags = data[4];
        if ((flags & ~0b111) != 0)
            throw Malformed("The state token has unknown flag bits set.");
        var method = flags & 0b11;
        if (method == 3)
            throw Malformed("The state token uses an unknown compression method.");

        var compressed = data[HeaderLength..^CrcLength];
        var payload = method == 0
            ? compressed.Length <= MaxPayloadLength
                ? compressed
                : throw PayloadTooLarge()
            : Decompress(compressed, method, cancellationToken);
        return ((flags & 0b100) != 0, payload);
    }

    static PietStateTokenException Malformed(string message)
        => new(PietStateTokenErrorKind.Malformed, message);

    static PietStateTokenException PayloadTooLarge()
        => new(
            PietStateTokenErrorKind.LimitExceeded,
            "The state token expands beyond the maximum state size.");

    static string LanguageName(byte tag) => tag switch
    {
        1 => "Brainfuck",
        2 => "Piet",
        3 => "Funge",
        _ => "a different language",
    };

    static byte[] Compress(
        byte[] payload, int method, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        using Stream stream = method == 1
            ? new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true)
            : new BrotliStream(
                output,
                new BrotliCompressionOptions
                {
                    // Brotli quality trades token size against
                    // issuance time: maximum quality for typical
                    // small states, less for the rare huge payload
                    // where it would stall the call.
                    Quality = payload.Length <= 64 * 1024 ? 11
                        : payload.Length <= 512 * 1024 ? 9 : 6,
                },
                leaveOpen: true);
        for (var offset = 0; offset < payload.Length; offset += 65536)
        {
            cancellationToken.ThrowIfCancellationRequested();
            stream.Write(payload.AsSpan(
                offset, Math.Min(65536, payload.Length - offset)));
        }
        stream.Dispose();
        return output.ToArray();
    }

    static byte[] Decompress(
        byte[] compressed, int method, CancellationToken cancellationToken)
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
                cancellationToken.ThrowIfCancellationRequested();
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
    // tokens. Splits are at chunk sizes 10 * 2^k digits, so the only
    // powers needed are the fixed 58^(10 * 2^k) sequence (computed
    // by squaring, under a megabyte in total): a caller-controlled
    // token length cannot pin unbounded memory in a cache keyed by
    // arbitrary exponents. Leading zero bytes map to leading '1'
    // characters.
    const string Alphabet =
        "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz";

    static readonly sbyte[] AlphabetValues = BuildAlphabetValues();

    // 58^(10 * 2^k) for k = 0..17, filled lazily under a lock;
    // 10 * 2^17 digits exceeds any token this format accepts.
    static readonly BigInteger?[] ChunkPowers = new BigInteger?[18];
    static readonly Lock ChunkPowersLock = new();

    static sbyte[] BuildAlphabetValues()
    {
        var values = new sbyte[128];
        Array.Fill(values, (sbyte)-1);
        for (var i = 0; i < Alphabet.Length; i++)
            values[Alphabet[i]] = (sbyte)i;
        return values;
    }

    // The chunk size for splitting a conversion of the given digit
    // count: the largest 10 * 2^k below it.
    static int ChunkDigits(int digits)
    {
        var chunk = 10;
        while (chunk * 2 < digits)
            chunk *= 2;
        return chunk;
    }

    static BigInteger ChunkPower(int chunkDigits)
    {
        var index = 0;
        for (var size = 10; size < chunkDigits; size *= 2)
            index++;
        lock (ChunkPowersLock)
            return ChunkPowerLocked(index);
    }

    static BigInteger ChunkPowerLocked(int index)
    {
        if (ChunkPowers[index] is { } cached)
            return cached;
        var power = index == 0
            ? BigInteger.Pow(58, 10)
            : ChunkPowerLocked(index - 1) * ChunkPowerLocked(index - 1);
        ChunkPowers[index] = power;
        return power;
    }

    public static string Base58Encode(
        byte[] data, CancellationToken cancellationToken = default)
    {
        var zeros = 0;
        while (zeros < data.Length && data[zeros] == 0)
            zeros++;
        if (zeros == data.Length)
            return new string('1', zeros);

        var number = new BigInteger(data, isUnsigned: true, isBigEndian: true);
        // The bit-length estimate is the exact digit count or one
        // over (58^digits always exceeds the number), never under.
        var digits = (int)(number.GetBitLength() / Math.Log2(58)) + 1;
        while (digits > 1 && PowerOf58(digits - 1) > number)
            digits--;

        var buffer = new char[zeros + digits];
        buffer.AsSpan(0, zeros).Fill('1');
        EncodeFixed(number, digits, buffer, zeros, cancellationToken);
        return new string(buffer);
    }

    // 58^digits for the digit-count adjustment above, composed from
    // chunk powers and a small remainder power.
    static BigInteger PowerOf58(int digits)
    {
        var result = BigInteger.One;
        var remaining = digits;
        while (remaining >= 10)
        {
            var chunk = ChunkDigits(remaining + 1);
            result *= ChunkPower(chunk);
            remaining -= chunk;
        }
        return result * BigInteger.Pow(58, remaining);
    }

    // Writes exactly `digits` base58 characters for a number below
    // 58^digits, zero-padded with '1' on the left.
    static void EncodeFixed(
        BigInteger number, int digits, char[] buffer, int offset,
        CancellationToken cancellationToken)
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
        cancellationToken.ThrowIfCancellationRequested();
        var low = ChunkDigits(digits);
        var high = BigInteger.DivRem(number, ChunkPower(low), out var remainder);
        EncodeFixed(high, digits - low, buffer, offset, cancellationToken);
        EncodeFixed(
            remainder, low, buffer, offset + digits - low, cancellationToken);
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
        var low = ChunkDigits(length);
        var high = DecodeRange(token, start, length - low, cancellationToken);
        var remainder = DecodeRange(
            token, start + length - low, low, cancellationToken);
        return high * ChunkPower(low) + remainder;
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
            throw new PietStateTokenException(
                PietStateTokenErrorKind.LimitExceeded,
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

    static PietStateTokenException Malformed(string message)
        => new(PietStateTokenErrorKind.Malformed, message);
}
