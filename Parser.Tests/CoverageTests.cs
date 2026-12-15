using SkiaSharp;
using System.Text;
using TUnit.Assertions.Enums;

namespace Esolang.Piet.Parser.Tests;

// Coverage for the parser error paths and the Piet++ color mapping:
// malformed GIF/PPM/PNG inputs, formatter guards, and the language
// variant dispatch in PietParser.
public sealed class ParserCoverageTests
{
    [Test]
    public void AsciiPietFormatter_Guards()
    {
        Assert.Throws<ArgumentNullException>(() => AsciiPietFormatter.Format(null!));
        Assert.Throws<ArgumentException>(() =>
            AsciiPietFormatter.Format(new PietProgram(2, 2, [PietColor.Red])));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AsciiPietFormatter.Format(new PietProgram(1, 1, [(PietColor)63])));
    }

    [Test]
    public async Task AsciiPietFormatter_EmptyProgram_ReturnsEmpty()
    {
        await Assert.That(AsciiPietFormatter.Format(new PietProgram(0, 1, [])))
            .IsEqualTo(string.Empty);
        await Assert.That(AsciiPietFormatter.Format(new PietProgram(1, 0, [])))
            .IsEqualTo(string.Empty);
    }

    [Test]
    public void AsciiPietPlusPlusFormatter_Guards()
    {
        Assert.Throws<ArgumentException>(() =>
            AsciiPietPlusPlusFormatter.Format(new PietProgram(2, 2, [(PietColor)1])));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AsciiPietPlusPlusFormatter.Format(new PietProgram(1, 1, [(PietColor)64])));
    }

    [Test]
    public void AsciiPietPlusPlusParser_OnlyEolMarkers_Throws()
        => Assert.Throws<InvalidDataException>(() =>
            AsciiPietPlusPlusParser.Parse(Encoding.ASCII.GetBytes("|||")));

    [Test]
    public async Task InvalidImageContentException_Constructors()
    {
        var plain = new InvalidImageContentException();
        await Assert.That(plain.Message).IsNotNull();

        var inner = new InvalidOperationException("inner");
        var withInner = new InvalidImageContentException("outer", inner);
        await Assert.That(withInner.Message).IsEqualTo("outer");
        await Assert.That(withInner.InnerException).IsSameReferenceAs(inner);
    }

    [Test]
    public async Task PietPlusPlusColorMapper_MapsAllChannels()
    {
        // Each channel value 0x00/0x55/0xAA/0xFF maps to 0/1/2/3.
        await Assert.That(PietPlusPlusColorMapper.MapToPietPlusPlusColor(0x00, 0x00, 0x00)).IsEqualTo(0);
        await Assert.That(PietPlusPlusColorMapper.MapToPietPlusPlusColor(0x55, 0xAA, 0xFF)).IsEqualTo(1 * 16 + 2 * 4 + 3);
        await Assert.That(PietPlusPlusColorMapper.MapToPietPlusPlusColor(0xFF, 0xFF, 0xFF)).IsEqualTo(63);
        await Assert.That(PietPlusPlusColorMapper.MapToPietPlusPlusColor(0x12, 0x00, 0x00)).IsEqualTo(-1);
        await Assert.That(PietPlusPlusColorMapper.MapToPietPlusPlusColor(0x00, 0x12, 0x00)).IsEqualTo(-1);
        await Assert.That(PietPlusPlusColorMapper.MapToPietPlusPlusColor(0x00, 0x00, 0x12)).IsEqualTo(-1);

        await Assert.That(PietParser.MapToPietPlusPlusColor(0xAA, 0x55, 0x00)).IsEqualTo(2 * 16 + 1 * 4);

        for (var color = 0; color < 64; color++)
        {
            var (r, g, b) = PietPlusPlusColorMapper.PietPlusPlusColorToRgb(color);
            await Assert.That(PietPlusPlusColorMapper.MapToPietPlusPlusColor(r, g, b))
                .IsEqualTo(color);
        }
    }

    [Test]
    public async Task Normalize_SkColorOverload()
        => await Assert.That(PietParser.Normalize(new SKColor(0xFF, 0x00, 0x00)))
            .IsEqualTo(PietColor.Red);

    // ---- Netpbm PPM ----

    static bool TryParseP3(string text, out byte[] rgb)
        => NetpbmPpmParser.TryParseP3(Encoding.ASCII.GetBytes(text), out _, out _, out rgb);

    [Test]
    public async Task NetpbmPpm_InvalidInputs_ReturnFalse()
    {
        await Assert.That(TryParseP3("", out _)).IsFalse();
        await Assert.That(TryParseP3("P6 1 1 255 0 0 0", out _)).IsFalse();
        await Assert.That(TryParseP3("P3 0 1 255 0 0 0", out _)).IsFalse();
        await Assert.That(TryParseP3("P3 1 0 255 0 0 0", out _)).IsFalse();
        await Assert.That(TryParseP3("P3 1 1 0 0 0 0", out _)).IsFalse();
        // Dimension overflow in the checked pixel/component count.
        await Assert.That(TryParseP3("P3 100000 100000 255", out _)).IsFalse();
        // Token count does not match the declared dimensions.
        await Assert.That(TryParseP3("P3 1 1 255 0 0", out _)).IsFalse();
        // Unparsable and out-of-range components.
        await Assert.That(TryParseP3("P3 1 1 255 x 0 0", out _)).IsFalse();
        await Assert.That(TryParseP3("P3 1 1 255 256 0 0", out _)).IsFalse();
    }

    [Test]
    public void NetpbmPpm_ParseP3_Invalid_Throws()
        => Assert.Throws<InvalidDataException>(() =>
            NetpbmPpmParser.ParseP3(Encoding.ASCII.GetBytes("not a ppm"), out _, out _));

    [Test]
    public async Task NetpbmPpm_ScalesComponentsAndSkipsComments()
    {
        // maxColorValue 15 scales 15 -> 255 and 0 -> 0; the comment runs
        // to the end of its line.
        var ok = TryParseP3("P3 # a comment\n1 1 15 15 0 7", out var rgb);
        await Assert.That(ok).IsTrue();
        await Assert.That(rgb).IsEquivalentTo((byte[])[255, 0, 119], CollectionOrdering.Matching);
    }

    // ---- GIF ----

    // Global color table with 2 entries: black, red.
    static readonly byte[] TwoColors = [0, 0, 0, 255, 0, 0];

    static byte[] GifHeader(int width, int height, byte[] globalColorTable, byte background = 0)
    {
        // Packed field: global color table flag + size bits for the table.
        var sizeBits = 0;
        while (3 << (sizeBits + 1) < globalColorTable.Length)
            sizeBits++;
        return
        [
            (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a',
            (byte)width, (byte)(width >> 8), (byte)height, (byte)(height >> 8),
            (byte)(0x80 | sizeBits), background, 0,
            .. globalColorTable,
        ];
    }

    static byte[] SubBlocks(byte[] data)
    {
        var result = new List<byte>();
        for (var offset = 0; offset < data.Length; offset += 255)
        {
            var chunk = Math.Min(255, data.Length - offset);
            result.Add((byte)chunk);
            result.AddRange(data[offset..(offset + chunk)]);
        }
        result.Add(0);
        return [.. result];
    }

    // Packs fixed-width LZW codes LSB-first. Emitting a clear code before
    // every literal keeps the dictionary reset, so the code width never
    // grows and arbitrary pixel indices stay encodable.
    static byte[] LzwCodes(int minimumCodeSize, params int[] codes)
    {
        var codeSize = minimumCodeSize + 1;
        var result = new List<byte>();
        var accumulator = 0;
        var bits = 0;
        foreach (var code in codes)
        {
            accumulator |= code << bits;
            bits += codeSize;
            while (bits >= 8)
            {
                result.Add((byte)accumulator);
                accumulator >>= 8;
                bits -= 8;
            }
        }
        if (bits > 0)
            result.Add((byte)accumulator);
        return [.. result];
    }

    static byte[] LzwPixels(int minimumCodeSize, params int[] indices)
    {
        var clear = 1 << minimumCodeSize;
        var codes = new List<int>();
        foreach (var index in indices)
        {
            codes.Add(clear);
            codes.Add(index);
        }
        return LzwCodes(minimumCodeSize, [.. codes]);
    }

    static byte[] ImageBlock(
        int left, int top, int width, int height,
        byte[] compressed, int minimumCodeSize = 2, byte packed = 0, byte[]? localColorTable = null)
        =>
        [
            0x2C,
            (byte)left, (byte)(left >> 8), (byte)top, (byte)(top >> 8),
            (byte)width, (byte)(width >> 8), (byte)height, (byte)(height >> 8),
            packed,
            .. localColorTable ?? [],
            (byte)minimumCodeSize,
            .. SubBlocks(compressed),
        ];

    static bool TryDecodeGif(byte[] bytes, out byte[] rgb)
        => GifParser.TryDecodeFirstImage(bytes, out _, out _, out rgb);

    [Test]
    public async Task Gif_InvalidHeaders_ReturnFalse()
    {
        await Assert.That(TryDecodeGif(Encoding.ASCII.GetBytes("not a gif"), out _)).IsFalse();
        // Logical screen descriptor truncated.
        await Assert.That(TryDecodeGif(Encoding.ASCII.GetBytes("GIF89a"), out _)).IsFalse();
        // No global color table flag.
        var noTable = GifHeader(1, 1, TwoColors);
        noTable[10] = 0;
        await Assert.That(TryDecodeGif(noTable, out _)).IsFalse();
        // Global color table truncated.
        var truncatedTable = GifHeader(1, 1, TwoColors)[..^3];
        await Assert.That(TryDecodeGif(truncatedTable, out _)).IsFalse();
    }

    [Test]
    public async Task Gif_BlockLoopEndings_ReturnFalse()
    {
        var header = GifHeader(1, 1, TwoColors);
        // Trailer before any image.
        await Assert.That(TryDecodeGif([.. header, 0x3B], out _)).IsFalse();
        // Unknown block type.
        await Assert.That(TryDecodeGif([.. header, 0x00], out _)).IsFalse();
        // End of data with no blocks.
        await Assert.That(TryDecodeGif(header, out _)).IsFalse();
        // Extension introducer at end of data.
        await Assert.That(TryDecodeGif([.. header, 0x21], out _)).IsFalse();
    }

    [Test]
    public async Task Gif_GraphicControlExtensionVariants()
    {
        var header = GifHeader(1, 1, TwoColors);
        var image = ImageBlock(0, 0, 1, 1, LzwPixels(2, 1));

        // Label at end of data.
        await Assert.That(TryDecodeGif([.. header, 0x21, 0xF9], out _)).IsFalse();
        // Block size other than 4.
        await Assert.That(TryDecodeGif([.. header, 0x21, 0xF9, 3, 0, 0, 0, 0], out _)).IsFalse();
        // Block truncated.
        await Assert.That(TryDecodeGif([.. header, 0x21, 0xF9, 4, 0, 0], out _)).IsFalse();
        // Missing zero terminator.
        await Assert.That(TryDecodeGif([.. header, 0x21, 0xF9, 4, 0, 0, 0, 0, 1, .. image], out _)).IsFalse();

        // Valid graphic control extension without transparency, then image.
        var ok = TryDecodeGif([.. header, 0x21, 0xF9, 4, 0, 0, 0, 0, 0, .. image], out var rgb);
        await Assert.That(ok).IsTrue();
        await Assert.That(rgb).IsEquivalentTo((byte[])[255, 0, 0], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Gif_TransparentPixel_KeepsBackground()
    {
        // Background index 0 (black); the single pixel uses the
        // transparent index 1, so the canvas stays black.
        var header = GifHeader(1, 1, TwoColors, background: 0);
        var image = ImageBlock(0, 0, 1, 1, LzwPixels(2, 1));
        var ok = TryDecodeGif(
            [.. header, 0x21, 0xF9, 4, 1, 0, 0, 1, 0, .. image], out var rgb);
        await Assert.That(ok).IsTrue();
        await Assert.That(rgb).IsEquivalentTo((byte[])[0, 0, 0], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Gif_CommentExtension_SkippedAndMalformed()
    {
        var header = GifHeader(1, 1, TwoColors);
        var image = ImageBlock(0, 0, 1, 1, LzwPixels(2, 1));

        // Comment extension with one sub-block, then the image.
        var ok = TryDecodeGif(
            [.. header, 0x21, 0xFE, 3, (byte)'a', (byte)'b', (byte)'c', 0, .. image], out var rgb);
        await Assert.That(ok).IsTrue();
        await Assert.That(rgb).IsEquivalentTo((byte[])[255, 0, 0], CollectionOrdering.Matching);

        // Sub-block overruns the data.
        await Assert.That(TryDecodeGif([.. header, 0x21, 0xFE, 10, (byte)'a'], out _)).IsFalse();
        // Sub-blocks never terminated.
        await Assert.That(TryDecodeGif([.. header, 0x21, 0xFE, 1, (byte)'a'], out _)).IsFalse();
    }

    [Test]
    public async Task Gif_ImageBlockMalformed_ReturnFalse()
    {
        var header = GifHeader(1, 1, TwoColors);

        // Image descriptor truncated.
        await Assert.That(TryDecodeGif([.. header, 0x2C, 0, 0], out _)).IsFalse();
        // Local color table truncated.
        var localTruncated = ImageBlock(0, 0, 1, 1, [], packed: 0x80, localColorTable: [0, 0]);
        await Assert.That(TryDecodeGif([.. header, .. localTruncated], out _)).IsFalse();
        // Minimum code size missing (descriptor then end of data).
        var noCodeSize = ImageBlock(0, 0, 1, 1, LzwPixels(2, 1))[..10];
        await Assert.That(TryDecodeGif([.. header, .. noCodeSize], out _)).IsFalse();
        // Data sub-block overruns the data.
        var overrun = ImageBlock(0, 0, 1, 1, [])[..^1];
        await Assert.That(TryDecodeGif([.. header, .. overrun, 10, 1, 2], out _)).IsFalse();
        // Data sub-blocks never terminated.
        await Assert.That(TryDecodeGif([.. header, .. overrun, 1, 0x44], out _)).IsFalse();
        // Invalid minimum code size.
        var badCodeSize = ImageBlock(0, 0, 1, 1, LzwPixels(2, 1), minimumCodeSize: 1);
        await Assert.That(TryDecodeGif([.. header, .. badCodeSize], out _)).IsFalse();
        // Empty compressed data.
        var empty = ImageBlock(0, 0, 1, 1, []);
        await Assert.That(TryDecodeGif([.. header, .. empty], out _)).IsFalse();
        // Pixel index outside the color table.
        var outOfTable = ImageBlock(0, 0, 1, 1, LzwPixels(2, 3));
        await Assert.That(TryDecodeGif([.. header, .. outOfTable], out _)).IsFalse();
    }

    [Test]
    public async Task Gif_LzwEdgeCases()
    {
        var header = GifHeader(2, 1, TwoColors);

        // End code before enough pixels were decoded.
        var endEarly = ImageBlock(0, 0, 2, 1, LzwCodes(2, 4, 1, 5));
        await Assert.That(TryDecodeGif([.. header, .. endEarly], out _)).IsFalse();
        // Code beyond the dictionary.
        var invalidCode = ImageBlock(0, 0, 2, 1, LzwCodes(2, 4, 7));
        await Assert.That(TryDecodeGif([.. header, .. invalidCode], out _)).IsFalse();

        // First code equal to the dictionary size decodes as index 0.
        var firstCode = ImageBlock(0, 0, 1, 1, LzwCodes(2, 4, 6));
        var ok = TryDecodeGif([.. GifHeader(1, 1, TwoColors), .. firstCode], out var rgb);
        await Assert.That(ok).IsTrue();
        await Assert.That(rgb).IsEquivalentTo((byte[])[0, 0, 0], CollectionOrdering.Matching);

        // KwKwK: code equal to the dictionary size with a previous entry
        // repeats the previous entry plus its first index: [1] -> [1, 1].
        var kwkwk = ImageBlock(0, 0, 3, 1, LzwCodes(2, 4, 1, 6));
        ok = TryDecodeGif([.. GifHeader(3, 1, TwoColors), .. kwkwk], out rgb);
        await Assert.That(ok).IsTrue();
        await Assert.That(rgb).IsEquivalentTo(
            (byte[])[255, 0, 0, 255, 0, 0, 255, 0, 0], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Gif_LzwCodeSizeGrowsWithDictionary()
    {
        // Literal codes without intervening clear codes grow the
        // dictionary until the code width increases from 3 to 4 bits.
        // The encoder mirrors the decoder's dictionary accounting.
        var codes = new List<(int Code, int Size)> { (4, 3) }; // clear
        var dictionaryCount = 6;
        var codeSize = 3;
        var threshold = 1 << codeSize;
        var hasPrevious = false;
        var indices = new int[16];
        for (var i = 0; i < indices.Length; i++)
        {
            indices[i] = i % 2;
            codes.Add((indices[i], codeSize));
            if (hasPrevious)
            {
                dictionaryCount++;
                if (dictionaryCount == threshold && codeSize < 12)
                {
                    codeSize++;
                    threshold <<= 1;
                }
            }
            hasPrevious = true;
        }
        var packed = new List<byte>();
        var accumulator = 0;
        var bits = 0;
        foreach (var (code, size) in codes)
        {
            accumulator |= code << bits;
            bits += size;
            while (bits >= 8)
            {
                packed.Add((byte)accumulator);
                accumulator >>= 8;
                bits -= 8;
            }
        }
        if (bits > 0)
            packed.Add((byte)accumulator);

        var image = ImageBlock(0, 0, 16, 1, [.. packed]);
        var ok = TryDecodeGif([.. GifHeader(16, 1, TwoColors), .. image], out var rgb);
        await Assert.That(ok).IsTrue();
        await Assert.That(rgb.Length).IsEqualTo(16 * 3);
        await Assert.That(rgb[0]).IsEqualTo((byte)0);
        await Assert.That(rgb[3]).IsEqualTo((byte)255);
    }

    [Test]
    public async Task Gif_LocalColorTable_AndOutOfCanvas()
    {
        // Local table (green, blue) replaces the global one.
        byte[] localTable = [0, 255, 0, 0, 0, 255];
        var image = ImageBlock(0, 0, 1, 1, LzwPixels(2, 1), packed: 0x80, localColorTable: localTable);
        var ok = TryDecodeGif([.. GifHeader(1, 1, TwoColors), .. image], out var rgb);
        await Assert.That(ok).IsTrue();
        await Assert.That(rgb).IsEquivalentTo((byte[])[0, 0, 255], CollectionOrdering.Matching);

        // Image placed entirely outside the canvas keeps the background.
        var outside = ImageBlock(5, 0, 1, 1, LzwPixels(2, 1));
        ok = TryDecodeGif([.. GifHeader(1, 1, TwoColors), .. outside], out rgb);
        await Assert.That(ok).IsTrue();
        await Assert.That(rgb).IsEquivalentTo((byte[])[0, 0, 0], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Gif_InterlacedRows_AreReordered()
    {
        // 8 colors, gray value = index * 30. Interlaced row order for
        // height 8 is 0, 4, 2, 6, 1, 3, 5, 7; feeding the indices in
        // that order must produce rows 0..7 top to bottom.
        var table = new List<byte>();
        for (var i = 0; i < 8; i++)
        {
            table.Add((byte)(i * 30));
            table.Add((byte)(i * 30));
            table.Add((byte)(i * 30));
        }
        var image = ImageBlock(
            0, 0, 1, 8, LzwPixels(3, 0, 4, 2, 6, 1, 3, 5, 7),
            minimumCodeSize: 3, packed: 0x40);
        var ok = TryDecodeGif([.. GifHeader(1, 8, [.. table]), .. image], out var rgb);
        await Assert.That(ok).IsTrue();
        var expected = new List<byte>();
        for (var i = 0; i < 8; i++)
        {
            expected.Add((byte)(i * 30));
            expected.Add((byte)(i * 30));
            expected.Add((byte)(i * 30));
        }
        await Assert.That(rgb).IsEquivalentTo(expected.ToArray(), CollectionOrdering.Matching);
    }

    // ---- PietParser dispatch ----

    [Test]
    public async Task TryParse_AsciiPietPlusPlus_ByExtension()
    {
        var bytes = Encoding.ASCII.GetBytes("0a|");
        var ok = PietParser.TryParse(bytes, ".appp", 1, out var program);
        await Assert.That(ok).IsTrue();
        await Assert.That(program.Width).IsEqualTo(2);
    }

    [Test]
    public async Task Parse_AsciiPiet_ByContent()
    {
        var bytes = Encoding.ASCII.GetBytes("l_ C");
        var program = PietParser.Parse(bytes, ".dat");
        await Assert.That(program.Width).IsEqualTo(2);
    }

    [Test]
    public void Parse_UnsupportedFormat_Throws()
    {
        var bytes = new byte[] { 0x00, 0x01, 0x02, 0x03 };
        Assert.Throws<ArgumentException>(() => PietParser.Parse(bytes, ".xyz"));
    }

    [Test]
    public async Task TryParse_PietPlusPlus_AllFormats()
    {
        // By content (ascii-piet++ text with an unknown extension).
        var text = Encoding.ASCII.GetBytes("0a|");
        var ok = PietParser.TryParse(text, ".dat", 1, LanguageType.PietPlusPlus, out var program);
        await Assert.That(ok).IsTrue();
        await Assert.That(program.Codels[1]).IsEqualTo((PietColor)11);

        // GIF with a Piet++ color: red (255,0,0) is index 48.
        byte[] gif =
        [
            .. GifHeader(1, 1, TwoColors),
            .. ImageBlock(0, 0, 1, 1, LzwPixels(2, 1)),
        ];
        ok = PietParser.TryParse(gif, ".gif", 1, LanguageType.PietPlusPlus, out program);
        await Assert.That(ok).IsTrue();
        await Assert.That(program.Codels[0]).IsEqualTo((PietColor)48);

        // PPM with a Piet++ color: (0x55, 0xAA, 0xFF) is index 27.
        // The comment keeps the text from looking like ascii-piet++.
        var ppm = Encoding.ASCII.GetBytes("P3 # piet++\n1 1\n255\n85 170 255\n");
        ok = PietParser.TryParse(ppm, ".ppm", 1, LanguageType.PietPlusPlus, out program);
        await Assert.That(ok).IsTrue();
        await Assert.That(program.Codels[0]).IsEqualTo((PietColor)27);

        // Bitmap (PNG) with a Piet++ color through the internal path.
        var png = CreatePngBytes(1, 1, bitmap =>
            bitmap.SetPixel(0, 0, new SKColor(0x55, 0xAA, 0xFF)));
        ok = PietParser.TryParse(png, ".png", 1, LanguageType.PietPlusPlus, out program);
        await Assert.That(ok).IsTrue();
        await Assert.That(program.Codels[0]).IsEqualTo((PietColor)27);
    }

    [Test]
    public async Task TryParseInternalPietPlusPlus_Failures()
    {
        await Assert.That(PietParser.TryParseInternalPietPlusPlus([], 1, out _)).IsFalse();
        var png = CreatePngBytes(1, 1, bitmap =>
            bitmap.SetPixel(0, 0, new SKColor(0x55, 0xAA, 0xFF)));
        await Assert.That(PietParser.TryParseInternalPietPlusPlus(png, 0, out _)).IsFalse();
        // Not a decodable bitmap.
        await Assert.That(PietParser.TryParseInternalPietPlusPlus(
            Encoding.ASCII.GetBytes("not an image"), 1, out _)).IsFalse();
        // Decodable bitmap with a non-Piet++ color.
        var badColor = CreatePngBytes(1, 1, bitmap =>
            bitmap.SetPixel(0, 0, new SKColor(0x12, 0x34, 0x56)));
        await Assert.That(PietParser.TryParseInternalPietPlusPlus(badColor, 1, out _)).IsFalse();
    }

    [Test]
    public async Task TryParse_PpmAndGif_Failures()
    {
        var ppm = Encoding.ASCII.GetBytes("P3\n1 1\n255\n255 0 0\n");
        // codelSize below 1.
        await Assert.That(PietParser.TryParse(ppm, ".ppm", 0, out _)).IsFalse();
        // Invalid PPM content.
        await Assert.That(PietParser.TryParse(
            Encoding.ASCII.GetBytes("P3 broken"), ".ppm", 1, out _)).IsFalse();
        // Unsupported Piet color in a valid PPM.
        var badPpm = Encoding.ASCII.GetBytes("P3\n1 1\n255\n18 52 86\n");
        await Assert.That(PietParser.TryParse(badPpm, ".ppm", 1, out _)).IsFalse();

        byte[] gif =
        [
            .. GifHeader(1, 1, TwoColors),
            .. ImageBlock(0, 0, 1, 1, LzwPixels(2, 1)),
        ];
        await Assert.That(PietParser.TryParse(gif, ".gif", 0, out _)).IsFalse();
        await Assert.That(PietParser.TryParse(
            Encoding.ASCII.GetBytes("GIF89a broken"), ".gif", 1, out _)).IsFalse();
        // Unsupported Piet color in a valid GIF.
        byte[] badTable = [0x12, 0x34, 0x56, 255, 0, 0];
        byte[] badGif =
        [
            .. GifHeader(1, 1, badTable),
            .. ImageBlock(0, 0, 1, 1, LzwPixels(2, 0)),
        ];
        await Assert.That(PietParser.TryParse(badGif, ".gif", 1, out _)).IsFalse();
    }

    // ---- ReadAllBytes guards ----

    sealed class FakeLengthStream(long length, byte[] data) : MemoryStream(data)
    {
        public override long Length => length;
    }

    [Test]
    public void ReadAllBytes_TooLarge_Throws()
    {
        using var stream = new FakeLengthStream((long)int.MaxValue + 1, []);
        Assert.Throws<IOException>(() => PietParser.ReadAllBytes(stream, "huge.png"));
    }

    [Test]
    public async Task ReadAllBytes_ShortRead_Truncates()
    {
        // The stream claims 10 bytes but only yields 3 before EOF.
        using var stream = new FakeLengthStream(10, [1, 2, 3]);
        var bytes = PietParser.ReadAllBytes(stream, "short.png");
        await Assert.That(bytes).IsEquivalentTo((byte[])[1, 2, 3], CollectionOrdering.Matching);
    }

    // ---- Raw PNG fallback ----

    static byte[] PngChunk(string type, byte[] data)
    {
        var result = new List<byte>
        {
            (byte)(data.Length >> 24), (byte)(data.Length >> 16),
            (byte)(data.Length >> 8), (byte)data.Length,
        };
        result.AddRange(Encoding.ASCII.GetBytes(type));
        result.AddRange(data);
        result.AddRange([0, 0, 0, 0]); // CRC placeholder (not validated)
        return [.. result];
    }

    static byte[] Ihdr(int width, int height, byte colorType = 2)
        => PngChunk("IHDR",
        [
            (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width,
            (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height,
            8, colorType, 0, 0, 0,
        ]);

    static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // zlib stream wrapping a stored (uncompressed) deflate block.
    static byte[] StoredZlib(byte[] raw)
        =>
        [
            0x78, 0x01,
            0x01, (byte)raw.Length, (byte)(raw.Length >> 8),
            (byte)~raw.Length, (byte)~(raw.Length >> 8),
            .. raw,
            0, 0, 0, 0, // Adler-32 placeholder (not validated)
        ];

    [Test]
    public async Task DecodePng_MalformedChunks_ReturnNull()
    {
        // IHDR data truncated.
        byte[] truncatedIhdr =
        [
            .. PngSignature,
            0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 0, 1, 0,
        ];
        await Assert.That(PietParser.DecodePng(truncatedIhdr, out _, out _)).IsNull();

        // IDAT data truncated.
        byte[] truncatedIdat =
        [
            .. PngSignature, .. Ihdr(1, 1),
            0, 0, 0, 100, (byte)'I', (byte)'D', (byte)'A', (byte)'T', 1, 2,
        ];
        await Assert.That(PietParser.DecodePng(truncatedIdat, out _, out _)).IsNull();

        // Zero width.
        byte[] zeroWidth = [.. PngSignature, .. Ihdr(0, 1), .. PngChunk("IEND", [])];
        await Assert.That(PietParser.DecodePng(zeroWidth, out _, out _)).IsNull();

        // No IDAT at all.
        byte[] noIdat = [.. PngSignature, .. Ihdr(1, 1), .. PngChunk("IEND", [])];
        await Assert.That(PietParser.DecodePng(noIdat, out _, out _)).IsNull();

        // IDAT payload is not valid deflate data.
        byte[] garbage =
        [
            .. PngSignature, .. Ihdr(1, 1),
            .. PngChunk("IDAT", [0x78, 0x01, 0xFF, 0xFF, 0xFF]),
            .. PngChunk("IEND", []),
        ];
        await Assert.That(PietParser.DecodePng(garbage, out _, out _)).IsNull();

        // Decompressed data is empty.
        byte[] empty =
        [
            .. PngSignature, .. Ihdr(1, 1),
            .. PngChunk("IDAT", StoredZlib([])),
            .. PngChunk("IEND", []),
        ];
        await Assert.That(PietParser.DecodePng(empty, out _, out _)).IsNull();

        // Decompressed data has a filter byte but no pixel row.
        byte[] shortRow =
        [
            .. PngSignature, .. Ihdr(1, 1),
            .. PngChunk("IDAT", StoredZlib([0])),
            .. PngChunk("IEND", []),
        ];
        await Assert.That(PietParser.DecodePng(shortRow, out _, out _)).IsNull();
    }

    [Test]
    public async Task DecodePng_ValidStoredPng_ReturnsCodels()
    {
        // 1x1 RGB, filter None, white pixel.
        byte[] png =
        [
            .. PngSignature, .. Ihdr(1, 1),
            .. PngChunk("IDAT", StoredZlib([0, 0xFF, 0xFF, 0xFF])),
            .. PngChunk("IEND", []),
        ];
        var codels = PietParser.DecodePng(png, out var width, out var height);
        await Assert.That(width).IsEqualTo(1);
        await Assert.That(height).IsEqualTo(1);
        await Assert.That(codels).IsEquivalentTo(
            (byte[])[(byte)PietColor.White], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ApplyPngFilter_PaethChoosesAAndC()
    {
        // Paeth predictor picks a (left) when it is closest to p = a+b-c.
        var row = new byte[] { 10, 0, 0, 0, 0, 0 };
        var prev = new byte[] { 0, 0, 0, 0, 0, 0 };
        PietParser.ApplyPngFilter(4, row, prev, 3);
        await Assert.That(row[3]).IsEqualTo((byte)10);

        // Picks c (upper-left) for a=10, b=0, c=5 (p=5). The first
        // pixel is pre-compensated so row[0] becomes 10 after filtering.
        row = [5, 0, 0, 0, 0, 0];
        prev = [5, 0, 0, 0, 0, 0];
        PietParser.ApplyPngFilter(4, row, prev, 3);
        await Assert.That(row[0]).IsEqualTo((byte)10);
        await Assert.That(row[3]).IsEqualTo((byte)5);
    }

    [Test]
    public async Task PietParser_GifAndApppDispatch()
    {
        // GIF through both Parse and TryParse.
        var gifPath = FindSamplePath("dot.gif");
        var program = PietParser.Parse(gifPath);
        await Assert.That(program.Width).IsGreaterThan(0);
        var gifBytes = await File.ReadAllBytesAsync(gifPath);
        await Assert.That(PietParser.TryParse(gifBytes, ".gif", 1, out _)).IsTrue();

        // A larger GIF exercises LZW code-size growth.
        var largeGif = PietParser.Parse(FindSamplePath("hw1-11.gif"));
        await Assert.That(largeGif.Width).IsGreaterThan(0);

        // ascii-piet++ through Parse and the Piet++ TryParse overload.
        var appp = Encoding.ASCII.GetBytes("0a|");
        program = PietParser.Parse(appp, ".appp");
        await Assert.That(program.Width).IsEqualTo(2);
        await Assert.That(PietParser.TryParse(
            appp, ".txt2", 1, LanguageType.PietPlusPlus, out _)).IsTrue();

        // The language overload delegates to the plain overload for Piet.
        var ascii = Encoding.ASCII.GetBytes("l_ C");
        await Assert.That(PietParser.TryParse(
            ascii, ".txt", 1, LanguageType.Piet, out _)).IsTrue();

        // LooksLikeP3 on empty input.
        await Assert.That(NetpbmPpmParser.LooksLikeP3([])).IsFalse();
    }

    static string FindSamplePath(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(
                directory.FullName, "samples", "Generator.UseConsole", "samples", fileName);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }
        throw new FileNotFoundException(fileName);
    }

    static byte[] CreatePngBytes(int width, int height, Action<SKBitmap> configureBitmap)
    {
        using var bitmap = new SKBitmap(width, height);
        configureBitmap(bitmap);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("Failed to encode test PNG image.");
        return data.ToArray();
    }
}
