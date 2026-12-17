using Esolang.Piet.Parser;
using Esolang.Processor;
using System.Security.Cryptography;
using System.Text;

namespace Esolang.Piet.Processor;

/// <summary>
/// Why a state token was rejected. The kinds map to distinct error
/// messages so a caller can tell a corrupted token from a version or
/// language mix-up and from a size limit.
/// </summary>
public enum PietStateTokenErrorKind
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
/// A state token was rejected by <see cref="PietStateToken.Decode"/>.
/// The message never contains token content, so it is safe to return
/// to the caller.
/// </summary>
public sealed class PietStateTokenException(
    PietStateTokenErrorKind kind, string message) : Exception(message)
{
    /// <summary>Why the token was rejected.</summary>
    public PietStateTokenErrorKind Kind { get; } = kind;
}

/// <summary>
/// The decoded content of a Piet state token: the source (embedded)
/// or its hash, the language, the resumable interpreter state, the
/// cumulative consumed-input count, whether the input was declared
/// complete, and the program dimensions. The source is always
/// ascii-piet / ascii-piet++ text: a program taken from an image or
/// another original form is stored as converted text (see
/// <see cref="PietStateToken.FormatSource"/>) plus
/// <see cref="Width"/> / <see cref="Height"/>, never as the
/// original form or its codel size. A host that already receives
/// ascii-piet / ascii-piet++ text (the MCP server) stores that
/// text as supplied instead of canonicalizing it; either way the
/// exact stored text is what the source hash binds. Resume execution by passing
/// <see cref="Resume"/> to the
/// <see cref="PietContext(PietProgram, LanguageType, PietResumeState)"/>
/// constructor with the program restored by
/// <see cref="PietStateToken.RestoreProgram"/> (which parses
/// <see cref="Source"/>, or a source matching
/// <see cref="SourceHash"/>, and pads it with black codels to the
/// stored dimensions, because the converted text may trim trailing
/// black columns).
/// </summary>
/// <param name="Source">
/// The embedded converted ascii-piet / ascii-piet++ source text, or
/// <see langword="null"/> for a hash-only token.
/// </param>
/// <param name="Language">The language variant the token was issued for.</param>
/// <param name="SourceHash">
/// The source hash for a hash-only token (see
/// <see cref="PietStateToken.ComputeSourceHash"/>), or
/// <see langword="null"/> when the source is embedded.
/// </param>
/// <param name="Resume">The resumable interpreter state.</param>
/// <param name="InputConsumed">
/// Cumulative input characters consumed up to the captured state.
/// Input itself is not stored in the token; a resuming caller
/// supplies only input beyond this count.
/// </param>
/// <param name="InputClosed">
/// Whether the input was declared complete before the captured
/// state. The declaration is part of the token state: a resuming
/// caller keeps the input closed (reads past the end push nothing)
/// and must not append more input.
/// </param>
/// <param name="Width">Program width in codels.</param>
/// <param name="Height">Program height in codels.</param>
public sealed record PietStateTokenData(
    string? Source,
    LanguageType Language,
    byte[]? SourceHash,
    PietResumeState Resume,
    long InputConsumed,
    bool InputClosed,
    int Width,
    int Height);

/// <summary>
/// Serializes a resumable Piet state to an opaque state-token string
/// and back, so execution can be handed off between calls, processes,
/// or tools (the MCP server and the CLI share this form): the full
/// interpreter state (position, direction pointer, codel chooser,
/// stack including Piet++ parent stacks, cumulative steps and input
/// count, and whether the input was declared complete) plus the
/// program dimensions and the source, or only a source hash,
/// compressed with the smallest of no compression / raw Deflate /
/// Brotli and encoded
/// as base58 so it can be copied as a plain string. The envelope
/// format (magic, format version, language tag, flags, CRC32) is
/// shared with the other Esolang-NET languages; only the payload is
/// Piet-specific. A token is not human-readable and not signed:
/// decoding validates the structure and all state limits as if the
/// token were hand-crafted, and rejects corruption, version
/// mismatch, language mismatch, and limit excess with distinct
/// <see cref="PietStateTokenException"/> messages.
/// </summary>
public static class PietStateToken
{
    /// <summary>Maximum accepted token length in characters.</summary>
    public const int MaxTokenLength = StateTokenFormat.MaxTokenLength;

    /// <summary>Maximum accepted expanded payload size in bytes.</summary>
    public const int MaxPayloadLength = StateTokenFormat.MaxPayloadLength;

    /// <summary>Maximum Piet++ stack nodes in a token.</summary>
    public const int MaxStackNodes = PietStateTokenPayload.MaxStackNodes;

    /// <summary>Maximum total stack elements in a token.</summary>
    public const int MaxStackElements = PietStateTokenPayload.MaxStackElements;

    /// <summary>Maximum Piet++ nesting depth in a token.</summary>
    public const int MaxNestingDepth = PietStateTokenPayload.MaxNestingDepth;

