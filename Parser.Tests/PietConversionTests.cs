using System.Text;

namespace Esolang.Piet.Parser.Tests;

public class PietConversionTests
{
    [Test]
    public async Task ColorTable_Piet_Has20EntriesWithCharsAndHex()
    {
        var entries = PietColorTable.Entries(LanguageType.Piet);
        await Assert.That(entries.Count).IsEqualTo(20);
        var red = entries.Single(e => e.Name == "red");
        await Assert.That(red.Index).IsEqualTo((int)PietColor.Red);
        await Assert.That(red.DisplayName).IsEqualTo("Red");
        await Assert.That(red.Character).IsEqualTo('l');
        await Assert.That(red.EndOfLineCharacter).IsEqualTo('L');
        await Assert.That(red.Hex).IsEqualTo("#FF0000");
        await Assert.That(red.Red).IsEqualTo((byte)0xFF);
        await Assert.That(red.Green).IsEqualTo((byte)0);
        await Assert.That(red.Blue).IsEqualTo((byte)0);
        var black = entries[0];
        await Assert.That(black.Character).IsEqualTo(' ');
        await Assert.That(black.EndOfLineCharacter).IsEqualTo('@');
    }

    [Test]
    public async Task ColorTable_PietPlusPlus_Has64EntriesInIndexOrder()
    {
        var entries = PietColorTable.Entries(LanguageType.PietPlusPlus);
        await Assert.That(entries.Count).IsEqualTo(64);
        await Assert.That(entries[0].Name).IsEqualTo("black");
        await Assert.That(entries[0].DisplayName).IsEqualTo("Black");
        await Assert.That(entries[0].Character).IsEqualTo(' ');
        await Assert.That(entries[0].EndOfLineCharacter).IsNull();
        await Assert.That(entries[1].Character).IsEqualTo('0');
        await Assert.That(entries[11].Character).IsEqualTo('a');
        await Assert.That(entries[37].Character).IsEqualTo('A');
        await Assert.That(entries[63].Name).IsEqualTo("white");
        await Assert.That(entries[63].DisplayName).IsEqualTo("White");
        await Assert.That(entries[63].Character).IsEqualTo('~');
        await Assert.That(entries[63].Hex).IsEqualTo("#FFFFFF");
        // Index 21 = r1g1b1.
        await Assert.That(entries[21].Name).IsEqualTo("r1g1b1");
        await Assert.That(entries[21].DisplayName).IsEqualTo("r1g1b1");
        await Assert.That(entries[21].Hex).IsEqualTo("#555555");
    }

    [Test]
    public async Task EncodePng_Piet_RoundTripsThroughParser()
    {
        var program = new PietProgram(2, 2,
            [PietColor.Red, PietColor.White, PietColor.Black, PietColor.DarkCyan]);
        var png = PietImageEncoder.EncodePng(program, LanguageType.Piet, codelSize: 3);
        await Assert.That(PietParser.TryGetImageDimensions(png, out var width, out var height)).IsTrue();
        await Assert.That(width).IsEqualTo(6);
        await Assert.That(height).IsEqualTo(6);
        var parsed = PietParser.Parse(png, ".png", codelSize: 3);
        await Assert.That(parsed.Width).IsEqualTo(2);
        await Assert.That(parsed.Codels).IsEquivalentTo(program.Codels);
    }

    [Test]
    public async Task EncodePng_PietPlusPlus_RoundTripsThroughParser()
    {
        var program = new PietProgram(3, 1,
            [(PietColor)0, (PietColor)21, (PietColor)63]);
        var png = PietImageEncoder.EncodePng(program, LanguageType.PietPlusPlus);
        await Assert.That(PietParser.TryParse(
            png, string.Empty, 1, LanguageType.PietPlusPlus, out var parsed)).IsTrue();
        await Assert.That(parsed.Codels).IsEquivalentTo(program.Codels);
    }

    [Test]
    public async Task EncodePpm_RoundTripsThroughParser()
    {
        var program = new PietProgram(2, 1, [PietColor.Red, PietColor.White]);
        var ppm = PietImageEncoder.EncodePpm(program, LanguageType.Piet, codelSize: 2);
        await Assert.That(Encoding.ASCII.GetString(ppm)).StartsWith("P3\n4 2\n255\n");
        var parsed = PietParser.Parse(ppm, ".ppm", codelSize: 2);
        await Assert.That(parsed.Codels).IsEquivalentTo(program.Codels);
    }

