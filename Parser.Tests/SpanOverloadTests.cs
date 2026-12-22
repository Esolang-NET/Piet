using System.Text;

namespace Esolang.Piet.Parser.Tests;

// The ReadOnlySpan<byte> overloads added after 4.1.2 (10 in total:
// PietParser 4, AsciiPietParser 3, AsciiPietPlusPlusParser 3). A
// byte[] argument still binds to the byte[] overload (exact match
// beats the implicit span conversion), so existing call sites are
// unambiguous; these tests pass explicit spans (slices of a larger
// buffer, so a hidden whole-array read would show) and re-check the
// byte[] binding compiles and behaves as before.
public sealed class SpanOverloadTests
{
    static ReadOnlySpan<byte> Slice(string text)
    {
        var padded = Encoding.ASCII.GetBytes("xx" + text + "yy");
        return padded.AsSpan(2, text.Length);
    }

    [Test]
    public async Task AsciiPiet_SpanOverloads()
    {
        await Assert.That(AsciiPietParser.LooksLikeAsciiPiet(Slice("l_ C"))).IsTrue();
        await Assert.That(AsciiPietParser.LooksLikeAsciiPiet(Slice("l!"))).IsFalse();

        var program = AsciiPietParser.Parse(Slice("l_ C"));
        await Assert.That(program.Width).IsEqualTo(2);
        await Assert.That(program.Height).IsEqualTo(2);

        await Assert.That(AsciiPietParser.TryParse(Slice("l_ C"), 1, out var tried)).IsTrue();
        await Assert.That(tried.Width).IsEqualTo(2);
        await Assert.That(AsciiPietParser.TryParse(Slice("l!"), 1, out _)).IsFalse();
        await Assert.That(AsciiPietParser.TryParse(Slice("l_ C"), 0, out _)).IsFalse();
    }

    [Test]
    public async Task AsciiPietPlusPlus_SpanOverloads()
    {
        await Assert.That(AsciiPietPlusPlusParser.LooksLikeAsciiPietPlusPlus(Slice("0|"))).IsTrue();
        await Assert.That(AsciiPietPlusPlusParser.LooksLikeAsciiPietPlusPlus(Slice("0!"))).IsFalse();

        var program = AsciiPietPlusPlusParser.Parse(Slice("0|"));
        await Assert.That(program.Width).IsEqualTo(1);
        await Assert.That(program.Height).IsEqualTo(1);

        await Assert.That(AsciiPietPlusPlusParser.TryParse(Slice("0|"), 1, out var tried)).IsTrue();
        await Assert.That(tried.Width).IsEqualTo(1);
        await Assert.That(AsciiPietPlusPlusParser.TryParse(Slice(""), 1, out _)).IsFalse();
        await Assert.That(AsciiPietPlusPlusParser.TryParse(Slice("0!"), 1, out _)).IsFalse();
    }

    [Test]
    public async Task PietParser_SpanOverloads_AsciiExtensions()
    {
        var program = PietParser.Parse(Slice("l_ C"), ".txt");
        await Assert.That(program.Width).IsEqualTo(2);

        var plusPlus = PietParser.Parse(Slice("0|"), ".appp");
        await Assert.That(plusPlus.Width).IsEqualTo(1);

        await Assert.That(PietParser.TryParse(Slice("l_ C"), ".ap", 1, out var tried)).IsTrue();
        await Assert.That(tried.Width).IsEqualTo(2);
        await Assert.That(PietParser.TryParse(Slice("0|"), ".txt2", 1, out var triedPlus)).IsTrue();
        await Assert.That(triedPlus.Width).IsEqualTo(1);

        await Assert.That(PietParser.TryParse(
            Slice("0|"), ".appp", 1, LanguageType.PietPlusPlus, out var byLanguage)).IsTrue();
        await Assert.That(byLanguage.Width).IsEqualTo(1);
        await Assert.That(PietParser.TryParse(
            Slice("l_ C"), ".txt", 1, LanguageType.Piet, out var byLanguagePiet)).IsTrue();
        await Assert.That(byLanguagePiet.Width).IsEqualTo(2);
    }