    /// <summary>Maximum Piet++ parent-stack depth in a token.</summary>
    public const int MaxParentDepth = PietStateTokenPayload.MaxParentDepth;

    /// <summary>Source hash length in bytes.</summary>
    public const int SourceHashLength = PietStateTokenPayload.SourceHashLength;

    /// <summary>
    /// Maximum program size in codels (width x height) a token may
    /// carry. Aligned with the embedded-source byte cap: the
    /// converted text of a larger program could still be small when
    /// trailing black is trimmed, so the dimensions need their own
    /// bound before a resuming caller pads the program back out.
    /// </summary>
    public const int MaxProgramCodels = 1_000_000;

    // Validation bounds shared with hosts: an embedded source is at
    // most this many bytes, and cumulative step/input counts leave
    // headroom for one more bounded advance (hosts cap a single
    // advance at these values) without overflowing.
    internal const int MaxSourceLength = 1_000_000;
    internal const long MaxStepsAdvance = 100_000_000;
    internal const long MaxInputAdvance = 65_536;

    // Largest compressed payload a token is issued for. Beyond this
    // the token would be over ~175,000 characters (and base58
    // encoding it disproportionately slow), so issuance is given up
    // instead; embedding less (hash-only source) usually avoids it.
    const int MaxIssuedCompressedLength = 128 * 1024;

    /// <summary>
    /// The source hash stored in hash-only tokens: the first
    /// <see cref="SourceHashLength"/> bytes of SHA-256 over
    /// <c>UTF-8(format name) + 0x00 + UTF-8(source)</c>, where the
    /// format name is <c>ascii-piet</c> or <c>ascii-piet++</c>, so
    /// the hash binds both the source text and its format. Compare
    /// it against <see cref="PietStateTokenData.SourceHash"/> to
    /// verify a source supplied when resuming from a hash-only
    /// token.
    /// </summary>
    /// <param name="source">The source text.</param>
    /// <param name="language">The language variant of the source.</param>
    /// <returns>The truncated source hash.</returns>
    public static byte[] ComputeSourceHash(string source, LanguageType language)
    {
        ArgumentNullException.ThrowIfNull(source);
        ValidateLanguage(language);
        return PietStateTokenPayload.ComputeSourceHash(
            source, language == LanguageType.PietPlusPlus);
    }

    /// <summary>
    /// Encodes a resumable state as a state token. Returns
    /// <see langword="null"/> with
    /// <paramref name="unavailableReason"/> set when issuance is
    /// given up: a Piet++ stack that contains itself, a state over
    /// the token limits (<see cref="MaxStackNodes"/>,
    /// <see cref="MaxStackElements"/>, <see cref="MaxNestingDepth"/>,
    /// <see cref="MaxParentDepth"/>, <see cref="MaxProgramCodels"/>),
    /// or a compressed form too large to encode as a practical token
    /// (embedding only the source hash usually avoids the last one
    /// for large sources). An issued token always decodes within
    /// the same limits.
    /// </summary>
    /// <param name="source">
    /// The converted ascii-piet / ascii-piet++ source text the state
    /// belongs to (see <see cref="FormatSource"/>). For a program
    /// taken from an image or another original form, pass the
    /// converted text here, not the original form: the token stores
    /// no original format or codel size. The text may trim trailing
    /// black columns (the stored dimensions restore them), but every
    /// row before the last non-black row must be represented,
    /// including all-black rows (in ascii-piet++ an all-black row is
    /// a black codel plus the row marker, <c>" |"</c>, not a bare
    /// marker).
    /// </param>
    /// <param name="language">The language variant of the source.</param>
    /// <param name="includeSource">
    /// Whether the token embeds <paramref name="source"/> (resuming
    /// then needs no source) or only its hash (resuming then
    /// requires the same source again).
    /// </param>
    /// <param name="resume">The resumable state to capture.</param>
    /// <param name="inputConsumed">
    /// Cumulative input characters consumed up to
    /// <paramref name="resume"/>.
    /// </param>
    /// <param name="inputClosed">
    /// Whether the input was declared complete. The declaration is
    /// stored in the token: resuming keeps the input closed and
    /// must not append more input.
    /// </param>
    /// <param name="width">Program width in codels.</param>
    /// <param name="height">Program height in codels.</param>
    /// <param name="unavailableReason">
    /// Why no token was issued, or <see langword="null"/> when one
    /// was.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels compression and encoding of a large state.
    /// </param>
    /// <returns>The state token, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="source"/> or <paramref name="resume"/> is
    /// <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The language variant is unknown,
    /// <paramref name="inputConsumed"/> is negative, or
    /// <paramref name="width"/> / <paramref name="height"/> is not
    /// positive.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The language is standard Piet but the state holds nested
    /// stacks or parent stacks, or the state position is outside
    /// the program dimensions.
    /// </exception>
    public static string? Encode(
        string source,
        LanguageType language,
        bool includeSource,
        PietResumeState resume,
        long inputConsumed,
        bool inputClosed,
        int width,
        int height,
        out string? unavailableReason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        unavailableReason = ValidateEncodeArguments(
            language, resume, inputConsumed, width, height);
        // Never issue a token Decode would reject: an embedded
        // source fits the decode-side byte cap.
        if (unavailableReason is null
            && includeSource
            && Encoding.UTF8.GetByteCount(source) > MaxSourceLength)
            unavailableReason = PietStateTokenPayload.TooLargeReason();
        if (unavailableReason is not null)
            return null;

        var pietPlusPlus = language == LanguageType.PietPlusPlus;
        var (payload, reason) = PietStateTokenPayload.Encode(
            source, pietPlusPlus, includeSource, resume, inputConsumed,
            inputClosed, width, height, cancellationToken);
        if (payload is null)
        {
            unavailableReason = reason;
            return null;
        }
        // Never issue a token Decode would reject for expanding
        // beyond the payload cap, however well it compresses, and
        // give up on a compressed form too large for a practical
        // token (see MaxIssuedCompressedLength). The envelope
        // itself (magic, version, language tag, flags, CRC32,
        // smallest-of none/Deflate/Brotli compression, base58) is
        // the shared Esolang.Processor.Abstractions format; only
        // the payload above is Piet-specific.
        if (payload.Length > MaxPayloadLength)
        {
            unavailableReason = PietStateTokenPayload.TooLargeReason();
            return null;
        }
        var envelope = StateTokenFormat.EncodeEnvelope(
            StateTokenLanguage.Piet, includeSource, payload,
            cancellationToken);
        if (envelope.Length - StateTokenFormat.EnvelopeOverhead
            > MaxIssuedCompressedLength)
        {
            unavailableReason = PietStateTokenPayload.TooLargeReason();
            return null;
        }
        unavailableReason = null;
        return StateTokenBase58.Encode(envelope, cancellationToken);
    }

