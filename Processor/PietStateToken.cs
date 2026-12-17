using Esolang.Piet.Parser;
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
/// or its hash, the language, the resumable interpreter state, and
/// the cumulative consumed-input count. Resume execution by passing
/// <see cref="Resume"/> to the
/// <see cref="PietContext(PietProgram, LanguageType, PietResumeState)"/>
/// constructor with the program parsed from <see cref="Source"/>
/// (or from a source matching <see cref="SourceHash"/>).
/// </summary>
/// <param name="Source">
/// The embedded source text, or <see langword="null"/> for a
/// hash-only token.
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
public sealed record PietStateTokenData(
    string? Source,
    LanguageType Language,
    byte[]? SourceHash,
    PietResumeState Resume,
    long InputConsumed);

/// <summary>
/// Serializes a resumable Piet state to an opaque state-token string
/// and back, so execution can be handed off between calls, processes,
/// or tools (the MCP server and the CLI share this form): the full
/// interpreter state (position, direction pointer, codel chooser,
/// stack including Piet++ parent stacks, cumulative steps and input
/// count) plus the source, or only a source hash, compressed with
/// the smallest of no compression / raw Deflate / Brotli and encoded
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
    public const int MaxTokenLength = StateTokenEnvelope.MaxTokenLength;

    /// <summary>Maximum accepted expanded payload size in bytes.</summary>
    public const int MaxPayloadLength = StateTokenEnvelope.MaxPayloadLength;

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

    // Validation bounds shared with hosts: an embedded source is at
    // most this many bytes, and cumulative step/input counts leave
    // headroom for one more bounded advance (hosts cap a single
    // advance at these values) without overflowing.
    internal const int MaxSourceLength = 1_000_000;
    internal const long MaxStepsAdvance = 100_000_000;
    internal const long MaxInputAdvance = 65_536;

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
    /// <see cref="MaxParentDepth"/>), or a compressed form too large
    /// to encode as a practical token (embedding only the source
    /// hash usually avoids the last one for large sources). An
    /// issued token always decodes within the same limits.
    /// </summary>
    /// <param name="source">The source text the state belongs to.</param>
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
    /// <paramref name="inputConsumed"/> is negative.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The language is standard Piet but the state holds nested
    /// stacks or parent stacks.
    /// </exception>
    public static string? Encode(
        string source,
        LanguageType language,
        bool includeSource,
        PietResumeState resume,
        long inputConsumed,
        out string? unavailableReason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(resume);
        ValidateLanguage(language);
        if (inputConsumed < 0)
            throw new ArgumentOutOfRangeException(
                nameof(inputConsumed), inputConsumed,
                "Input count must not be negative.");
        // Never issue a token Decode would reject: cumulative counts
        // keep headroom for one more bounded advance, and an
        // embedded source fits the decode-side byte cap.
        if (resume.Steps > long.MaxValue - MaxStepsAdvance
            || inputConsumed > long.MaxValue - MaxInputAdvance
            || includeSource
                && Encoding.UTF8.GetByteCount(source) > MaxSourceLength)
        {
            unavailableReason = PietStateTokenPayload.TooLargeReason();
            return null;
        }

        var pietPlusPlus = language == LanguageType.PietPlusPlus;
        var (payload, reason) = PietStateTokenPayload.Encode(
            source, pietPlusPlus, includeSource, resume, inputConsumed,
            cancellationToken);
        if (payload is null)
        {
            unavailableReason = reason;
            return null;
        }
        var token = StateTokenEnvelope.Encode(
            StateTokenEnvelope.PietLanguageTag, includeSource, payload,
            cancellationToken);
        unavailableReason = token is null
            ? PietStateTokenPayload.TooLargeReason()
            : null;
        return token;
    }

    /// <summary>
    /// Decodes and validates a state token. The position is
    /// additionally checked against the program by the caller once
    /// the source is resolved (the
    /// <see cref="PietContext(PietProgram, LanguageType, PietResumeState)"/>
    /// constructor also validates it).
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
        var (includeSource, payload) = StateTokenEnvelope.Decode(
            token, StateTokenEnvelope.PietLanguageTag, cancellationToken);
        var data = PietStateTokenPayload.Decode(
            includeSource, payload, cancellationToken);
        return new PietStateTokenData(
            data.Source,
            data.PietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet,
            data.SourceHash,
            data.Resume,
            data.InputConsumed);
    }

    static void ValidateLanguage(LanguageType language)
    {
        if (language is not (LanguageType.Piet or LanguageType.PietPlusPlus))
            throw new ArgumentOutOfRangeException(
                nameof(language), language, "Unknown language variant.");
    }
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
/// The Piet state-token payload layout (format version 1), behind
/// the public <see cref="PietStateToken"/> facade:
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
        CancellationToken cancellationToken = default)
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
    /// <see cref="PietStateTokenException"/> on any rejection; the
    /// position is additionally checked against the program by the
    /// caller once the source is resolved.
    /// </summary>
    public static PietTokenData Decode(
        bool includeSource, byte[] payload,
        CancellationToken cancellationToken = default)
    {
        var reader = new StateTokenPayloadReader(payload);
        var formatTag = reader.ReadUnsigned();
        if (formatTag > 1)
            throw Malformed("The state token contains an unknown format tag.");
        var pietPlusPlus = formatTag == 1;
        var source = includeSource
            ? reader.ReadString(PietStateToken.MaxSourceLength)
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
        if (steps > (ulong)(long.MaxValue - PietStateToken.MaxStepsAdvance))
            throw Limit("The state token step count exceeds the maximum.");
        var inputConsumed = reader.ReadUnsigned();
        if (inputConsumed > (ulong)(long.MaxValue - PietStateToken.MaxInputAdvance))
            throw Limit("The state token input count exceeds the maximum.");

        var resume = pietPlusPlus
            ? ReadGraphStack(reader, x, y, (int)directionPointer, (int)codelChooser, (long)steps, cancellationToken)
            : ReadStandardStack(reader, x, y, (int)directionPointer, (int)codelChooser, (long)steps, cancellationToken);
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
        int x, int y, int directionPointer, int codelChooser, long steps,
        CancellationToken cancellationToken)
    {
        var count = reader.ReadUnsigned();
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
            cancellationToken.ThrowIfCancellationRequested();
            var count = reader.ReadUnsigned();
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

        ValidateGraph(nodes, current, parents, cancellationToken);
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

    static PietStateTokenException Malformed(string message)
        => new(PietStateTokenErrorKind.Malformed, message);

    static PietStateTokenException Limit(string message)
        => new(PietStateTokenErrorKind.LimitExceeded, message);
}