    [Test]
    public async Task Encode_InvalidArguments_Throw()
    {
        var program = new PietProgram(1, 1, [PietColor.Red]);
        await Assert.That(() => PietImageEncoder.EncodePng(null!, LanguageType.Piet))
            .Throws<ArgumentNullException>();
        await Assert.That(() => PietImageEncoder.EncodePpm(program, LanguageType.Piet, codelSize: 0))
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => PietImageEncoder.EncodePng(
                new PietProgram(2, 2, [PietColor.Red]), LanguageType.Piet))
            .Throws<ArgumentException>();
        await Assert.That(() => PietImageEncoder.EncodePng(
                new PietProgram(0, 1, []), LanguageType.Piet))
            .Throws<ArgumentException>();
        await Assert.That(() => PietImageEncoder.EncodePng(
                new PietProgram(1, 1, [(PietColor)20]), LanguageType.Piet))
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => PietImageEncoder.EncodePpm(
                new PietProgram(1, 1, [(PietColor)64]), LanguageType.PietPlusPlus))
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => PietColorTable.Entries((LanguageType)99))
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => PietImageEncoder.EncodePng(
                new PietProgram(100_001, 1, new PietColor[100_001]),
                LanguageType.Piet, codelSize: 10))
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task TryGetImageDimensions_GifPpmAndInvalid()
    {
        var gif = new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a', 4, 0, 3, 0 };
        await Assert.That(PietParser.TryGetImageDimensions(gif, out var gw, out var gh)).IsTrue();
        await Assert.That(gw).IsEqualTo(4);
        await Assert.That(gh).IsEqualTo(3);
        await Assert.That(PietParser.TryGetImageDimensions(gif[..8], out _, out _)).IsFalse();
        var zeroGif = new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'7', (byte)'a', 0, 0, 3, 0 };
        await Assert.That(PietParser.TryGetImageDimensions(zeroGif, out _, out _)).IsFalse();

        var ppm = Encoding.ASCII.GetBytes("P3 # comment\n5 2\n255\n0 0 0");
        await Assert.That(PietParser.TryGetImageDimensions(ppm, out var pw, out var ph)).IsTrue();
        await Assert.That(pw).IsEqualTo(5);
        await Assert.That(ph).IsEqualTo(2);
        var ppmNoTrailing = Encoding.ASCII.GetBytes("P3 5 2");
        await Assert.That(PietParser.TryGetImageDimensions(ppmNoTrailing, out pw, out ph)).IsTrue();
        await Assert.That(pw).IsEqualTo(5);
        await Assert.That(PietParser.TryGetImageDimensions(
            Encoding.ASCII.GetBytes("P3 x 2\n"), out _, out _)).IsFalse();
        await Assert.That(PietParser.TryGetImageDimensions(
            Encoding.ASCII.GetBytes("P6 5 2\n"), out _, out _)).IsFalse();
        await Assert.That(PietParser.TryGetImageDimensions(
            Encoding.ASCII.GetBytes("P3 0 2\n"), out _, out _)).IsFalse();
        await Assert.That(PietParser.TryGetImageDimensions(
            Encoding.ASCII.GetBytes("P3 5\n"), out _, out _)).IsFalse();

        await Assert.That(PietParser.TryGetImageDimensions(null!, out _, out _)).IsFalse();
        await Assert.That(PietParser.TryGetImageDimensions([], out _, out _)).IsFalse();
        await Assert.That(PietParser.TryGetImageDimensions(
            Encoding.ASCII.GetBytes("not an image"), out _, out _)).IsFalse();
    }

    [Test]
    public async Task TryGetImageDimensions_PngHeaderFallback()
    {
        // Signature + IHDR length/type + dimensions, no IDAT: SkiaSharp
        // may or may not report dimensions; either path must agree.
        var png = new byte[24];
        png[0] = 0x89; png[1] = 0x50; png[2] = 0x4E; png[3] = 0x47;
        png[4] = 0x0D; png[5] = 0x0A; png[6] = 0x1A; png[7] = 0x0A;
        png[11] = 13;
        png[12] = (byte)'I'; png[13] = (byte)'H'; png[14] = (byte)'D'; png[15] = (byte)'R';
        png[19] = 7;
        png[23] = 9;
        var malformed = (byte[])png.Clone();
        malformed[4] = 0;
        await Assert.That(PietParser.TryGetImageDimensions(malformed, out _, out _)).IsFalse();
        malformed = (byte[])png.Clone();
        malformed[11] = 12;
        await Assert.That(PietParser.TryGetImageDimensions(malformed, out _, out _)).IsFalse();
        var ok = PietParser.TryGetImageDimensions(png, out var width, out var height);
        await Assert.That(ok).IsTrue();
        await Assert.That(width).IsEqualTo(7);
        await Assert.That(height).IsEqualTo(9);
    }
}