    /// <summary>
    /// Encodes a resumable state as a state token, taking the
    /// program in parsed form: the token stores the converted
    /// ascii-piet / ascii-piet++ text of <paramref name="program"/>
    /// (see <see cref="FormatSource"/>) plus its dimensions, so a
    /// program taken from an image or another original form resumes
    /// without the original form or its codel size. Otherwise as
    /// <see cref="Encode(string, LanguageType, bool, PietResumeState, long, bool, int, int, out string, CancellationToken)"/>.
    /// </summary>
    /// <param name="program">The parsed program the state belongs to.</param>
    /// <param name="language">The language variant of the program.</param>
    /// <param name="includeSource">
    /// Whether the token embeds the converted source text or only
    /// its hash (resuming then requires the same converted text
    /// again, as produced by <see cref="FormatSource"/>).
    /// </param>
    /// <param name="resume">The resumable state to capture.</param>
    /// <param name="inputConsumed">
    /// Cumulative input characters consumed up to
    /// <paramref name="resume"/>.
    /// </param>
    /// <param name="inputClosed">
    /// Whether the input was declared complete; stored in the
    /// token, so resuming must not append more input.
    /// </param>
    /// <param name="unavailableReason">
    /// Why no token was issued, or <see langword="null"/> when one
    /// was.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels compression and encoding of a large state.
    /// </param>
    /// <returns>The state token, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="program"/> or <paramref name="resume"/> is
    /// <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The language variant is unknown,
    /// <paramref name="inputConsumed"/> is negative, the program
    /// dimensions are not positive, or a codel color is outside the
    /// language's range.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The language is standard Piet but the state holds nested
    /// stacks or parent stacks, the state position is outside the
    /// program, or the codel count does not match the dimensions.
    /// </exception>
    public static string? Encode(
        PietProgram program,
        LanguageType language,
        bool includeSource,
        PietResumeState resume,
        long inputConsumed,
        bool inputClosed,
        out string? unavailableReason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(program);
        // Validate (and give up on over-limit states) before
        // formatting, so a huge program is not converted to text
        // only to be rejected.
        unavailableReason = ValidateEncodeArguments(
            language, resume, inputConsumed,
            program.Width, program.Height);
        if (unavailableReason is not null)
            return null;
        return Encode(
            FormatSource(program, language), language, includeSource,
            resume, inputConsumed, inputClosed,
            program.Width, program.Height,
            out unavailableReason, cancellationToken);
    }

