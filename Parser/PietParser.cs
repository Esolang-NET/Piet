using SkiaSharp;
using System.IO.Compression;
#if !NETSTANDARD2_0
using System.Diagnostics.CodeAnalysis;
#endif

namespace Esolang.Piet.Parser;

/// <summary>
/// Parses Piet source images into normalized program data.
/// </summary>
public static class PietParser
{
    /// <summary>
    /// Attempts to load a Piet program from raw bytes with a
    /// specified extension, returning <see langword="false"/>
    /// instead of throwing when the bytes are not a recognizable
    /// Piet source. Supports .txt/.ap/.ascii-piet (ascii-piet),
    /// .appp/.txt2 (ascii-piet++), .ppm, .gif, and common image
    /// formats (PNG, JPEG, etc.).
    /// </summary>
    /// <param name="bytes">The byte array containing the source data.</param>
    /// <param name="ext">The file extension indicating the source format.</param>
    /// <param name="codelSize">The size of each codel in pixels.</param>
    /// <param name="program">The parsed program when successful.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when parsing succeeded.</returns>
    public static bool TryParse(byte[] bytes, string ext, int codelSize,
#if !NETSTANDARD2_0
    [NotNullWhen(true)]
#endif
    out PietProgram program,
    CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ext is ".appp" or ".txt2")
            return AsciiPietPlusPlusParser.TryParse(bytes, codelSize, out program, cancellationToken);
        if (ext is ".txt" or ".ap" or ".ascii-piet")
            return AsciiPietParser.TryParse(bytes, codelSize, out program, cancellationToken);
        if ((ext == ".gif" || GifParser.LooksLikeGif(bytes))
            && TryParseGif(bytes, codelSize, Normalize, out program, cancellationToken))
            return true;
        if (ext == ".ppm" || NetpbmPpmParser.LooksLikeP3(bytes, cancellationToken))
            return TryParsePpm(bytes, codelSize, Normalize, out program, cancellationToken);
        if (AsciiPietParser.LooksLikeAsciiPiet(bytes, cancellationToken)
            && AsciiPietParser.TryParse(bytes, codelSize, out program, cancellationToken))
            return true;
        if (TryParseInternal(bytes, codelSize, out program, cancellationToken))
            return true;
        if (ext == ".png" && TryParseFallbackPng(bytes, codelSize, out program, cancellationToken))
            return true;
        return false;

    }

    /// <summary>
    /// Attempts to load a Piet program from raw bytes with a
    /// specified extension; the <see cref="ReadOnlySpan{T}"/>
    /// counterpart of
    /// <see cref="TryParse(byte[], string, int, out PietProgram, CancellationToken)"/>.
    /// The ascii-piet / ascii-piet++ extensions are parsed from the
    /// span in place. Every other format (GIF, PPM, and the image
    /// formats decoded through SkiaSharp) is first copied to a
    /// <see cref="byte"/> array, because those decoders take arrays
    /// or streams; the copy is the only extra allocation.
    /// </summary>
    /// <param name="bytes">The bytes containing the source data.</param>
    /// <param name="ext">The file extension indicating the source format.</param>
    /// <param name="codelSize">The size of each codel in pixels.</param>
    /// <param name="program">The parsed program when successful.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when parsing succeeded.</returns>
    public static bool TryParse(ReadOnlySpan<byte> bytes, string ext, int codelSize,
#if !NETSTANDARD2_0
    [NotNullWhen(true)]
#endif
    out PietProgram program,
    CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ext is ".appp" or ".txt2")
            return AsciiPietPlusPlusParser.TryParse(bytes, codelSize, out program, cancellationToken);
        if (ext is ".txt" or ".ap" or ".ascii-piet")
            return AsciiPietParser.TryParse(bytes, codelSize, out program, cancellationToken);
        return TryParse(bytes.ToArray(), ext, codelSize, out program, cancellationToken);
    }

    /// <summary>
    /// Loads a Piet program from raw image bytes with a specified extension.
    /// Supports .txt/.ap/.ascii-piet (ascii-piet), .appp/.txt2
    /// (ascii-piet++), .ppm, .gif, and common image formats
    /// (PNG, JPEG, etc.).
    /// </summary>
    /// <param name="bytes">The byte array containing the image data.</param>
    /// <param name="ext">The file extension indicating the image format.</param>
    /// <param name="codelSize">The size of each codel in pixels.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A PietProgram instance representing the parsed image.</returns>
    /// <exception cref="ArgumentException">The extension is not a supported image format.</exception>
    public static PietProgram Parse(byte[] bytes, string ext, int codelSize = 1, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ext is ".appp" or ".txt2")
            return AsciiPietPlusPlusParser.Parse(bytes, codelSize, cancellationToken);
        if (ext is ".txt" or ".ap" or ".ascii-piet")
            return AsciiPietParser.Parse(bytes, codelSize, cancellationToken);
        if ((ext == ".gif" || GifParser.LooksLikeGif(bytes))
            && TryParseGif(bytes, codelSize, Normalize, out var gifProgram, cancellationToken))
            return gifProgram;
        if (ext == ".ppm" || NetpbmPpmParser.LooksLikeP3(bytes, cancellationToken))
            return ParsePpm(bytes, codelSize, Normalize, cancellationToken);
        if (AsciiPietParser.LooksLikeAsciiPiet(bytes, cancellationToken)
            && AsciiPietParser.TryParse(bytes, codelSize, out var program, cancellationToken))
            return program;
        using var image = TryDecodeBitmap(bytes);
        if (image is not null)
            return CreateProgramFromBitmap(image, codelSize, Normalize, cancellationToken);
        if (ext == ".png")
            return ParseWithRawPngFallback(bytes, codelSize, cancellationToken);

        throw new ArgumentException($"not supported image format: {ext}");
    }

    /// <summary>
    /// Loads a Piet program from raw bytes with a specified
    /// extension; the <see cref="ReadOnlySpan{T}"/> counterpart of
    /// <see cref="Parse(byte[], string, int, CancellationToken)"/>.
    /// The ascii-piet / ascii-piet++ extensions are parsed from the
    /// span in place. Every other format (GIF, PPM, and the image
    /// formats decoded through SkiaSharp) is first copied to a
    /// <see cref="byte"/> array, because those decoders take arrays
    /// or streams; the copy is the only extra allocation.
    /// </summary>
    /// <param name="bytes">The bytes containing the image data.</param>
    /// <param name="ext">The file extension indicating the image format.</param>
    /// <param name="codelSize">The size of each codel in pixels.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A PietProgram instance representing the parsed image.</returns>
    /// <exception cref="ArgumentException">The extension is not a supported image format.</exception>
    public static PietProgram Parse(ReadOnlySpan<byte> bytes, string ext, int codelSize = 1, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ext is ".appp" or ".txt2")
            return AsciiPietPlusPlusParser.Parse(bytes, codelSize, cancellationToken);
        if (ext is ".txt" or ".ap" or ".ascii-piet")
            return AsciiPietParser.Parse(bytes, codelSize, cancellationToken);
        return Parse(bytes.ToArray(), ext, codelSize, cancellationToken);
    }

    internal static bool TryParseInternal(byte[] bytes, int codelSize,
#if !NETSTANDARD2_0
    [NotNullWhen(true)]
#endif
    out PietProgram program,
    CancellationToken cancellationToken = default)
    {
        program = default!;
        cancellationToken.ThrowIfCancellationRequested();
        if (bytes.Length <= 0) return false;
        if (codelSize < 1) return false;
        try
        {
            using var image = TryDecodeBitmap(bytes);
            if (image is null)
                return false;
            program = CreateProgramFromBitmap(image, codelSize, Normalize, cancellationToken);
            return true;
        }
        // Cancellation propagates; any other decode failure is a
        // plain "not a Piet image" result.
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// Loads a Piet program from an image file.
    /// Falls back to an internal PNG decoder when strict image decoding fails.
    /// </summary>
    public static PietProgram Parse(string path, int codelSize = 1, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var bytes = ReadAllBytes(path, cancellationToken);
        // 拡張子が .txt の場合は ascii-piet 形式、.ppm の場合は PPM 形式として扱う
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return Parse(bytes, ext, codelSize, cancellationToken);
    }

    /// <summary>
    /// Reads the pixel dimensions of an image (GIF, Netpbm PPM P3,
    /// PNG, JPEG, and the other formats <see cref="Parse(byte[], string, int, CancellationToken)"/>
    /// accepts) from its header, without decoding the pixels, so a
    /// caller can bound the decoded size before parsing. Returns
    /// <see langword="false"/> when the bytes carry no recognizable
    /// image header.
    /// </summary>
    public static bool TryGetImageDimensions(
        byte[] bytes, out int width, out int height)
    {
        if (TryGetImageDimensionsCore(bytes, out width, out height))
            return true;
        width = 0;
        height = 0;
        return false;
    }

    static bool TryGetImageDimensionsCore(
        byte[] bytes, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (bytes is null || bytes.Length == 0)
            return false;
        if (GifParser.LooksLikeGif(bytes))
        {
            if (bytes.Length < 10)
                return false;
            var gifWidth = bytes[6] | bytes[7] << 8;
            var gifHeight = bytes[8] | bytes[9] << 8;
            if (gifWidth <= 0 || gifHeight <= 0)
                return false;
            width = gifWidth;
            height = gifHeight;
            return true;
        }
        if (NetpbmPpmParser.TryReadDimensions(bytes, out width, out height))
            return true;
        using var stream = new SKMemoryStream(bytes);
        using var codec = SKCodec.Create(stream);
        if (codec is not null)
        {
            width = codec.Info.Width;
            height = codec.Info.Height;
            return width > 0 && height > 0;
        }
        // The raw PNG fallback in Parse accepts some PNGs SkiaSharp
        // rejects; read their dimensions from the IHDR chunk.
        if (bytes.Length >= 24
            && bytes[0] == 0x89 && bytes[1] == 0x50
            && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A
            && bytes[6] == 0x1A && bytes[7] == 0x0A
            && ReadInt32BE(bytes, 8) == 13
            && bytes[12] == (byte)'I' && bytes[13] == (byte)'H'
            && bytes[14] == (byte)'D' && bytes[15] == (byte)'R')
        {
            width = ReadInt32BE(bytes, 16);
            height = ReadInt32BE(bytes, 20);
            return width > 0 && height > 0;
        }
        return false;
    }

    /// <summary>
    /// Reads the pixel dimensions of an image from its header,
    /// without decoding the pixels; the <see cref="ReadOnlySpan{T}"/>
    /// counterpart of
    /// <see cref="TryGetImageDimensions(byte[], out int, out int)"/>.
    /// GIF and PNG (IHDR) headers are read from the span in place.
    /// Other formats (Netpbm PPM P3 and the SkiaSharp-decoded image
    /// formats) are first copied to a <see cref="byte"/> array,
    /// because those readers take arrays or streams.
    /// </summary>
    /// <param name="bytes">The bytes containing the image data.</param>
    /// <param name="width">The image width in pixels when successful.</param>
    /// <param name="height">The image height in pixels when successful.</param>
    /// <returns><see langword="true"/> when a recognizable image header was found.</returns>
    public static bool TryGetImageDimensions(
        ReadOnlySpan<byte> bytes, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (bytes.Length == 0)
            return false;
        if (bytes.Length >= 6
            && bytes[0] == (byte)'G' && bytes[1] == (byte)'I'
            && bytes[2] == (byte)'F' && bytes[3] == (byte)'8'
            && (bytes[4] == (byte)'7' || bytes[4] == (byte)'9')
            && bytes[5] == (byte)'a')
        {
            if (bytes.Length < 10)
                return false;
            var gifWidth = bytes[6] | bytes[7] << 8;
            var gifHeight = bytes[8] | bytes[9] << 8;
            if (gifWidth <= 0 || gifHeight <= 0)
                return false;
            width = gifWidth;
            height = gifHeight;
            return true;
        }
        if (bytes.Length >= 24
            && bytes[0] == 0x89 && bytes[1] == 0x50
            && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A
            && bytes[6] == 0x1A && bytes[7] == 0x0A
            && ReadInt32BE(bytes, 8) == 13
            && bytes[12] == (byte)'I' && bytes[13] == (byte)'H'
            && bytes[14] == (byte)'D' && bytes[15] == (byte)'R')
        {
            var pngWidth = ReadInt32BE(bytes, 16);
            var pngHeight = ReadInt32BE(bytes, 20);
            if (pngWidth <= 0 || pngHeight <= 0)
                return false;
            width = pngWidth;
            height = pngHeight;
            return true;
        }
        return TryGetImageDimensions(bytes.ToArray(), out width, out height);
    }

    static byte[] ReadAllBytes(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ReadAllBytes(stream, path, cancellationToken);
    }

    // Stream overload so the short-read and too-large guards can be
    // tested without a multi-gigabyte file or a racing truncation.
    internal static byte[] ReadAllBytes(Stream stream, string path, CancellationToken cancellationToken = default)
    {
        if (stream.Length > int.MaxValue)
            throw new IOException($"File is too large: {path}");
        var bytes = new byte[(int)stream.Length];
        var offset = 0;
        while (offset < bytes.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = stream.Read(bytes, offset, bytes.Length - offset);
            if (read <= 0)
                break;
            offset += read;
        }
        if (offset < bytes.Length)
            Array.Resize(ref bytes, offset);
        return bytes;
    }

    static bool TryParseFallbackPng(byte[] pngBytes, int codelSize,
#if !NETSTANDARD2_0
    [NotNullWhen(true)]
#endif
    out PietProgram program,
    CancellationToken cancellationToken = default)
    {
        program = default!;
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryDecodePng(pngBytes: pngBytes, out var width, out var height, out var codels, cancellationToken))
            return false;

        program = InternalParseWithRawPngFallback(codels, width, height, codelSize, cancellationToken);
        return true;
    }

    static PietProgram ParseWithRawPngFallback(byte[] pngBytes, int codelSize = 1, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryDecodePng(pngBytes, out var width, out var height, out var codels, cancellationToken))
            throw new InvalidImageContentException("Failed to parse Piet PNG image.");

        return InternalParseWithRawPngFallback(codels, width, height, codelSize, cancellationToken);
    }
    static PietProgram InternalParseWithRawPngFallback(byte[] codels, int width, int height, int codelSize, CancellationToken cancellationToken = default)
    {
        var codelWidth = width / codelSize;
        var codelHeight = height / codelSize;
        var colors = new PietColor[codelWidth * codelHeight];
        for (var y = 0; y < codelHeight; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < codelWidth; x++)
            {
                colors[y * codelWidth + x] = (PietColor)codels[y * codelSize * width + x * codelSize];
            }
        }
        return new PietProgram(codelWidth, codelHeight, colors);
    }

    static bool TryDecodePng(byte[] pngBytes, out int width, out int height,
#if !NETSTANDARD2_0
    [NotNullWhen(true)]
#endif
    out byte[] bytes,
    CancellationToken cancellationToken = default)
    {
        width = 0;
        height = 0;
        bytes = default!;

        if (pngBytes.Length < 8)
            return false;

        if (pngBytes[0] != 0x89 || pngBytes[1] != 0x50 || pngBytes[2] != 0x4E ||
            pngBytes[3] != 0x47 || pngBytes[4] != 0x0D || pngBytes[5] != 0x0A ||
            pngBytes[6] != 0x1A || pngBytes[7] != 0x0A)
            return false;

        var pos = 8;
        var colorType = 2;
        var idatData = new List<byte>();

        while (pos + 8 <= pngBytes.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunkLength = ReadInt32BE(pngBytes, pos);
            pos += 4;

            var t0 = pngBytes[pos];
            var t1 = pngBytes[pos + 1];
            var t2 = pngBytes[pos + 2];
            var t3 = pngBytes[pos + 3];
            pos += 4;

            var isIHDR = t0 == 73 && t1 == 72 && t2 == 68 && t3 == 82;
            var isIDAT = t0 == 73 && t1 == 68 && t2 == 65 && t3 == 84;
            var isIEND = t0 == 73 && t1 == 69 && t2 == 78 && t3 == 68;

            if (isIHDR && chunkLength >= 13)
            {
                if (pos + 13 > pngBytes.Length)
                    return false;

                width = ReadInt32BE(pngBytes, pos);
                height = ReadInt32BE(pngBytes, pos + 4);
                colorType = pngBytes[pos + 9];
            }
            else if (isIDAT)
            {
                if (pos + chunkLength > pngBytes.Length)
                    return false;

                for (var i = 0; i < chunkLength; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    idatData.Add(pngBytes[pos + i]);
                }
            }
            else if (isIEND)
            {
                break;
            }

            pos += chunkLength + 4;
        }

        if (width <= 0 || height <= 0)
            return false;

        int bytesPerPixel;
        if (colorType == 2)
            bytesPerPixel = 3;
        else if (colorType == 6)
            bytesPerPixel = 4;
        else
            return false;

        if (idatData.Count < 3)
            return false;

        byte[] decompressed;
        try
        {
            var compressed = idatData.ToArray();
            using var ms = new MemoryStream(compressed, 2, compressed.Length - 2);
            using var ds = new DeflateStream(ms, CompressionMode.Decompress);
            using var outMs = new MemoryStream();
            ds.CopyTo(outMs);
            decompressed = outMs.ToArray();
        }
        catch
        {
            return false;
        }

        var stride = width * bytesPerPixel;
        var result = new byte[width * height];
        var prevRow = new byte[stride];
        var dataPos = 0;

        for (var y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (dataPos >= decompressed.Length)
                return false;

            var filterType = decompressed[dataPos++];
            if (dataPos + stride > decompressed.Length)
                return false;

            var row = new byte[stride];
            Array.Copy(decompressed, dataPos, row, 0, stride);
            dataPos += stride;

            ApplyPngFilter(filterType, row, prevRow, bytesPerPixel);

            for (var x = 0; x < width; x++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var pp = x * bytesPerPixel;
                var colorIdx = MapToPietColor(row[pp], row[pp + 1], row[pp + 2]);
                if (colorIdx < 0)
                    return false;

                result[y * width + x] = (byte)colorIdx;
            }

            Array.Copy(row, prevRow, stride);
        }

        bytes = result;
        return true;
    }

    internal static byte[]? DecodePng(byte[] pngBytes, out int width, out int height, CancellationToken cancellationToken = default)
    {
        if (TryDecodePng(pngBytes, out width, out height, out var bytes, cancellationToken))
            return bytes;
        return null;
    }

    static int ReadInt32BE(ReadOnlySpan<byte> data, int pos) =>
        data[pos] << 24 | data[pos + 1] << 16 | data[pos + 2] << 8 | data[pos + 3];

    static int ReadInt32BE(byte[] data, int pos) =>
        (data[pos] << 24) | (data[pos + 1] << 16) | (data[pos + 2] << 8) | data[pos + 3];

    internal static void ApplyPngFilter(int filterType, byte[] row, byte[] prevRow, int bpp)
    {
        switch (filterType)
        {
            case 1:
                for (var i = bpp; i < row.Length; i++)
                    row[i] = (byte)(row[i] + row[i - bpp]);
                break;
            case 2:
                for (var i = 0; i < row.Length; i++)
                    row[i] = (byte)(row[i] + prevRow[i]);
                break;
            case 3:
                for (var i = 0; i < row.Length; i++)
                {
                    var a = i >= bpp ? row[i - bpp] : 0;
                    row[i] = (byte)(row[i] + (byte)((a + prevRow[i]) >> 1));
                }
                break;
            case 4:
                for (var i = 0; i < row.Length; i++)
                {
                    var a = i >= bpp ? row[i - bpp] : 0;
                    var b = prevRow[i];
                    var c = i >= bpp ? prevRow[i - bpp] : 0;
                    row[i] = (byte)(row[i] + PaethPredictor(a, b, c));
                }
                break;
        }
    }

    static int PaethPredictor(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = p > a ? p - a : a - p;
        var pb = p > b ? p - b : b - p;
        var pc = p > c ? p - c : c - p;
        if (pa <= pb && pa <= pc)
            return a;
        if (pb <= pc)
            return b;
        return c;
    }

    /// <summary>
    /// Parses a Piet program from raw image bytes, selecting the parser based on the specified language variant.
    /// </summary>
    public static bool TryParse(byte[] bytes, string ext, int codelSize, LanguageType language,
#if !NETSTANDARD2_0
    [NotNullWhen(true)]
#endif
    out PietProgram program,
    CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (language == LanguageType.PietPlusPlus)
        {
            if (ext is ".txt2" or ".appp")
                return AsciiPietPlusPlusParser.TryParse(bytes, codelSize, out program, cancellationToken);
            if (AsciiPietPlusPlusParser.LooksLikeAsciiPietPlusPlus(bytes, cancellationToken)
                && AsciiPietPlusPlusParser.TryParse(bytes, codelSize, out program, cancellationToken))
                return true;
            if ((ext == ".gif" || GifParser.LooksLikeGif(bytes))
                && TryParseGif(bytes, codelSize, NormalizePietPlusPlus, out program, cancellationToken))
                return true;
            if (ext == ".ppm" || NetpbmPpmParser.LooksLikeP3(bytes, cancellationToken))
                return TryParsePpm(bytes, codelSize, NormalizePietPlusPlus, out program, cancellationToken);
            return TryParseInternalPietPlusPlus(bytes, codelSize, out program, cancellationToken);
        }
        return TryParse(bytes, ext, codelSize, out program, cancellationToken);
    }

    /// <summary>
    /// Parses a Piet program from raw bytes, selecting the parser
    /// based on the specified language variant; the
    /// <see cref="ReadOnlySpan{T}"/> counterpart of
    /// <see cref="TryParse(byte[], string, int, LanguageType, out PietProgram, CancellationToken)"/>.
    /// The ascii-piet / ascii-piet++ extensions are parsed from the
    /// span in place; every other format is first copied to a
    /// <see cref="byte"/> array for the array/stream-based decoders.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> bytes, string ext, int codelSize, LanguageType language,
