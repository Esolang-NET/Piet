#if !NETSTANDARD2_0
using System.Text;
#endif

namespace Esolang.Piet.Parser;

/// <summary>
/// Parses ascii-piet++ format text into <see cref="PietProgram"/> instances for the Piet++ language.
/// </summary>
/// <remarks>
/// <para>Character-to-color-index mapping:</para>
/// <list type="bullet">
///   <item><description><c>' '</c> (space) → 0 (Black)</description></item>
///   <item><description><c>'0'</c>–<c>'9'</c> → 1–10</description></item>
///   <item><description><c>'a'</c>–<c>'z'</c> → 11–36</description></item>
///   <item><description><c>'A'</c>–<c>'Z'</c> → 37–62</description></item>
///   <item><description><c>'~'</c> → 63 (White)</description></item>
///   <item><description><c>'|'</c>, <c>'@'</c> → end-of-line markers</description></item>
/// </list>
/// <para>Actual newline characters (<c>\r</c>, <c>\n</c>) are ignored and may appear freely.</para>
/// <para>Supported file extensions: <c>.appp</c>, <c>.txt2</c>.</para>
/// </remarks>
public static class AsciiPietPlusPlusParser
{
    /// <summary>The default character used to mark the end of a row.</summary>
    public const char EolMarker = '|';
    /// <summary>An alternate character used to mark the end of a row.</summary>
    public const char AlternateEolMarker = '@';

    static readonly Dictionary<char, int> CharToIndex =
        new[] { (' ', 0) }
        .Concat(Enumerable.Range(0, 10).Select(i => ((char)('0' + i), 1 + i)))
        .Concat(Enumerable.Range(0, 26).Select(i => ((char)('a' + i), 11 + i)))
        .Concat(Enumerable.Range(0, 26).Select(i => ((char)('A' + i), 37 + i)))
        .Append(('~', 63))
        .ToDictionary(t => t.Item1, t => t.Item2);

    static readonly HashSet<char> EolMarkers = [EolMarker, AlternateEolMarker];

    static readonly HashSet<byte> AllowedBytes = [.. CharToIndex.Keys.Select(c => (byte)c).Concat(EolMarkers.Select(c => (byte)c)).Concat([(byte)'\t', (byte)'\r', (byte)'\n'])];

    /// <summary>
    /// Determines whether the given byte array looks like an ascii-piet++ file
    /// (all bytes are in the allowed character set).
    /// </summary>
    public static bool LooksLikeAsciiPietPlusPlus(byte[] bytes, CancellationToken cancellationToken = default)
    {
        if (bytes is null) throw new ArgumentNullException(nameof(bytes));
        return LooksLikeAsciiPietPlusPlus(bytes.AsSpan(), cancellationToken);
    }

    /// <summary>
    /// Determines whether the given bytes look like an ascii-piet++ file
    /// (all bytes are in the allowed character set). The bytes are
    /// scanned in place, without copying.
    /// </summary>
    public static bool LooksLikeAsciiPietPlusPlus(ReadOnlySpan<byte> bytes, CancellationToken cancellationToken = default)
    {
        foreach (var b in bytes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!AllowedBytes.Contains(b)) return false;
        }
        return true;
    }

    /// <summary>
    /// Parses an ascii-piet++ byte array into a <see cref="PietProgram"/>.
    /// </summary>
    /// <param name="bytes">ASCII-encoded ascii-piet++ content.</param>
    /// <param name="codelSize">Codel size (1 or greater).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static PietProgram Parse(byte[] bytes, int codelSize = 1, CancellationToken cancellationToken = default)
    {
        if (bytes is null) throw new ArgumentNullException(nameof(bytes));
        return Parse(bytes.AsSpan(), codelSize, cancellationToken);
    }

    /// <summary>
    /// Parses ascii-piet++ bytes into a <see cref="PietProgram"/>.
    /// The bytes are decoded as ASCII text in place; no byte-array
    /// copy is made.
    /// </summary>
    /// <param name="bytes">ASCII-encoded ascii-piet++ content.</param>
    /// <param name="codelSize">Codel size (1 or greater).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static PietProgram Parse(ReadOnlySpan<byte> bytes, int codelSize = 1, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (codelSize < 1)
            throw new ArgumentOutOfRangeException(nameof(codelSize), "codelSize must be 1 or greater.");
        if (bytes.Length == 0)
            throw new InvalidDataException("ascii-piet++ file is empty.");