    // Shared Encode argument validation: throws for caller errors,
    // and returns the unavailable reason (instead of issuing a
    // token Decode would reject) when cumulative counts leave no
    // headroom for one more bounded advance or the program exceeds
    // the codel cap. Null when issuance may proceed.
    static string? ValidateEncodeArguments(
        LanguageType language,
        PietResumeState resume,
        long inputConsumed,
        int width,
        int height)
    {
        ArgumentNullException.ThrowIfNull(resume);
        ValidateLanguage(language);
        if (inputConsumed < 0)
            throw new ArgumentOutOfRangeException(
                nameof(inputConsumed), inputConsumed,
                "Input count must not be negative.");
        if (width < 1)
            throw new ArgumentOutOfRangeException(
                nameof(width), width,
                "Program width must be positive.");
        if (height < 1)
            throw new ArgumentOutOfRangeException(
                nameof(height), height,
                "Program height must be positive.");
        if (resume.X >= width || resume.Y >= height)
            throw new ArgumentException(
                "The state position is outside the program dimensions.",
                nameof(resume));
        return resume.Steps > long.MaxValue - MaxStepsAdvance
            || inputConsumed > long.MaxValue - MaxInputAdvance
            || (long)width * height > MaxProgramCodels
            ? PietStateTokenPayload.TooLargeReason()
            : null;
    }

