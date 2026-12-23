using Esolang.Piet.Parser;
using Esolang.Piet.Processor;
using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Esolang.Piet.Interpreter.Step;

/// <summary>
/// The JSON form of a Piet state token, as written by
/// <c>dotnet-piet state</c> and returned in the <c>state</c> field of
/// the MCP <c>piet_state</c> result. The shape is the envelope shared
/// with the other Esolang-NET languages, duplicated here rather than
/// in the shared abstractions: short (one- or two-character) keys,
/// because the form is meant to be compact and machine-read rather
/// than human-read, and <see langword="null"/> / <see langword="false"/>
/// / zero values are omitted, so an absent key reads as its default
/// (documented per property). The form can be turned back into a
/// token with an embedded source through the CLI
/// (<c>dotnet-piet state --from-json</c>); there is no MCP
/// reverse tool.
/// </summary>
/// <param name="FormatVersion">State JSON format version (<c>v</c>); always 1.</param>
/// <param name="Language">
/// Language tag (<c>lg</c>): the shared state-token language number,
/// 2 for Piet (Brainfuck 1, Piet 2, Funge 3, Whitespace 4).
/// </param>
/// <param name="Source">
/// Embedded ascii-piet / ascii-piet++ source text (<c>sr</c>), or
/// <see langword="null"/> (omitted) for a hash-only token.
/// </param>
/// <param name="SourceHash">
/// Source hash as lowercase hex (<c>sh</c>) for a hash-only token, or
/// <see langword="null"/> (omitted) when the source is embedded.
/// </param>
/// <param name="Syntax">
/// Source format (<c>sy</c>) in the same spelling the MCP
/// <c>format</c> argument takes: <c>"ascii-piet++"</c> for the Piet++
/// language, omitted for standard Piet (the <c>"ascii-piet"</c>
/// default). Piet has no custom-alphabet option, so the envelope's
/// <c>cu</c> key never appears here.
/// </param>
/// <param name="Width">Program width in codels (<c>wd</c>).</param>
/// <param name="Height">Program height in codels (<c>ht</c>).</param>
/// <param name="Steps">
/// Cumulative completed steps (<c>st</c>), hoisted to the envelope
/// and not repeated inside <paramref name="State"/>; omitted when
/// zero.
/// </param>
/// <param name="InputConsumed">
/// Cumulative input characters consumed (<c>ic</c>); omitted when
/// zero.
/// </param>
/// <param name="InputClosed">
/// Whether the input was declared complete (<c>cl</c>); only
/// <see langword="true"/> is written, omitted when
/// <see langword="false"/>.
/// </param>
/// <param name="State">The Piet-specific state (<c>x</c>).</param>
public sealed record PietStateJson(
    [property: JsonPropertyName("v")]
    [property: Description("State JSON format version; always 1.")]
    int FormatVersion,
    [property: JsonPropertyName("lg")]
    [property: Description("Language tag: the shared state-token language number, 2 for Piet (Brainfuck 1, Piet 2, Funge 3, Whitespace 4).")]
    int Language,
    [property: JsonPropertyName("sr")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [property: Description("Embedded ascii-piet / ascii-piet++ source text; absent for a hash-only token (see sh).")]
    string? Source,
    [property: JsonPropertyName("sh")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [property: Description("Source hash as lowercase hex for a hash-only token; absent when the source is embedded (see sr).")]
    string? SourceHash,
    [property: JsonPropertyName("sy")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [property: Description("Source format in the MCP format argument's spelling: \"ascii-piet++\" for the Piet++ language; absent for standard Piet (the \"ascii-piet\" default).")]
    string? Syntax,
    [property: JsonPropertyName("wd")]
    [property: Description("Program width in codels.")]
    int Width,
    [property: JsonPropertyName("ht")]
    [property: Description("Program height in codels.")]
    int Height,
    [property: JsonPropertyName("st")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [property: Description("Cumulative completed steps; absent when zero. Hoisted to the envelope, not repeated inside x.")]
    long? Steps,
    [property: JsonPropertyName("ic")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [property: Description("Cumulative input characters consumed; absent when zero.")]
    long? InputConsumed,
    [property: JsonPropertyName("cl")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [property: Description("Whether the input was declared complete; only true is written, absent means false.")]
    bool? InputClosed,
    [property: JsonPropertyName("x")]
    [property: Description("The Piet-specific state: p position [x,y] (absent [0,0]), dp direction pointer 0-3 (absent 0 = right), cc codel chooser 0-1 (absent 0 = left), and the stack: s integer array bottom-first for standard Piet (absent when empty), or the Piet++ graph form n/c/pa.")]
    PietStateJsonState State);

/// <summary>
/// The Piet-specific part (<c>x</c>) of <see cref="PietStateJson"/>.
/// Zero and empty values are omitted, so an absent key reads as its
/// default. The stack is either the standard form
/// (<paramref name="Stack"/>) or, for Piet++, the graph form
/// (<paramref name="Nodes"/> / <paramref name="Current"/> /
/// <paramref name="Parents"/>) that mirrors the token payload's own
/// representation: a table of stack nodes in first-reach order from
/// the parent stacks (outermost first) and then the current stack,
/// each node an array of elements bottom first, an integer element
/// written as a JSON number and a nested-stack element as a
/// one-element array <c>[id]</c> holding the referenced node's id
/// (its index in the table). Sharing is therefore preserved exactly:
/// two <c>[id]</c> elements with the same id are the same stack.
/// </summary>
/// <param name="Position">
/// Interpreter position as <c>[x, y]</c> (<c>p</c>), 0-based from the
/// left/top; omitted when <c>[0, 0]</c>.
/// </param>
/// <param name="DirectionPointer">
/// Direction pointer (<c>dp</c>): 0 = right, 1 = down, 2 = left,
/// 3 = up; omitted when 0.
/// </param>
/// <param name="CodelChooser">
/// Codel chooser (<c>cc</c>): 0 = left, 1 = right; omitted when 0.
/// </param>
/// <param name="Stack">
/// Standard Piet stack (<c>s</c>), bottom element first; omitted
/// when empty and in the Piet++ graph form.
/// </param>
/// <param name="Nodes">
/// Piet++ stack-node table (<c>n</c>): each node's elements, bottom
/// first, integers as numbers and nested stacks as <c>[id]</c>
/// references to a node's index in this table. Omitted in standard
/// Piet, and when the graph is a single empty current stack with no
/// parents (the default graph).
/// </param>
/// <param name="Current">
/// Id (index into <paramref name="Nodes"/>) of the current stack
/// (<c>c</c>); omitted when 0.
/// </param>
/// <param name="Parents">
/// Ids of the parent stacks enclosing the current stack
/// (<c>pa</c>), outermost first; omitted when there are none.
/// </param>
public sealed record PietStateJsonState(
    [property: JsonPropertyName("p")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [property: Description("Interpreter position as [x, y], 0-based from the left/top; absent means [0, 0].")]
    int[]? Position,
    [property: JsonPropertyName("dp")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [property: Description("Direction pointer: 0 = right, 1 = down, 2 = left, 3 = up; absent means 0.")]
    int? DirectionPointer,
    [property: JsonPropertyName("cc")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [property: Description("Codel chooser: 0 = left, 1 = right; absent means 0.")]
    int? CodelChooser,
    [property: JsonPropertyName("s")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [property: Description("Standard Piet stack, bottom element first; absent when empty and in the Piet++ graph form (n/c/pa).")]
    int[]? Stack,
    [property: JsonPropertyName("n")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [property: Description("Piet++ stack-node table in first-reach order from the parent stacks (outermost first) then the current stack: each node is its elements bottom first, an integer as a number and a nested stack as a one-element array [id] referencing that node's index in this table, so sharing is preserved. Absent in standard Piet and for a single empty current stack with no parents.")]
    PietStateJsonValue[][]? Nodes,
    [property: JsonPropertyName("c")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [property: Description("Id (index into n) of the current stack; absent means 0.")]
    int? Current,
    [property: JsonPropertyName("pa")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [property: Description("Ids (indices into n) of the parent stacks enclosing the current stack, outermost first; absent when there are none.")]
    int[]? Parents);

/// <summary>
/// One element of a Piet++ stack node in
/// <see cref="PietStateJsonState.Nodes"/>: either an integer, written
/// as a JSON number, or a reference to another node, written as a
/// one-element array <c>[id]</c>.
/// </summary>
[JsonConverter(typeof(PietStateJsonValueConverter))]
public readonly struct PietStateJsonValue
{
    PietStateJsonValue(int value, bool isReference)
    {
        Value = value;
        IsReference = isReference;
    }

    /// <summary>Creates an integer element.</summary>
    /// <param name="value">The integer value.</param>
    /// <returns>The element.</returns>
    public static PietStateJsonValue FromInt(int value)
        => new(value, isReference: false);

    /// <summary>Creates a nested-stack reference element.</summary>
    /// <param name="nodeId">Id (index into the node table) of the referenced stack.</param>
    /// <returns>The element.</returns>
    public static PietStateJsonValue FromReference(int nodeId)
        => new(nodeId, isReference: true);

    /// <summary>
    /// Whether this element references another node
    /// (<see langword="true"/>, written <c>[id]</c>) rather than
    /// holding an integer.
    /// </summary>
    public bool IsReference { get; }

    /// <summary>
    /// The integer value, or the referenced node id when
    /// <see cref="IsReference"/> is <see langword="true"/>.
    /// </summary>
    public int Value { get; }
}

/// <summary>
/// Writes a <see cref="PietStateJsonValue"/> as a JSON number
/// (integer) or a one-element array <c>[id]</c> (node reference), and
/// reads the same two forms back. Reading exists so the form stays
/// round-trippable if a JSON-to-token direction is ever added; no
/// such direction is exposed today.
/// </summary>
public sealed class PietStateJsonValueConverter
    : JsonConverter<PietStateJsonValue>
{
    /// <inheritdoc/>
    public override PietStateJsonValue Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number)
            return PietStateJsonValue.FromInt(reader.GetInt32());
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException(
                "A Piet++ stack element must be a number or a [id] reference.");
        if (!reader.Read()
            || reader.TokenType != JsonTokenType.Number)
            throw new JsonException(
                "A Piet++ stack reference must hold a node id number.");
        var nodeId = reader.GetInt32();
        if (!reader.Read()
            || reader.TokenType != JsonTokenType.EndArray)
            throw new JsonException(
                "A Piet++ stack reference must hold exactly one node id.");
        return PietStateJsonValue.FromReference(nodeId);
    }

    /// <inheritdoc/>
    public override void Write(
        Utf8JsonWriter writer,
        PietStateJsonValue value,
        JsonSerializerOptions options)
    {
        if (!value.IsReference)
        {
            writer.WriteNumberValue(value.Value);
            return;
        }
        writer.WriteStartArray();
        writer.WriteNumberValue(value.Value);
        writer.WriteEndArray();
    }
}

/// <summary>
/// Structured result of a single state-token inspection: the MCP
/// <c>piet_state</c> tool call. The <c>dotnet-piet state</c> command
/// writes only the <see cref="State"/> object itself on success.
/// </summary>
/// <param name="Status">
/// One of <c>completed</c>, <c>invalid_request</c>, or
/// <c>timeout</c>.
/// </param>
/// <param name="State">
/// The token's JSON form (the short-key envelope), or
/// <see langword="null"/> when the token was rejected.
/// </param>
/// <param name="Error">Error detail, or <see langword="null"/> on success.</param>
public sealed record PietStateResult(
    [property: JsonPropertyName("status")]
    [property: Description("Outcome of the inspection: completed, invalid_request, or timeout. Always check this field: outcomes are reported in this structured result and do not set the MCP result's isError flag.")]
    string Status,
    [property: JsonPropertyName("state")]
    [property: Description("The state token's JSON form, or null when the token was rejected. Short-key envelope: v format version (1), lg language tag (2 = Piet), sr embedded source or sh source hash (lowercase hex), sy \"ascii-piet++\" for Piet++ (absent = standard Piet, the ascii-piet default), wd/ht program dimensions in codels, st cumulative steps, ic cumulative input consumed, cl input declared complete, x the Piet state. Null, false, and zero values are omitted, so an absent key reads as its default. Inside x: p position [x,y] (absent [0,0]), dp direction pointer (absent 0 = right), cc codel chooser (absent 0 = left), s standard stack bottom-first (absent when empty); Piet++ instead uses the graph form n (node table in first-reach order from the parents then the current stack; each node is its elements bottom first, integers as numbers and nested stacks as [id] references to a node's index in n, preserving sharing), c current node id (absent 0), pa parent node ids outermost first (absent when none); n/c/pa are all absent for a single empty current stack with no parents.")]
    JsonElement? State,
    [property: JsonPropertyName("error")]
    [property: Description("Error or limit detail, or null when status is completed.")]
    string? Error);

/// <summary>
/// Converts between a Piet state token and its JSON form
/// (<see cref="PietStateJson"/>), shared by the
/// <c>dotnet-piet state</c> command and the MCP <c>piet_state</c>
/// tool so both surfaces emit the same object for the same token.
/// Internal to the two tool packages; not a published API, and
/// deliberately not a <c>PietStateToken</c> member: the Processor
/// library surface stays about execution and tokens, not this
/// inspection form.
/// </summary>
static partial class PietStateTokenJson
{
    // The shared state-token language number for Piet
    // (StateTokenLanguage.Piet), duplicated as a literal so the
    // envelope value is pinned by tests rather than by an enum
    // renumbering in the shared abstractions.
    internal const int LanguageTag = 2;

    internal const string AsciiPietPlusPlusSyntax = "ascii-piet++";

    // The state form is compact by design, so its strings are not
    // escaped beyond what JSON requires: the default encoder would
    // write the Piet++ syntax value as "ascii-piet\u002B\u002B",
    // ten bytes longer for no reader's benefit. (The MCP transport
    // may still re-escape when it serializes the structured
    // result; the object is the same either way.)
    static readonly PietStepJsonContext JsonContext = new(
        new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            // The Web defaults read numbers from strings ("v":"1");
            // the state form is machine-written with real numbers,
            // and the JSON-to-token reader must not accept a
            // stringly-typed envelope the writer never produces.
            NumberHandling = JsonNumberHandling.Strict,
        });

    // Decodes and converts a token. A rejected token (malformed,
    // version or language mismatch, over a size limit) becomes an
    // invalid_request result carrying the decoder's caller-safe
    // message, mirroring how piet_run/piet_step report a bad state
    // argument; cancellation propagates.
    internal static PietStateResult ConvertToken(
        string token, CancellationToken cancellationToken = default)
    {
        if (!TryGetState(
                token, out var envelope, out var warnings,
                cancellationToken))
            return Invalid(warnings[0].Message);
        cancellationToken.ThrowIfCancellationRequested();
        var state = JsonSerializer.SerializeToElement(
            envelope!, JsonContext.PietStateJson);
        // Serialization itself cannot observe the token; a
        // cancellation that landed during it still wins over
        // returning the completed result.
        cancellationToken.ThrowIfCancellationRequested();
        return new PietStateResult("completed", state, null);
    }

    // ConvertToken under a timeout budget (the MCP piet_state
    // bound): a timeout during decoding or conversion becomes a
    // timeout result, while caller cancellation propagates. The
    // override lets tests fire the timeout deterministically with a
    // pre-cancelled token instead of racing a short budget, as the
    // step/run cores do.
    internal static PietStateResult ConvertTokenTimed(
        string token,
        int timeoutMs,
        CancellationToken cancellationToken,
        CancellationToken? timeoutTokenOverride = null)
    {
        using var scope = PietTimeoutScope.Start(
            timeoutMs, timeoutTokenOverride, cancellationToken);
        try
        {
            var result = ConvertToken(token, scope.Token);
            // A budget that expired during the final serialization
            // still counts as a timeout, not a completion.
            scope.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException)
            when (scope.TimeoutToken.IsCancellationRequested
                && !cancellationToken.IsCancellationRequested)
        {
            return Timeout(
                $"State token inspection timed out after {timeoutMs} ms.");
        }
    }

    internal static PietStateResult Invalid(string error)
        => new("invalid_request", null, error);

    internal static PietStateResult Timeout(string error)
        => new("timeout", null, error);

    // Builds the envelope from decoded token data. Steps are hoisted
    // from the resume state to the envelope and not repeated in x.
    internal static PietStateJson FromData(
        PietStateTokenData data,
        CancellationToken cancellationToken = default)
    {
        var resume = data.Resume;
        return new PietStateJson(
            FormatVersion: 1,
            Language: LanguageTag,
            Source: data.Source,
            SourceHash: data.SourceHash is { } hash
                ? Convert.ToHexStringLower(hash)
                : null,
            Syntax: data.Language == LanguageType.PietPlusPlus
                ? AsciiPietPlusPlusSyntax
                : null,
            Width: data.Width,
            Height: data.Height,
            Steps: resume.Steps == 0 ? null : resume.Steps,
            InputConsumed: data.InputConsumed == 0
                ? null
                : data.InputConsumed,
            InputClosed: data.InputClosed ? true : null,
            State: FromResume(data.Language, resume, cancellationToken));
    }

    static PietStateJsonState FromResume(
        LanguageType language,
        PietResumeState resume,
        CancellationToken cancellationToken)
    {
        // The graph form is chosen by shape as well as by language,
        // so a hand-built standard-Piet data value holding nested or
        // parent stacks (which no issued token can carry) still
        // converts losslessly instead of dropping the nesting.
        var graph = language == LanguageType.PietPlusPlus
            || resume.ParentStacks.Count > 0;
        if (!graph)
        {
            for (var i = 0; i < resume.Stack.Values.Count; i++)
            {
                if ((i & 0x3FF) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                if (!resume.Stack.Values[i].IsStack)
                    continue;
                graph = true;
                break;
            }
        }
        int[]? stack = null;
        PietStateJsonValue[][]? nodes = null;
        int? current = null;
        int[]? parents = null;
        if (graph)
            (nodes, current, parents) = GraphForm(resume, cancellationToken);
        else if (resume.Stack.Values.Count > 0)
        {
            stack = new int[resume.Stack.Values.Count];
            for (var i = 0; i < stack.Length; i++)
            {
                if ((i & 0x3FF) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                stack[i] = resume.Stack.Values[i].IntValue;
            }
        }
        return new PietStateJsonState(
            Position: resume.X == 0 && resume.Y == 0
                ? null
                : [resume.X, resume.Y],
            DirectionPointer: resume.DirectionPointer == 0
                ? null
                : resume.DirectionPointer,
            CodelChooser: resume.CodelChooser == 0
                ? null
                : resume.CodelChooser,
            Stack: stack,
            Nodes: nodes,
            Current: current,
            Parents: parents);
    }

    // The Piet++ graph form, mirroring the token payload's node
    // table: nodes ordered by first reach from the parents
    // (outermost first) and then the current stack, depth-first in
    // element order, each node id its index in the table. The
    // traversal is iterative with an explicit stack (deep nesting
    // cannot overflow the call stack) and assigns ids on pop exactly
    // as the payload writer does, so the JSON table and the payload
    // table of the same state agree node for node. A shared stack
    // keeps one id however many places reference it.
    static (PietStateJsonValue[][]? Nodes, int? Current, int[]? Parents)
        GraphForm(
            PietResumeState resume,
            CancellationToken cancellationToken)
    {
        var indices = new Dictionary<PietResumeStack, int>();
        var order = new List<PietResumeStack>();
        var pending = new Stack<PietResumeStack>();
        long iterations = 0;
        foreach (var root in resume.ParentStacks.Append(resume.Stack))
        {
            if (indices.ContainsKey(root))
                continue;
            pending.Push(root);
            while (pending.Count > 0)
            {
                if ((iterations++ & 0x3FF) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                var node = pending.Pop();
                if (indices.ContainsKey(node))
                    continue;
                indices[node] = order.Count;
                order.Add(node);
                for (var i = node.Values.Count - 1; i >= 0; i--)
                {
                    if ((i & 0x3FF) == 0)
                        cancellationToken.ThrowIfCancellationRequested();
                    if (node.Values[i].IsStack)
                        pending.Push(node.Values[i].Stack!);
                }
            }
        }

        // A single empty current stack with no parents is the
        // default graph: omit the whole table.
        if (order.Count == 1
            && order[0].Values.Count == 0
            && resume.ParentStacks.Count == 0)
            return (null, null, null);

        var nodes = new PietStateJsonValue[order.Count][];
        long copied = 0;
        for (var i = 0; i < order.Count; i++)
        {
            if ((i & 0x3FF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var values = order[i].Values;
            var elements = new PietStateJsonValue[values.Count];
            for (var j = 0; j < values.Count; j++)
            {
                if ((copied++ & 0x3FF) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                elements[j] = values[j].IsStack
                    ? PietStateJsonValue.FromReference(
                        indices[values[j].Stack!])
                    : PietStateJsonValue.FromInt(values[j].IntValue);
            }
            nodes[i] = elements;
        }
        var currentIndex = indices[resume.Stack];
        int[]? parents = null;
        if (resume.ParentStacks.Count > 0)
        {
            parents = new int[resume.ParentStacks.Count];
            for (var i = 0; i < parents.Length; i++)
            {
                if ((i & 0x3FF) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                parents[i] = indices[resume.ParentStacks[i]];
            }
        }
        return (
            nodes,
            currentIndex == 0 ? null : currentIndex,
            parents);
    }
}