#if !NETSTANDARD2_0
        var text = Encoding.ASCII.GetString(bytes).Replace("\r", "").Replace("\n", "");
#else
        // See AsciiPietParser.Parse: no span GetString in
        // netstandard2.0, so decode manually (bytes above ASCII
        // become '?', matching Encoding.ASCII) rather than copying.
        var chars = new char[bytes.Length];
        for (var i = 0; i < bytes.Length; i++)
            chars[i] = bytes[i] < 0x80 ? (char)bytes[i] : '?';
        var text = new string(chars).Replace("\r", "").Replace("\n", "");
#endif
        return InternalParse(text, codelSize, cancellationToken);
    }

    /// <summary>
    /// Attempts to parse an ascii-piet++ byte array into a <see cref="PietProgram"/>.
    /// </summary>
    /// <param name="bytes">ASCII-encoded ascii-piet++ content.</param>
    /// <param name="codelSize">Codel size (1 or greater).</param>
    /// <param name="program">Parsed program when successful.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static bool TryParse(byte[] bytes, int codelSize,
#if !NETSTANDARD2_0
    [System.Diagnostics.CodeAnalysis.NotNullWhen(true)]
#endif
    out PietProgram program,
    CancellationToken cancellationToken = default)
    {
        if (bytes is null) throw new ArgumentNullException(nameof(bytes));
        return TryParse(bytes.AsSpan(), codelSize, out program, cancellationToken);
    }

    /// <summary>
    /// Attempts to parse ascii-piet++ bytes into a <see cref="PietProgram"/>.
    /// </summary>
    /// <param name="bytes">ASCII-encoded ascii-piet++ content.</param>
    /// <param name="codelSize">Codel size (1 or greater).</param>
    /// <param name="program">Parsed program when successful.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static bool TryParse(ReadOnlySpan<byte> bytes, int codelSize,
#if !NETSTANDARD2_0
    [System.Diagnostics.CodeAnalysis.NotNullWhen(true)]
#endif
    out PietProgram program,
    CancellationToken cancellationToken = default)
    {
        program = default!;
        if (bytes.Length == 0 || codelSize < 1) return false;
        try
        {
            program = Parse(bytes, codelSize, cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch { return false; }
    }

    static PietProgram InternalParse(string text, int codelSize, CancellationToken cancellationToken = default)
    {
        var lineList = new List<List<int>>();
        List<int>? currentLine = null;

        foreach (var ch in text)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (EolMarkers.Contains(ch))
            {
                if (currentLine is not null)
                {
                    lineList.Add(currentLine);
                    currentLine = null;
                }
                continue;
            }
            if (!CharToIndex.TryGetValue(ch, out var idx))
                throw new InvalidDataException($"Unknown ascii-piet++ character: '{ch}' (0x{(int)ch:X2})");
            (currentLine ??= []).Add(idx);
        }
        // Flush trailing row without EOL marker
        if (currentLine is { Count: > 0 })
            lineList.Add(currentLine);

        if (lineList.Count == 0)
            throw new InvalidDataException("ascii-piet++ file has no content.");

        var width = lineList.Max(l => l.Count);
        var height = lineList.Count;
        var flat = lineList
            .SelectMany(line => line.Concat(Enumerable.Repeat(0, width - line.Count)))
            .ToArray();

        if (codelSize == 1)
            return new PietProgram(width, height, [.. flat.Select(c => (PietColor)c)]);

        var cw = width / codelSize;
        var codelHeight = height / codelSize;
        var colors = new PietColor[cw * codelHeight];
        for (var y = 0; y < codelHeight; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < cw; x++)
                colors[y * cw + x] = (PietColor)flat[y * codelSize * width + x * codelSize];
        }
        return new PietProgram(cw, codelHeight, colors);
    }
}