    /// <summary>
    /// Converts a parsed program to the ascii-piet / ascii-piet++
    /// text form state tokens store as their source. Trailing black
    /// columns are trimmed (the dimensions stored alongside restore
    /// them), but every row is represented, including all-black
    /// rows: in ascii-piet++ an all-black row is written as a black
    /// codel plus the row marker (<c>" |"</c>), where
    /// <see cref="AsciiPietPlusPlusFormatter"/> alone would emit a
    /// bare marker that re-parsing drops, shifting the rows below
    /// it. Use this same conversion to supply the source again when
    /// resuming from a hash-only token.
    /// </summary>
    /// <param name="program">The parsed program to convert.</param>
    /// <param name="language">The language variant of the program.</param>
    /// <returns>The converted source text.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="program"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The language variant is unknown, or a codel color is outside
    /// the language's range.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The codel count does not match the dimensions.
    /// </exception>
    public static string FormatSource(
        PietProgram program, LanguageType language)
    {
        ArgumentNullException.ThrowIfNull(program);
        ValidateLanguage(language);
        if (language == LanguageType.Piet)
            return AsciiPietFormatter.Format(program);
        var text = AsciiPietPlusPlusFormatter.Format(program);
        // Give every all-black row (a bare row marker) a black
        // codel, so re-parsing keeps the row instead of dropping
        // it as an empty segment between markers.
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch == AsciiPietPlusPlusParser.EolMarker
                && (builder.Length == 0
                    || builder[^1] == AsciiPietPlusPlusParser.EolMarker))
                builder.Append(' ');
            builder.Append(ch);
        }
        return builder.ToString();
    }

    /// <summary>
    /// Pads a parsed program with black codels on the right and
    /// bottom to the given dimensions, restoring the trailing black
    /// columns and rows the converted source text trimmed. A
    /// program already at the dimensions is returned as-is.
    /// </summary>
    /// <param name="program">The parsed program to pad.</param>
    /// <param name="width">Target width in codels.</param>
    /// <param name="height">Target height in codels.</param>
    /// <returns>The padded program.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="program"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="width"/> / <paramref name="height"/> is not
    /// positive.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The program is wider or taller than the target dimensions,
    /// its codel count does not match its dimensions, or the target
    /// rectangle is too large to allocate.
    /// </exception>
    public static PietProgram ExpandProgram(
        PietProgram program, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(program);
        if (width < 1)
            throw new ArgumentOutOfRangeException(
                nameof(width), width,
                "Program width must be positive.");
        if (height < 1)
            throw new ArgumentOutOfRangeException(
                nameof(height), height,
                "Program height must be positive.");
        if (program.Width < 0 || program.Height < 0)
            throw new ArgumentException(
                "The program dimensions must not be negative.",
                nameof(program));
        if (program.Width > width || program.Height > height)
            throw new ArgumentException(
                "The program dimensions exceed the target dimensions.",
                nameof(program));
        if (program.Codels.Count != (long)program.Width * program.Height)
            throw new ArgumentException(
                "The program codel count does not match its dimensions.",
                nameof(program));
        if (program.Width == width && program.Height == height)
            return program;
        if ((long)width * height > Array.MaxLength)
            throw new ArgumentException(
                "The target dimensions are too large.");
        var codels = new PietColor[width * height];
        for (var y = 0; y < program.Height; y++)
        {
            for (var x = 0; x < program.Width; x++)
                codels[y * width + x] = program[x, y];
        }
        return new PietProgram(width, height, codels);
    }

    /// <summary>
    /// Restores the program a decoded token belongs to: parses the
    /// embedded converted source text (or
    /// <paramref name="source"/> for a hash-only token, checked
    /// against the stored hash) at codel size 1 and pads it with
    /// black codels to the token's dimensions. The original form
    /// and codel size are never needed.
    /// </summary>
    /// <param name="data">The decoded token content.</param>
    /// <param name="source">
    /// The converted source text, required for a hash-only token
    /// and checked for equality when also supplied with an
    /// embedded source.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels parsing of a large source.
    /// </param>
    /// <returns>The restored program.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="data"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The token's language variant is unknown, or its dimensions
    /// are not positive.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="source"/> is missing for a hash-only token,
    /// or does not match the token's source or source hash.
    /// </exception>
    /// <exception cref="PietStateTokenException">
    /// The source does not parse as the token's format, or parses
    /// wider or taller than the token's dimensions.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was cancelled.
    /// </exception>
    public static PietProgram RestoreProgram(
        PietStateTokenData data,
        string? source = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        ValidateLanguage(data.Language);
        if (data.Width < 1)
            throw new ArgumentOutOfRangeException(
                nameof(data), data.Width,
                "Token program width must be positive.");
        if (data.Height < 1)
            throw new ArgumentOutOfRangeException(
                nameof(data), data.Height,
                "Token program height must be positive.");
        string effectiveSource;
        if (data.Source is { } embeddedSource)
        {
            if (source is not null && source != embeddedSource)
                throw new ArgumentException(
                    "The source does not match the source embedded in the state token.",
                    nameof(source));
            effectiveSource = embeddedSource;
        }
        else
        {
            if (source is null)
                throw new ArgumentException(
                    "The source is required to restore a hash-only state token.",
                    nameof(source));
            var hash = ComputeSourceHash(source, data.Language);
            if (!hash.AsSpan().SequenceEqual(data.SourceHash))
                throw new ArgumentException(
                    "The source does not match the state token's source hash.",
                    nameof(source));
            effectiveSource = source;
        }

        // Bound the expanded rectangle before parsing: the parsers
        // pad every row to the widest row, so a short source with
        // one long row and many short rows would otherwise expand
        // far beyond the token dimensions (and the codel cap)
        // before the dimension check below could reject it.
        if (!SourceFitsDimensions(
                effectiveSource,
                data.Language == LanguageType.PietPlusPlus,
                data.Width, data.Height))
            throw new PietStateTokenException(
                PietStateTokenErrorKind.Malformed,
                "The state token source dimensions exceed the token dimensions.");

        PietProgram program;
        try
        {
            if (effectiveSource.Any(static c => c > 0x7F))
                throw new InvalidDataException(
                    "The source is not ASCII text.");
            var bytes = Encoding.ASCII.GetBytes(effectiveSource);
            program = data.Language == LanguageType.PietPlusPlus
                ? AsciiPietPlusPlusParser.Parse(bytes, codelSize: 1, cancellationToken)
                : AsciiPietParser.Parse(bytes, codelSize: 1, cancellationToken);
        }
        catch (Exception ex)
            when (ex is InvalidDataException or ArgumentException)
        {
            throw new PietStateTokenException(
                PietStateTokenErrorKind.Malformed,
                "The state token source does not parse as its format.");
        }
        // The pre-parse dimension bound guarantees the parsed
        // program fits; ExpandProgram pads it to the token size.
        return ExpandProgram(program, data.Width, data.Height);
    }

    // Whether the ascii-piet / ascii-piet++ text parses to a
    // rectangle no wider or taller than the given dimensions,
    // computed in one pass without allocating the rectangle. Row
    // splitting mirrors the parsers: standard Piet rows end at an
    // end-of-line codel (the marker is itself a codel), Piet++ rows
    // end at '|' / '@' and empty segments produce no row. An
    // unknown character defers to the parser, which rejects it
    // before padding, so it cannot reintroduce the expansion.
    static bool SourceFitsDimensions(
        string source, bool pietPlusPlus, int width, int height)
    {
        long rows = 0;
        long current = 0;
        foreach (var ch in source)
        {
            if (ch is '\r' or '\n')
                continue;
            if (pietPlusPlus)
            {
                if (ch is '|' or '@')
                {
                    if (current > 0)
                    {
                        rows++;
                        if (rows > height)
                            return false;
                        current = 0;
                    }
                    continue;
                }
                if (!IsAsciiPietPlusPlusCodel(ch))
                    return true;
                current++;
                if (current > width)
                    return false;
            }
            else
            {
                if (!IsAsciiPietCodel(ch, out var isEndOfLine))
                    return true;
                if (current == 0)
                {
                    rows++;
                    if (rows > height)
                        return false;
                }
                current++;
                if (current > width)
                    return false;
                if (isEndOfLine)
                    current = 0;
            }
        }
        return !pietPlusPlus || current == 0 || rows < height;
    }

    static bool IsAsciiPietCodel(char ch, out bool isEndOfLine)
    {
        // Mirrors AsciiPietParser's character table.
        isEndOfLine = ch is '@' or '_' or >= 'A' and <= 'F'
            or >= 'I' and <= 'N' or >= 'Q' and <= 'V';
        return isEndOfLine
            || ch is ' ' or '?' or >= 'a' and <= 'f'
            or >= 'i' and <= 'n' or >= 'q' and <= 'v';
    }

    static bool IsAsciiPietPlusPlusCodel(char ch)
        // Mirrors AsciiPietPlusPlusParser's character table.
        => ch is ' ' or '~' or >= '0' and <= '9'
            or >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    /// <summary>
    /// Decodes and validates a state token, including that the
    /// position lies within the stored program dimensions. Restore
    /// the program with <see cref="RestoreProgram"/>.
    /// </summary>
    /// <param name="token">The state token string.</param>
    /// <param name="cancellationToken">
    /// Cancels the base58 conversion of a long token.
    /// </param>
    /// <returns>The decoded token content.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="token"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="PietStateTokenException">
    /// The token is malformed, of an unsupported version, for a
    /// different language, or beyond a size limit.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was cancelled.
    /// </exception>
    public static PietStateTokenData Decode(
        string token, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(token);
        if (!StateTokenFormat.TryDecode(
                token, StateTokenLanguage.Piet,
                out var payload, out var includeSource,
                out var actualLanguage, out var error,
                cancellationToken))
            throw EnvelopeError(token, actualLanguage, error);
        var data = PietStateTokenPayload.Decode(
            includeSource, payload, cancellationToken);
        return new PietStateTokenData(
            data.Source,
            data.PietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet,
            data.SourceHash,
            data.Resume,
            data.InputConsumed,
            data.InputClosed,
            data.Width,
            data.Height);
    }

    static void ValidateLanguage(LanguageType language)
    {
        if (language is not (LanguageType.Piet or LanguageType.PietPlusPlus))
            throw new ArgumentOutOfRangeException(
                nameof(language), language, "Unknown language variant.");
    }

    // Maps the shared envelope decoder's error to the Piet
    // exception kinds, keeping the distinct caller-safe messages
    // for corruption, version mismatch, language mismatch, and
    // limit excess. The message never contains token content.
    static PietStateTokenException EnvelopeError(
        string token, StateTokenLanguage actualLanguage,
        StateTokenError error)
        => error switch
        {
            StateTokenError.VersionMismatch => new(
                PietStateTokenErrorKind.VersionMismatch,
                "The state token uses an unsupported format version."),
            StateTokenError.LanguageMismatch => new(
                PietStateTokenErrorKind.LanguageMismatch,
                $"The state token is for {LanguageName(actualLanguage)}, not Piet."),
            StateTokenError.LimitExceeded => new(
                PietStateTokenErrorKind.LimitExceeded,
                token.Length > MaxTokenLength
                    ? $"The state token exceeds the maximum length of {MaxTokenLength} characters."
                    : "The state token expands beyond the maximum state size."),
            _ => new(
                PietStateTokenErrorKind.Malformed,
                "The state token is malformed or corrupted."),
        };

    static string LanguageName(StateTokenLanguage language) => language switch
    {
        StateTokenLanguage.Brainfuck => "Brainfuck",
        StateTokenLanguage.Funge => "Funge",
        _ => "a different language",
    };
}