    [Test]
    public async Task PietParser_SpanOverloads_ImageFormatsCopyInternally()
    {
        var source = new PietProgram(2, 2,
            [PietColor.Red, PietColor.White, PietColor.Black, PietColor.Cyan]);
        var png = PietImageEncoder.EncodePng(source, LanguageType.Piet);
        var padded = new byte[png.Length + 4];
        png.CopyTo(padded.AsSpan(2));
        var span = padded.AsSpan(2, png.Length);

        var program = PietParser.Parse(span, ".png");
        var triedOk = PietParser.TryParse(span, ".png", 1, out var tried);
        var byLanguageOk = PietParser.TryParse(
            span, ".png", 1, LanguageType.Piet, out var byLanguage);
        var dimsOk = PietParser.TryGetImageDimensions(span, out var width, out var height);

        await Assert.That(program.Width).IsEqualTo(2);
        await Assert.That(program.Height).IsEqualTo(2);
        await Assert.That(triedOk).IsTrue();
        await Assert.That(tried.Width).IsEqualTo(2);
        await Assert.That(byLanguageOk).IsTrue();
        await Assert.That(byLanguage.Width).IsEqualTo(2);
        await Assert.That(PietParser.TryParse(
            (ReadOnlySpan<byte>)[0, 1, 2], ".png", 1, LanguageType.PietPlusPlus, out _)).IsFalse();
        await Assert.That(dimsOk).IsTrue();
        await Assert.That(width).IsEqualTo(2);
        await Assert.That(height).IsEqualTo(2);
    }

    [Test]
    public async Task PietParser_SpanOverloads_GifAndPpmCopyInternally()
    {
        // PPM: the span overload copies to byte[] for the Netpbm
        // reader; the result must match the byte[] overload.
        var source = new PietProgram(2, 1, [PietColor.Red, PietColor.Cyan]);
        var ppm = PietImageEncoder.EncodePpm(source, LanguageType.Piet);
        var ppmProgram = PietParser.Parse(ppm.AsSpan(), ".ppm");
        await Assert.That(ppmProgram.Width).IsEqualTo(2);
        await Assert.That(PietParser.TryParse(ppm.AsSpan(), ".ppm", 1, out var ppmTried)).IsTrue();
        await Assert.That(ppmTried.Height).IsEqualTo(1);

        // GIF: same copy-and-delegate path through the GIF decoder.
        var gifBytes = await File.ReadAllBytesAsync(FindSamplePath("dot.gif"));
        var gifProgram = PietParser.Parse(gifBytes.AsSpan(), ".gif");
        await Assert.That(gifProgram.Width).IsGreaterThan(0);
        await Assert.That(PietParser.TryParse(gifBytes.AsSpan(), ".gif", 1, out _)).IsTrue();
        await Assert.That(PietParser.TryParse(
            gifBytes.AsSpan(), ".gif", 1, LanguageType.PietPlusPlus, out _)).IsTrue();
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

    [Test]
    public async Task PietParser_TryGetImageDimensions_SpanHeaders()
    {
        // GIF header read from the span in place.
        var gif = new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a', 3, 0, 5, 0 };
        await Assert.That(PietParser.TryGetImageDimensions(gif.AsSpan(), out var gw, out var gh)).IsTrue();
        await Assert.That(gw).IsEqualTo(3);
        await Assert.That(gh).IsEqualTo(5);

        // Truncated GIF header.
        await Assert.That(PietParser.TryGetImageDimensions(gif.AsSpan(0, 8), out _, out _)).IsFalse();

        // Zero-sized GIF header: false, with both dimensions reset.
        var zeroGif = new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'7', (byte)'a', 0, 0, 5, 0 };
        await Assert.That(PietParser.TryGetImageDimensions(zeroGif.AsSpan(), out var zw, out var zh)).IsFalse();
        await Assert.That(zw).IsEqualTo(0);
        await Assert.That(zh).IsEqualTo(0);
        await Assert.That(PietParser.TryGetImageDimensions(zeroGif, out var zbw, out var zbh)).IsFalse();
        await Assert.That(zbw).IsEqualTo(0);
        await Assert.That(zbh).IsEqualTo(0);

        // PNG IHDR read from the span in place, even when the rest
        // of the PNG is missing (SkiaSharp would reject it).
        var pngHeader = new byte[24];
        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        signature.CopyTo(pngHeader.AsSpan());
        pngHeader[11] = 13;
        "IHDR"u8.CopyTo(pngHeader.AsSpan(12));
        pngHeader[19] = 7;
        pngHeader[23] = 9;
        await Assert.That(PietParser.TryGetImageDimensions(pngHeader.AsSpan(), out var pw, out var ph)).IsTrue();
        await Assert.That(pw).IsEqualTo(7);
        await Assert.That(ph).IsEqualTo(9);

        // PPM goes through the byte[] copy path.
        var ppm = Encoding.ASCII.GetBytes("P3\n4 6\n255\n");
        await Assert.That(PietParser.TryGetImageDimensions(ppm.AsSpan(), out var mw, out var mh)).IsTrue();
        await Assert.That(mw).IsEqualTo(4);
        await Assert.That(mh).IsEqualTo(6);

        await Assert.That(PietParser.TryGetImageDimensions(
            [], out _, out _)).IsFalse();
        await Assert.That(PietParser.TryGetImageDimensions(
            Slice("nope"), out _, out _)).IsFalse();
    }

