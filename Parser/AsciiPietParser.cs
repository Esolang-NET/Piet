#if !NETSTANDARD2_0
using System.Text;
#endif

namespace Esolang.Piet.Parser;

/// <summary>
/// Parses ascii-piet format text files into PietProgram instances.
/// </summary>
/// <seealso href="https://github.com/dloscutoff/ascii-piet#encoding-specification">ascii-piet encoding specification</seealso>
public static class AsciiPietParser
{
    /// <summary>
    /// Character-to-PietColor mapping based on the official ascii-piet specification (both regular and end-of-line markers map to the same color).
    /// </summary>
    static readonly Dictionary<char, (PietColor Color, bool IsEndOfLine)> CharToColor = new()
    {
        // Black
         {' ', (PietColor.Black, false) }, { '@', (PietColor.Black, true) },
        // Dark blue
        { 'a', (PietColor.DarkBlue, false) }, { 'A', (PietColor.DarkBlue, true) },
        // Dark green
        { 'b', (PietColor.DarkGreen, false) }, { 'B', (PietColor.DarkGreen, true) },
        // Dark cyan
        { 'c', (PietColor.DarkCyan, false) }, { 'C', (PietColor.DarkCyan, true) },
        // Dark red
        { 'd', (PietColor.DarkRed, false) }, { 'D', (PietColor.DarkRed, true) },
        // Dark magenta
        { 'e', (PietColor.DarkMagenta, false) }, { 'E', (PietColor.DarkMagenta, true) },
        // Dark yellow
        { 'f', (PietColor.DarkYellow, false) }, { 'F', (PietColor.DarkYellow, true) },
        // Blue
        { 'i', (PietColor.Blue, false) }, { 'I', (PietColor.Blue, true) },
        // Green
        { 'j', (PietColor.Green, false) }, { 'J', (PietColor.Green, true) },
        // Cyan
        { 'k', (PietColor.Cyan, false) }, { 'K', (PietColor.Cyan, true) },
        // Red
        { 'l', (PietColor.Red, false) }, { 'L', (PietColor.Red, true) },
        // Magenta
        { 'm', (PietColor.Magenta, false) }, { 'M', (PietColor.Magenta, true) },
        // Yellow
        { 'n', (PietColor.Yellow, false) }, { 'N', (PietColor.Yellow, true) },
        // Light blue
        { 'q', (PietColor.LightBlue, false) }, { 'Q', (PietColor.LightBlue, true) },
        // Light green
        { 'r', (PietColor.LightGreen, false) }, { 'R', (PietColor.LightGreen, true) },
        // Light cyan
        { 's', (PietColor.LightCyan, false) }, { 'S', (PietColor.LightCyan, true) },
        // Light red
        { 't', (PietColor.LightRed, false) }, { 'T', (PietColor.LightRed, true) },
        // Light magenta
        { 'u', (PietColor.LightMagenta, false) }, { 'U', (PietColor.LightMagenta, true) },
        // Light yellow
        { 'v', (PietColor.LightYellow, false) }, { 'V', (PietColor.LightYellow, true) },
        // White
        { '?', (PietColor.White, false) }, { '_', (PietColor.White, true) },
    };

    /// <summary>
    /// A set of characters usable in ASCII-PIET files, based on the official ASCII-PIET specification.
    /// </summary>
    static readonly HashSet<byte> AsciiPietAllowed = [.. CharToColor.Keys.Select(c => (byte)c).Concat([(byte)'\t', (byte)'\r', (byte)'\n'])];

    /// <summary>
    /// Determines whether the given byte array appears to be an ascii-piet text file.
    /// </summary>
    /// <param name="bytes">The byte array to inspect.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when every byte is in the ascii-piet character set.</returns>
    public static bool LooksLikeAsciiPiet(byte[] bytes, CancellationToken cancellationToken = default)
    {
        if (bytes is null) throw new ArgumentNullException(nameof(bytes));
        return LooksLikeAsciiPiet(bytes.AsSpan(), cancellationToken);
    }