/// <summary>
/// The decoded Piet state-token payload: the source (embedded) or
/// its hash, the format, the resumable interpreter state, the
/// cumulative consumed-input count, whether the input was declared
/// complete, and the program dimensions.
/// </summary>
sealed record PietTokenData(
    string? Source,
    bool PietPlusPlus,
    byte[]? SourceHash,
    PietResumeState Resume,
    long InputConsumed,
    bool InputClosed,
    int Width,
    int Height);

/// <summary>
/// The Piet state-token payload layout (format version 1), behind
/// the public <see cref="PietStateToken"/> facade:
/// <c>format tag (0 = ascii-piet, 1 = ascii-piet++), source string
/// or 16-byte source hash, width, height, x, y, dp, cc, steps,
/// inputConsumed, inputClosed (0 or 1), stack</c>. The source is
/// converted ascii-piet / ascii-piet++ text; the dimensions restore
/// the trailing black columns that text trims, so neither the
/// original form nor a codel size is stored. The hash is the first
/// 16 bytes of SHA-256 over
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
        var format = pietPlusPlus ? "ascii-piet++" : "ascii-piet";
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
        long inputConsumed,
        bool inputClosed,
        int width,
        int height,
        CancellationToken cancellationToken = default)
    {
        var writer = new StateTokenPayloadWriter();
        writer.WriteUnsigned(pietPlusPlus ? 1UL : 0UL);
        if (includeSource)
            writer.WriteString(source);
        else
            writer.WriteRawBytes(ComputeSourceHash(source, pietPlusPlus));
        writer.WriteUnsigned((ulong)width);
        writer.WriteUnsigned((ulong)height);
        writer.WriteUnsigned((ulong)resume.X);
        writer.WriteUnsigned((ulong)resume.Y);
        writer.WriteUnsigned((ulong)resume.DirectionPointer);
        writer.WriteUnsigned((ulong)resume.CodelChooser);
        writer.WriteUnsigned((ulong)resume.Steps);
        writer.WriteUnsigned((ulong)inputConsumed);
        writer.WriteUnsigned(inputClosed ? 1UL : 0UL);

        var unavailable = pietPlusPlus
            ? WriteGraphStack(writer, resume, cancellationToken)
            : WriteStandardStack(writer, resume, cancellationToken);
        return unavailable is null
            ? (writer.ToArray(), null)
            : (null, unavailable);
    }

    static string? WriteStandardStack(
        StateTokenPayloadWriter writer, PietResumeState resume,
        CancellationToken cancellationToken)
    {
        if (resume.ParentStacks.Count > 0
            || resume.Stack.Values.Any(static value => value.IsStack))
            throw new ArgumentException(
                "A standard Piet state must not hold nested stacks or parent stacks.",
                nameof(resume));
        if (resume.Stack.Values.Count > MaxStackElements)
            return TooLargeReason();
        writer.WriteUnsigned((ulong)resume.Stack.Values.Count);
        var index = 0;
        foreach (var value in resume.Stack.Values)
        {
            if ((index++ & 0x3FF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            writer.WriteSigned(value.IntValue);
        }
        return null;
    }

    static string? WriteGraphStack(
        StateTokenPayloadWriter writer, PietResumeState resume,
        CancellationToken cancellationToken)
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
        long iterations = 0;
        foreach (var root in resume.ParentStacks.Append(resume.Stack))
        {
            if (indices.ContainsKey(root))
                continue;
            pending.Push((root, false));
            while (pending.Count > 0)
            {
                if ((iterations++ & 0x3FF) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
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
           "issued for this state.";

    internal static string TooLargeReason()
        => "The interpreter state is too large to issue as a state token. " +
           "Embedding only the source hash instead of the source may " +
           "avoid this for a large source.";

    /// <summary>
    /// Decodes and validates a payload. Throws
    /// <see cref="PietStateTokenException"/> on any rejection,
    /// including a position outside the stored dimensions.
    /// </summary>
    public static PietTokenData Decode(
        bool includeSource, byte[] payload,
        CancellationToken cancellationToken = default)
    {
        var reader = new StateTokenPayloadReader(payload);
        var formatTag = ReadUnsigned(reader);
        if (formatTag > 1)
            throw Malformed("The state token contains an unknown format tag.");
        var pietPlusPlus = formatTag == 1;
        var source = includeSource
            ? ReadSourceString(reader)
            : null;
        var sourceHash = includeSource
            ? null
            : ReadRawBytes(reader, SourceHashLength);

        var width = ReadDimension(reader, "width");
        var height = ReadDimension(reader, "height");
        if ((long)width * height > PietStateToken.MaxProgramCodels)
            throw Limit("The state token program dimensions exceed the maximum size.");
        var x = ReadPosition(reader, "x");
        if (x >= width)
            throw Malformed("The state token position is outside the program dimensions.");
        var y = ReadPosition(reader, "y");
        if (y >= height)
            throw Malformed("The state token position is outside the program dimensions.");
        var directionPointer = ReadUnsigned(reader);
        if (directionPointer > 3)
            throw Malformed("The state token contains an out-of-range direction pointer.");
        var codelChooser = ReadUnsigned(reader);
        if (codelChooser > 1)
            throw Malformed("The state token contains an out-of-range codel chooser.");
        var steps = ReadUnsigned(reader);
        if (steps > (ulong)(long.MaxValue - PietStateToken.MaxStepsAdvance))
            throw Limit("The state token step count exceeds the maximum.");
        var inputConsumed = ReadUnsigned(reader);
        if (inputConsumed > (ulong)(long.MaxValue - PietStateToken.MaxInputAdvance))
            throw Limit("The state token input count exceeds the maximum.");
        var inputClosed = ReadUnsigned(reader);
        if (inputClosed > 1)
            throw Malformed("The state token contains an unknown input-closed flag.");

        var resume = pietPlusPlus
            ? ReadGraphStack(reader, x, y, (int)directionPointer, (int)codelChooser, (long)steps, cancellationToken)
            : ReadStandardStack(reader, x, y, (int)directionPointer, (int)codelChooser, (long)steps, cancellationToken);
        if (!reader.AtEnd)
            throw Malformed("The state token payload has trailing bytes.");
        return new PietTokenData(
            source, pietPlusPlus, sourceHash, resume, (long)inputConsumed,
            inputClosed == 1, width, height);
    }

    static int ReadDimension(StateTokenPayloadReader reader, string axis)
    {
        var value = ReadUnsigned(reader);
        if (value == 0)
            throw Malformed($"The state token contains a zero program {axis}.");
        if (value > PietStateToken.MaxProgramCodels)
            throw Limit("The state token program dimensions exceed the maximum size.");
        return (int)value;
    }

    static int ReadPosition(StateTokenPayloadReader reader, string axis)
    {
        var value = ReadUnsigned(reader);
        if (value > int.MaxValue)
            throw Malformed($"The state token contains an out-of-range {axis} position.");
        return (int)value;
    }

    static PietResumeState ReadStandardStack(
        StateTokenPayloadReader reader,
        int x, int y, int directionPointer, int codelChooser, long steps,
        CancellationToken cancellationToken)
    {
        var count = ReadUnsigned(reader);
        if (count > MaxStackElements)
            throw Limit("The state token stack exceeds the maximum size.");
        if (count > (ulong)reader.Remaining)
            throw Malformed("The state token payload is truncated.");
        var values = new List<PietResumeValue>((int)count);
        for (var i = 0UL; i < count; i++)
        {
            if ((i & 0x3FF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            values.Add(new PietResumeValue(ReadStackInt(reader)));
        }
        return new PietResumeState(
            x, y, directionPointer, codelChooser, steps,
            new PietResumeStack(values));
    }

    static PietResumeState ReadGraphStack(
        StateTokenPayloadReader reader,
        int x, int y, int directionPointer, int codelChooser, long steps,
        CancellationToken cancellationToken)
    {
        var nodeCount = ReadUnsigned(reader);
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
            cancellationToken.ThrowIfCancellationRequested();
            var count = ReadUnsigned(reader);
            if (count > (ulong)(MaxStackElements - totalElements))
                throw Limit("The state token stack exceeds the maximum size.");
            totalElements += (long)count;
            // Every element takes at least two bytes (tag plus value),
            // so a larger count cannot fit the remaining payload.
            if (count > (ulong)(reader.Remaining / 2))
                throw Malformed("The state token payload is truncated.");
            for (var i = 0UL; i < count; i++)
            {
                if ((i & 0x3FF) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                var tag = ReadUnsigned(reader);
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
        var parentCount = ReadUnsigned(reader);
        if (parentCount > MaxParentDepth)
            throw Limit("The state token parent depth exceeds the maximum.");
        if (parentCount > (ulong)reader.Remaining)
            throw Malformed("The state token payload is truncated.");
        var parents = new List<PietResumeStack>((int)parentCount);
        for (var i = 0UL; i < parentCount; i++)
            parents.Add(nodes[ReadNodeIndex(reader, nodes.Length)]);

        ValidateGraph(nodes, current, parents, cancellationToken);
        return new PietResumeState(
            x, y, directionPointer, codelChooser, steps, current, parents);
    }

    static int ReadNodeIndex(StateTokenPayloadReader reader, int nodeCount)
    {
        var index = ReadUnsigned(reader);
        if (index >= (ulong)nodeCount)
            throw Malformed("The state token contains an out-of-range stack reference.");
        return (int)index;
    }

    static int ReadStackInt(StateTokenPayloadReader reader)
    {
        var value = ReadSigned(reader);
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
        List<PietResumeStack> parents,
        CancellationToken cancellationToken)
    {
        var depths = new Dictionary<PietResumeStack, int>();
        var visiting = new HashSet<PietResumeStack>();
        var pending = new Stack<(PietResumeStack Node, bool Finish)>();
        long iterations = 0;
        foreach (var root in parents.Append(current))
        {
            if (depths.ContainsKey(root))
                continue;
            pending.Push((root, false));
            while (pending.Count > 0)
            {
                if ((iterations++ & 0x3FF) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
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

    // Throwing adapters over the shared payload reader: the
    // primitive encodings and their validation (canonical varints,
    // strict UTF-8, lengths bounded by the remaining payload) come
    // from Esolang.Processor.Abstractions; only the mapping to
    // PietStateTokenException kinds/messages is Piet's.
    static ulong ReadUnsigned(StateTokenPayloadReader reader)
        => reader.TryReadUnsigned(out var value)
            ? value
            : throw Malformed(
                "The state token payload is truncated or contains an invalid integer.");

    static long ReadSigned(StateTokenPayloadReader reader)
        => reader.TryReadSigned(out var value)
            ? value
            : throw Malformed(
                "The state token payload is truncated or contains an invalid integer.");

    static string ReadSourceString(StateTokenPayloadReader reader)
    {
        if (reader.TryReadString(
                PietStateToken.MaxSourceLength, out var value, out var error))
            return value;
        throw error == StateTokenError.LimitExceeded
            ? Limit("The state token contains a string beyond the maximum length.")
            : Malformed("The state token payload is truncated or contains an invalid string.");
    }

    static byte[] ReadRawBytes(StateTokenPayloadReader reader, int count)
        => reader.TryReadRawBytes(count, out var value)
            ? value
            : throw Malformed("The state token payload is truncated.");

    static PietStateTokenException Malformed(string message)
        => new(PietStateTokenErrorKind.Malformed, message);

    static PietStateTokenException Limit(string message)
        => new(PietStateTokenErrorKind.LimitExceeded, message);
}
