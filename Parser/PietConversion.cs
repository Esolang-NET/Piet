using SkiaSharp;
using System.Globalization;
using System.Text;

namespace Esolang.Piet.Parser;

/// <summary>
/// One row of the ascii-piet / ascii-piet++ character-to-color table.
/// </summary>
public sealed class PietColorTableEntry
{
    internal PietColorTableEntry(
        int index,
        string name,
        string displayName,
        char character,
        char? endOfLineCharacter,
        byte red,
        byte green,
        byte blue)
    {
        Index = index;
        Name = name;
        DisplayName = displayName;
        Character = character;
        EndOfLineCharacter = endOfLineCharacter;
        Red = red;
        Green = green;
        Blue = blue;
    }

    /// <summary>Color index: a <see cref="PietColor"/> value for Piet, 0-63 for Piet++.</summary>
    public int Index { get; }
    /// <summary>Kebab-case color name (for Piet++, <c>black</c>, <c>white</c>, or <c>r&lt;R&gt;g&lt;G&gt;b&lt;B&gt;</c>).</summary>
    public string Name { get; }
    /// <summary>Human-readable color name.</summary>
    public string DisplayName { get; }
    /// <summary>Character representing this color in ascii-piet / ascii-piet++ text.</summary>
    public char Character { get; }
    /// <summary>
    /// End-of-line marker character for this color in ascii-piet text, or
    /// <see langword="null"/> for ascii-piet++, whose rows end with
    /// <c>'|'</c> (or <c>'@'</c>) regardless of color.
    /// </summary>
    public char? EndOfLineCharacter { get; }
    /// <summary>Red channel of the color in an image.</summary>
    public byte Red { get; }
    /// <summary>Green channel of the color in an image.</summary>
    public byte Green { get; }
    /// <summary>Blue channel of the color in an image.</summary>
    public byte Blue { get; }
    /// <summary>The image color as <c>#RRGGBB</c>.</summary>
    public string Hex => string.Format(
        CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", Red, Green, Blue);
}

/// <summary>
/// The canonical character-to-color tables for ascii-piet and
/// ascii-piet++, shared by the parsers, formatters, image encoder,
/// CLI <c>colors</c> command, and the MCP <c>piet_parse</c> tool so
/// every surface reports the same correspondence.
/// </summary>
public static class PietColorTable
{
    static readonly PietColorTableEntry[] PietEntries =
    [
        new((int)PietColor.Black, "black", "Black", ' ', '@', 0x00, 0x00, 0x00),
        new((int)PietColor.DarkBlue, "dark-blue", "Dark Blue", 'a', 'A', 0x00, 0x00, 0xC0),
        new((int)PietColor.DarkGreen, "dark-green", "Dark Green", 'b', 'B', 0x00, 0xC0, 0x00),
        new((int)PietColor.DarkCyan, "dark-cyan", "Dark Cyan", 'c', 'C', 0x00, 0xC0, 0xC0),
        new((int)PietColor.DarkRed, "dark-red", "Dark Red", 'd', 'D', 0xC0, 0x00, 0x00),
        new((int)PietColor.DarkMagenta, "dark-magenta", "Dark Magenta", 'e', 'E', 0xC0, 0x00, 0xC0),
        new((int)PietColor.DarkYellow, "dark-yellow", "Dark Yellow", 'f', 'F', 0xC0, 0xC0, 0x00),
        new((int)PietColor.Blue, "blue", "Blue", 'i', 'I', 0x00, 0x00, 0xFF),
        new((int)PietColor.Green, "green", "Green", 'j', 'J', 0x00, 0xFF, 0x00),
        new((int)PietColor.Cyan, "cyan", "Cyan", 'k', 'K', 0x00, 0xFF, 0xFF),
        new((int)PietColor.Red, "red", "Red", 'l', 'L', 0xFF, 0x00, 0x00),
        new((int)PietColor.Magenta, "magenta", "Magenta", 'm', 'M', 0xFF, 0x00, 0xFF),
        new((int)PietColor.Yellow, "yellow", "Yellow", 'n', 'N', 0xFF, 0xFF, 0x00),
        new((int)PietColor.LightBlue, "light-blue", "Light Blue", 'q', 'Q', 0xC0, 0xC0, 0xFF),
        new((int)PietColor.LightGreen, "light-green", "Light Green", 'r', 'R', 0xC0, 0xFF, 0xC0),
        new((int)PietColor.LightCyan, "light-cyan", "Light Cyan", 's', 'S', 0xC0, 0xFF, 0xFF),
        new((int)PietColor.LightRed, "light-red", "Light Red", 't', 'T', 0xFF, 0xC0, 0xC0),
        new((int)PietColor.LightMagenta, "light-magenta", "Light Magenta", 'u', 'U', 0xFF, 0xC0, 0xFF),
        new((int)PietColor.LightYellow, "light-yellow", "Light Yellow", 'v', 'V', 0xFF, 0xFF, 0xC0),
        new((int)PietColor.White, "white", "White", '?', '_', 0xFF, 0xFF, 0xFF),
    ];

    static readonly PietColorTableEntry[] PietPlusPlusEntries = BuildPietPlusPlusEntries();