#if !NETSTANDARD2_0
    [NotNullWhen(true)]
#endif
    out PietProgram program,
    CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (language == LanguageType.PietPlusPlus
            && ext is ".txt2" or ".appp")
            return AsciiPietPlusPlusParser.TryParse(bytes, codelSize, out program, cancellationToken);
        if (language != LanguageType.PietPlusPlus
            && ext is ".txt" or ".ap" or ".ascii-piet")
            return AsciiPietParser.TryParse(bytes, codelSize, out program, cancellationToken);
        return TryParse(bytes.ToArray(), ext, codelSize, language, out program, cancellationToken);
    }

    internal static bool TryParseInternalPietPlusPlus(byte[] bytes, int codelSize,
#if !NETSTANDARD2_0
    [NotNullWhen(true)]
#endif
    out PietProgram program,
    CancellationToken cancellationToken = default)
    {
        program = default!;
        cancellationToken.ThrowIfCancellationRequested();
        if (bytes.Length <= 0 || codelSize < 1) return false;
        try
        {
            using var image = TryDecodeBitmap(bytes);
            if (image is null)
                return false;
            program = CreateProgramFromBitmap(image, codelSize, NormalizePietPlusPlus, cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return false; }
    }

    /// <summary>
    /// Maps an RGB triplet to a Piet++ color index (0–63). Returns -1 for invalid Piet++ colors.
    /// </summary>
    public static int MapToPietPlusPlusColor(byte r, byte g, byte b)
        => PietPlusPlusColorMapper.MapToPietPlusPlusColor(r, g, b);

    /// <summary>
    /// Converts an RGB value to a PietColor index. Returns -1 for unsupported colors.
    /// </summary>
    public static int MapToPietColor(byte r, byte g, byte b)
    {
        if (r == 0x00 && g == 0x00 && b == 0x00) return 0;
        if (r == 0xFF && g == 0xFF && b == 0xFF) return 1;
        if (r == 0xFF && g == 0xC0 && b == 0xC0) return 2;
        if (r == 0xFF && g == 0x00 && b == 0x00) return 3;
        if (r == 0xC0 && g == 0x00 && b == 0x00) return 4;
        if (r == 0xFF && g == 0xFF && b == 0xC0) return 5;
        if (r == 0xFF && g == 0xFF && b == 0x00) return 6;
        if (r == 0xC0 && g == 0xC0 && b == 0x00) return 7;
        if (r == 0xC0 && g == 0xFF && b == 0xC0) return 8;
        if (r == 0x00 && g == 0xFF && b == 0x00) return 9;
        if (r == 0x00 && g == 0xC0 && b == 0x00) return 10;
        if (r == 0xC0 && g == 0xFF && b == 0xFF) return 11;
        if (r == 0x00 && g == 0xFF && b == 0xFF) return 12;
        if (r == 0x00 && g == 0xC0 && b == 0xC0) return 13;
        if (r == 0xC0 && g == 0xC0 && b == 0xFF) return 14;
        if (r == 0x00 && g == 0x00 && b == 0xFF) return 15;
        if (r == 0x00 && g == 0x00 && b == 0xC0) return 16;
        if (r == 0xFF && g == 0xC0 && b == 0xFF) return 17;
        if (r == 0xFF && g == 0x00 && b == 0xFF) return 18;
        if (r == 0xC0 && g == 0x00 && b == 0xC0) return 19;
        return -1;
    }

    static PietProgram ParsePpm(byte[] bytes, int codelSize, Func<byte, byte, byte, PietColor> normalizeColor, CancellationToken cancellationToken = default)
    {
        var rgbPixels = NetpbmPpmParser.ParseP3(bytes, out var width, out var height, cancellationToken);
        return CreateProgramFromRgbPixels(rgbPixels, width, height, codelSize, normalizeColor, cancellationToken);
    }

    static bool TryParsePpm(byte[] bytes, int codelSize, Func<byte, byte, byte, PietColor> normalizeColor,
#if !NETSTANDARD2_0
    [NotNullWhen(true)]
#endif
    out PietProgram program,
    CancellationToken cancellationToken = default)
    {
        program = default!;
        if (codelSize < 1)
            return false;
        if (!NetpbmPpmParser.TryParseP3(bytes, out var width, out var height, out var rgbPixels, cancellationToken))
            return false;
        try
        {
            program = CreateProgramFromRgbPixels(rgbPixels, width, height, codelSize, normalizeColor, cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    static bool TryParseGif(byte[] bytes, int codelSize, Func<byte, byte, byte, PietColor> normalizeColor,
#if !NETSTANDARD2_0
    [NotNullWhen(true)]
#endif
    out PietProgram program,
    CancellationToken cancellationToken = default)
    {
        program = default!;
        if (codelSize < 1)
            return false;
        if (!GifParser.TryDecodeFirstImage(bytes, out var width, out var height, out var rgbPixels, cancellationToken))
            return false;
        try
        {
            program = CreateProgramFromRgbPixels(rgbPixels, width, height, codelSize, normalizeColor, cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    static SKBitmap? TryDecodeBitmap(byte[] bytes)
    {
        using var stream = new SKMemoryStream(bytes);
        using var codec = SKCodec.Create(stream);
        if (codec is null)
            return null;
        return SKBitmap.Decode(codec);
    }

    static PietProgram CreateProgramFromBitmap(SKBitmap image, int codelSize, Func<byte, byte, byte, PietColor> normalizeColor, CancellationToken cancellationToken = default)
    {
        var codelWidth = image.Width / codelSize;
        var codelHeight = image.Height / codelSize;
        var colors = new PietColor[codelWidth * codelHeight];
        for (var y = 0; y < codelHeight; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < codelWidth; x++)
            {
                var pixel = image.GetPixel(x * codelSize, y * codelSize);
                colors[y * codelWidth + x] = normalizeColor(pixel.Red, pixel.Green, pixel.Blue);
            }
        }
        return new PietProgram(codelWidth, codelHeight, colors);
    }

    static PietProgram CreateProgramFromRgbPixels(byte[] rgbPixels, int width, int height, int codelSize, Func<byte, byte, byte, PietColor> normalizeColor, CancellationToken cancellationToken = default)
    {
        var codelWidth = width / codelSize;
        var codelHeight = height / codelSize;
        var colors = new PietColor[codelWidth * codelHeight];
        for (var y = 0; y < codelHeight; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < codelWidth; x++)
            {
                var pixelOffset = (y * codelSize * width + x * codelSize) * 3;
                colors[y * codelWidth + x] = normalizeColor(
                    rgbPixels[pixelOffset],
                    rgbPixels[pixelOffset + 1],
                    rgbPixels[pixelOffset + 2]);
            }
        }
        return new PietProgram(codelWidth, codelHeight, colors);
    }

    static PietColor NormalizePietPlusPlus(byte r, byte g, byte b)
    {
        var color = MapToPietPlusPlusColor(r, g, b);
        if (color < 0)
            throw new InvalidOperationException($"Unsupported Piet++ color: #{r:X2}{g:X2}{b:X2}");
        return (PietColor)color;
    }

    internal static PietColor Normalize(SKColor color) => Normalize(color.Red, color.Green, color.Blue);

    internal static PietColor Normalize(byte r, byte g, byte b)
    {
        var color = MapToPietColor(r, g, b);
        if (color < 0)
            throw new InvalidOperationException($"Unsupported Piet color: #{r:X2}{g:X2}{b:X2}");
        return (PietColor)color;
    }
}