    /// <summary>
    /// Determines whether the given bytes appear to be an ascii-piet text file.
    /// </summary>
    /// <param name="bytes">The bytes to inspect; scanned in place, without copying.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when every byte is in the ascii-piet character set.</returns>
    public static bool LooksLikeAsciiPiet(ReadOnlySpan<byte> bytes, CancellationToken cancellationToken = default)
    {
        foreach (var b in bytes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!AsciiPietAllowed.Contains(b))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Loads a Piet program from an ascii-piet text file represented as a byte array.
    /// The byte array is decoded as ASCII text.
    /// </summary>
    /// <param name="bytes">The byte array containing the ASCII-PIET text.</param>
    /// <param name="codelSize">The size of each codel in pixels.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A PietProgram instance representing the parsed ASCII-PIET text.</returns>
    public static PietProgram Parse(byte[] bytes, int codelSize = 1, CancellationToken cancellationToken = default)
    {
        if (bytes is null) throw new ArgumentNullException(nameof(bytes));
        return Parse(bytes.AsSpan(), codelSize, cancellationToken);
    }

    /// <summary>
    /// Loads a Piet program from ascii-piet text represented as bytes.
    /// The bytes are decoded as ASCII text in place; no byte-array copy
    /// is made (the decoded string is the only allocation of the input).
    /// </summary>
    /// <param name="bytes">The bytes containing the ASCII-PIET text.</param>
    /// <param name="codelSize">The size of each codel in pixels.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A PietProgram instance representing the parsed ASCII-PIET text.</returns>
    public static PietProgram Parse(ReadOnlySpan<byte> bytes, int codelSize = 1, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
#if !NETSTANDARD2_0
        var text = Encoding.ASCII.GetString(bytes);
#else
        // Encoding.GetString(ReadOnlySpan<byte>) is not in
        // netstandard2.0; decode manually instead of copying the
        // input to a byte[] first. Bytes above ASCII decode to '?',
        // matching Encoding.ASCII's replacement fallback.
        var chars = new char[bytes.Length];
        for (var i = 0; i < bytes.Length; i++)
            chars[i] = bytes[i] < 0x80 ? (char)bytes[i] : '?';
        var text = new string(chars);
#endif
        var lines = text.Replace("\r", "").Replace("\n", "");
        if (codelSize < 1)
            throw new ArgumentOutOfRangeException(nameof(codelSize), "codelSize is support 1 or over.");
        if (lines.Length == 0)
            throw new InvalidDataException("ascii-piet file is empty");
        return InternalParse(lines, codelSize, cancellationToken);
    }

    /// <summary>
    /// Attempts to load a Piet program from an ascii-piet text file represented as a byte array.
    /// The byte array is decoded as ASCII text.
    /// </summary>
    /// <param name="bytes">The byte array containing the ASCII-PIET text.</param>
    /// <param name="codelSize">The size of each codel in pixels.</param>
    /// <param name="program">The resulting PietProgram instance if parsing is successful.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if parsing is successful; otherwise, false.</returns>
    public static bool TryParse(byte[] bytes, int codelSize,
#if !NETSTANDARD2_0
    [System.Diagnostics.CodeAnalysis.NotNullWhen(true)]
#endif
    out PietProgram program, CancellationToken cancellationToken = default)
    {
        if (bytes is null) throw new ArgumentNullException(nameof(bytes));
        return TryParse(bytes.AsSpan(), codelSize, out program, cancellationToken);
    }

    /// <summary>
    /// Attempts to load a Piet program from ascii-piet text represented as bytes.
    /// The bytes are decoded as ASCII text.
    /// </summary>
    /// <param name="bytes">The bytes containing the ASCII-PIET text.</param>
    /// <param name="codelSize">The size of each codel in pixels.</param>
    /// <param name="program">The resulting PietProgram instance if parsing is successful.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if parsing is successful; otherwise, false.</returns>
    public static bool TryParse(ReadOnlySpan<byte> bytes, int codelSize,
#if !NETSTANDARD2_0
    [System.Diagnostics.CodeAnalysis.NotNullWhen(true)]
#endif
    out PietProgram program, CancellationToken cancellationToken = default)
    {
        program = default!;
        if (codelSize < 1) return false;
        try
        {
            program = Parse(bytes, codelSize, cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Internal method to parse ascii-piet text into a PietProgram instance.
    /// </summary>
    /// <param name="lines">The ASCII-PIET text lines.</param>
    /// <param name="codelSize">The size of each codel in pixels.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A PietProgram instance representing the parsed ASCII-PIET text.</returns>
    /// <exception cref="InvalidDataException">The text contains a character outside the ascii-piet character set.</exception>
    static PietProgram InternalParse(string lines, int codelSize = 1, CancellationToken cancellationToken = default)
    {
        List<List<PietColor>> lineList = [];
        var x = 0;
        var y = 0;
        List<PietColor>? currentLine = null;
        foreach (var ch in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CharToColor.TryGetValue(ch, out var colorInfo))
                throw new InvalidDataException($"Unknown ascii-piet char: '{ch}' (0x{(int)ch:X}) at ({x},{y})");
            if (x == 0) lineList.Add(currentLine = []);
            var (color, isEndOfLine) = colorInfo;
            currentLine!.Add(color);
            if (isEndOfLine)
            {
                x = 0;
                y++;
                currentLine = null;
                continue;
            }
            x++;
        }
        var width = lineList.Max(l => l.Count);
        var height = lineList.Count;
        var codels = lineList.SelectMany(line => line.Concat(Enumerable.Repeat(PietColor.Black, width - line.Count))).ToArray();
        if (codelSize == 1)
            return new PietProgram(width, height, codels);
        {
            var codelWidth = width / codelSize;
            var codelHeight = height / codelSize;
            var colors = new PietColor[codelWidth * codelHeight];
            for (y = 0; y < codelHeight; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (x = 0; x < codelWidth; x++)
                {
                    colors[y * codelWidth + x] = (PietColor)codels[y * codelSize * width + x * codelSize];
                }
            }
            return new PietProgram(codelWidth, codelHeight, colors);
        }
    }
}