    static PietColorTableEntry[] BuildPietPlusPlusEntries()
    {
        var entries = new PietColorTableEntry[64];
        for (var index = 0; index < entries.Length; index++)
        {
            var character = index switch
            {
                0 => ' ',
                >= 1 and <= 10 => (char)('0' + index - 1),
                >= 11 and <= 36 => (char)('a' + index - 11),
                >= 37 and <= 62 => (char)('A' + index - 37),
                _ => '~',
            };
            var (red, green, blue) = PietPlusPlusColorMapper.PietPlusPlusColorToRgb(index);
            var name = index switch
            {
                0 => "black",
                63 => "white",
                _ => string.Format(
                    CultureInfo.InvariantCulture,
                    "r{0}g{1}b{2}", index >> 4 & 3, index >> 2 & 3, index & 3),
            };
            var displayName = index switch
            {
                0 => "Black",
                63 => "White",
                _ => name,
            };
            entries[index] = new PietColorTableEntry(
                index, name, displayName, character, null, red, green, blue);
        }
        return entries;
    }

    /// <summary>
    /// Returns the character-to-color table for the language: 20
    /// entries for Piet (in <c>colors</c> command order) and 64
    /// entries in index order for Piet++.
    /// </summary>
    public static IReadOnlyList<PietColorTableEntry> Entries(LanguageType language)
        => language switch
        {
            LanguageType.Piet => PietEntries,
            LanguageType.PietPlusPlus => PietPlusPlusEntries,
            _ => throw new ArgumentOutOfRangeException(nameof(language)),
        };
}

/// <summary>
/// Encodes a parsed Piet program back into an image, the inverse of
/// <see cref="PietParser"/> image parsing. Shared by the CLI
/// <c>parse --output-image</c> form and the MCP <c>piet_parse</c>
/// tool.
/// </summary>
public static class PietImageEncoder
{
    /// <summary>
    /// Encodes the program as a PNG image, scaling each codel to a
    /// <paramref name="codelSize"/> x <paramref name="codelSize"/>
    /// pixel square.
    /// </summary>
    public static byte[] EncodePng(
        PietProgram program,
        LanguageType language,
        int codelSize = 1,
        CancellationToken cancellationToken = default)
    {
        var entries = Validate(program, language, codelSize);
        cancellationToken.ThrowIfCancellationRequested();
        if ((long)program.Width * codelSize > 1_000_000
            || (long)program.Height * codelSize > 1_000_000)
            throw new ArgumentOutOfRangeException(
                nameof(codelSize),
                "PNG image dimensions must not exceed 1000000 pixels per axis.");
        using var bitmap = new SKBitmap(
            checked(program.Width * codelSize),
            checked(program.Height * codelSize));
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Style = SKPaintStyle.Fill };
        for (var y = 0; y < program.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < program.Width; x++)
            {
                if ((x & 4095) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                var entry = entries[(int)program[x, y]];
                paint.Color = new SKColor(entry.Red, entry.Green, entry.Blue);
                canvas.DrawRect(
                    x * codelSize, y * codelSize, codelSize, codelSize, paint);
            }
        }
        using var image = SKImage.FromBitmap(bitmap)
            ?? throw new InvalidOperationException("Failed to encode the PNG image.");
        using var data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("Failed to encode the PNG image.");
        return data.ToArray();
    }

    /// <summary>
    /// Encodes the program as a Netpbm PPM (P3) image, scaling each
    /// codel to a <paramref name="codelSize"/> x
    /// <paramref name="codelSize"/> pixel square.
    /// </summary>
    public static byte[] EncodePpm(
        PietProgram program,
        LanguageType language,
        int codelSize = 1,
        CancellationToken cancellationToken = default)
    {
        var entries = Validate(program, language, codelSize);
        cancellationToken.ThrowIfCancellationRequested();
        var width = checked(program.Width * codelSize);
        var height = checked(program.Height * codelSize);
        using var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, Encoding.ASCII, 4096, leaveOpen: true))
        {
            writer.Write("P3\n");
            writer.Write(width.ToString(CultureInfo.InvariantCulture));
            writer.Write(' ');
            writer.Write(height.ToString(CultureInfo.InvariantCulture));
            writer.Write("\n255\n");
            for (var y = 0; y < program.Height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (var repeatY = 0; repeatY < codelSize; repeatY++)
                {
                    for (var x = 0; x < program.Width; x++)
                    {
                        if ((x & 4095) == 0)
                            cancellationToken.ThrowIfCancellationRequested();
                        var entry = entries[(int)program[x, y]];
                        for (var repeatX = 0; repeatX < codelSize; repeatX++)
                        {
                            writer.Write(entry.Red.ToString(CultureInfo.InvariantCulture));
                            writer.Write(' ');
                            writer.Write(entry.Green.ToString(CultureInfo.InvariantCulture));
                            writer.Write(' ');
                            writer.Write(entry.Blue.ToString(CultureInfo.InvariantCulture));
                            writer.Write('\n');
                        }
                    }
                }
            }
        }
        return stream.ToArray();
    }

    // Validates the shared encoder arguments and returns the color
    // table indexed by color index.
    static PietColorTableEntry[] Validate(
        PietProgram program, LanguageType language, int codelSize)
    {
        if (program is null)
            throw new ArgumentNullException(nameof(program));
        if (codelSize < 1)
            throw new ArgumentOutOfRangeException(
                nameof(codelSize), "codelSize must be 1 or greater.");
        if (program.Width < 1 || program.Height < 1
            || (long)program.Width * program.Height != program.Codels.Count)
            throw new ArgumentException(
                "The program dimensions do not match its codel count.",
                nameof(program));
        var table = PietColorTable.Entries(language);
        var entries = new PietColorTableEntry[table.Count];
        foreach (var entry in table)
            entries[entry.Index] = entry;
        foreach (var codel in program.Codels)
        {
            if ((uint)(int)codel >= (uint)entries.Length)
                throw new ArgumentOutOfRangeException(
                    nameof(program),
                    $"Color index {(int)codel} is outside the {language} range.");
        }
        return entries;
    }
}