    [Test]
    public async Task SpanOverloads_RejectInvalidInput()
    {
        Assert.Throws<InvalidDataException>(() => AsciiPietParser.Parse(Slice("")));
        Assert.Throws<ArgumentOutOfRangeException>(() => AsciiPietParser.Parse(Slice("l_"), 0));
        Assert.Throws<InvalidDataException>(() => AsciiPietPlusPlusParser.Parse(Slice("")));
        Assert.Throws<ArgumentOutOfRangeException>(() => AsciiPietPlusPlusParser.Parse(Slice("0|"), 0));
        await Assert.That(AsciiPietPlusPlusParser.TryParse(Slice("0|"), 0, out _)).IsFalse();
        Assert.Throws<ArgumentException>(() => PietParser.Parse(Slice("zz"), ".xyz"));
        await Assert.That(PietParser.TryParse(Slice("zz"), ".xyz", 1, out _)).IsFalse();

        // Negative PNG dimensions (big-endian int with the top bit
        // set) are rejected with both dimensions reset.
        var pngHeader = new byte[24];
        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        signature.CopyTo(pngHeader.AsSpan());
        pngHeader[11] = 13;
        "IHDR"u8.CopyTo(pngHeader.AsSpan(12));
        pngHeader[16] = 0xFF;
        pngHeader[23] = 9;
        await Assert.That(PietParser.TryGetImageDimensions(pngHeader.AsSpan(), out var nw, out var nh)).IsFalse();
        await Assert.That(nw).IsEqualTo(0);
        await Assert.That(nh).IsEqualTo(0);
    }

    [Test]
    public async Task ByteArrayOverloads_StillBindAndRejectNull()
    {
        var bytes = Encoding.ASCII.GetBytes("l_ C");
        // byte[] binds to the byte[] overload, not the span one.
        await Assert.That(AsciiPietParser.LooksLikeAsciiPiet(bytes)).IsTrue();
        await Assert.That(AsciiPietParser.Parse(bytes).Width).IsEqualTo(2);
        await Assert.That(PietParser.Parse(bytes, ".txt").Width).IsEqualTo(2);

        Assert.Throws<ArgumentNullException>(() => AsciiPietParser.LooksLikeAsciiPiet(null!));
        Assert.Throws<ArgumentNullException>(() => AsciiPietParser.Parse(null!));
        Assert.Throws<ArgumentNullException>(() => AsciiPietParser.TryParse(null!, 1, out _));
        Assert.Throws<ArgumentNullException>(() => AsciiPietPlusPlusParser.LooksLikeAsciiPietPlusPlus(null!));
        Assert.Throws<ArgumentNullException>(() => AsciiPietPlusPlusParser.Parse(null!));
        Assert.Throws<ArgumentNullException>(() => AsciiPietPlusPlusParser.TryParse(null!, 1, out _));
    }

    [Test]
    public void SpanOverloads_HonorCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(
            () => PietParser.Parse(Slice("l_ C"), ".txt", cancellationToken: cts.Token));
        Assert.Throws<OperationCanceledException>(
            () => PietParser.TryParse(Slice("l_ C"), ".txt", 1, out _, cts.Token));
        Assert.Throws<OperationCanceledException>(
            () => PietParser.TryParse(Slice("0|"), ".appp", 1, LanguageType.PietPlusPlus, out _, cts.Token));
    }
}
