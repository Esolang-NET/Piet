using Esolang.Piet.Parser;
using Esolang.Piet.Processor;
using System.Text.Json;

namespace Esolang.Piet.Interpreter.Step;

/// <summary>
/// Why a state JSON form was rejected by
/// <see cref="PietStateTokenJson.TrySetState"/> (or a token by
/// <see cref="PietStateTokenJson.TryGetState"/>). The codes let a
/// caller tell a policy rejection (hash-only source, completed
/// state) from a malformed form without matching message text.
/// </summary>
enum PietStateJsonWarningCode
{
    /// <summary>The input is not well-formed JSON of the envelope shape.</summary>
    InvalidJson,

    /// <summary>The envelope or its <c>x</c> object carries an unknown or duplicated key.</summary>
    UnknownKey,

    /// <summary>The <c>v</c> format version is not supported.</summary>
    UnsupportedVersion,

    /// <summary>The <c>lg</c> language tag is not Piet's.</summary>
    LanguageMismatch,

    /// <summary>The token given to TryGetState was rejected as malformed.</summary>
    InvalidToken,

    /// <summary>The form carries only a source hash (<c>sh</c>); only an embedded source (<c>sr</c>) can be turned back into a token.</summary>
    HashOnlySource,

    /// <summary>The form carries neither an embedded source (<c>sr</c>) nor a source hash (<c>sh</c>).</summary>
    MissingSource,

    /// <summary>A field value is not one the form allows.</summary>
    InvalidValue,

    /// <summary>A field value lies outside its allowed range.</summary>
    OutOfRange,

    /// <summary>A field or the whole form exceeds a size limit.</summary>
    LimitExceeded,

    /// <summary>The state is a completed (trapped) state; no token is issued for it.</summary>
    CompletedState,

    /// <summary>The issued token did not decode back to the same state.</summary>
    RoundTripMismatch,
}

/// <summary>
/// One rejection (or, in principle, non-fatal notice) from
/// <see cref="PietStateTokenJson.TryGetState"/> /
/// <see cref="PietStateTokenJson.TrySetState"/>: a stable
/// <see cref="Code"/> plus a caller-safe message that never echoes
/// the input beyond naming an offending key.
/// </summary>
/// <param name="Code">The warning kind.</param>
/// <param name="Message">Caller-safe detail.</param>
sealed record PietStateJsonWarning(
    PietStateJsonWarningCode Code,
    string Message);

// The JSON-to-token direction of the state form, plus the
// TryGetState/TrySetState pair both directions share: synchronous,
// false plus a warning list on rejection, an empty warning list on
// a clean success. Only the CLI exposes the reverse direction
// (dotnet-piet state --from-json); there is deliberately no MCP
// reverse tool, and Piet has no fingerprint state, so there is no
// --force escape hatch to offer either: nothing is dropped on the
// way back, so there is nothing for a force flag to restore.
static partial class PietStateTokenJson
{
    // Largest accepted state JSON, in characters. Sized past the
    // largest form the token limits can produce (a 1,000,000-byte
    // source fully \u-escaped, 4,000,000 stack integers at their
    // widest, 1,000,000 graph nodes, 100,000 parents), so a form
    // this surface itself wrote always fits, while a piped stream
    // cannot be buffered without limit.
    internal const int MaxJsonLength = 64 * 1024 * 1024;


    static readonly string[] EnvelopeKeys =
        ["v", "lg", "sr", "sh", "sy", "wd", "ht", "st", "ic", "cl", "x"];
    static readonly string[] StateKeys =
        ["p", "dp", "cc", "s", "n", "c", "pa"];

    /// <summary>
    /// Decodes a state token to its JSON envelope form. Returns
    /// <see langword="false"/> with the rejection in
    /// <paramref name="warnings"/> when the token is rejected;
    /// <paramref name="warnings"/> is empty on success.
    /// </summary>
    internal static bool TryGetState(
        string token,
        out PietStateJson? state,
        out IReadOnlyList<PietStateJsonWarning> warnings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(token);
        try
        {
            var data = PietStateToken.Decode(token, cancellationToken);
            state = FromData(data, cancellationToken);
            warnings = [];
            return true;
        }
        catch (PietStateTokenException ex)
        {
            state = null;
            warnings = [new PietStateJsonWarning(
                ex.Kind switch
                {
                    PietStateTokenErrorKind.VersionMismatch
                        => PietStateJsonWarningCode.UnsupportedVersion,
                    PietStateTokenErrorKind.LanguageMismatch
                        => PietStateJsonWarningCode.LanguageMismatch,
                    PietStateTokenErrorKind.LimitExceeded
                        => PietStateJsonWarningCode.LimitExceeded,
                    _ => PietStateJsonWarningCode.InvalidToken,
                },
                ex.Message)];
            return false;
        }
    }

    /// <summary>
    /// Turns a state JSON form back into a state token: parses and
    /// structurally validates the envelope (including the Piet++
    /// node graph: reference range, cycles, unreachable nodes,
    /// nesting and parent depth), refuses a hash-only form and a
    /// completed (trapped) state, issues the token with the source
    /// embedded, and decodes the issued token back to confirm it
    /// carries the same state before returning it. Returns
    /// <see langword="false"/> with the rejection in
    /// <paramref name="warnings"/>; <paramref name="warnings"/> is
    /// empty on success (nothing is dropped on the way back, so a
    /// successful conversion has nothing to warn about).
    /// </summary>
    internal static bool TrySetState(
        string json,
        out string? token,
        out IReadOnlyList<PietStateJsonWarning> warnings,
        CancellationToken cancellationToken = default)
        => TrySetStateCore(
            json, VerifyIssuedToken,
            out token, out warnings, cancellationToken);

    // TrySetState with the issued-token verification step
    // injectable, so tests can drive the round-trip rejection
    // that a correct issuance never produces.
    internal static bool TrySetStateCore(
        string json,
        Func<PietStateTokenData, string, CancellationToken,
            PietStateJsonWarning?> verifyIssuedToken,
        out string? token,
        out IReadOnlyList<PietStateJsonWarning> warnings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(json);
        cancellationToken.ThrowIfCancellationRequested();
        token = null;
        if (json.Length > MaxJsonLength)
        {
            warnings = [new PietStateJsonWarning(
                PietStateJsonWarningCode.LimitExceeded,
                $"The state JSON exceeds the maximum length of {MaxJsonLength} characters.")];
            return false;
        }

        PietStateJson? envelope;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (CheckKeys(document.RootElement) is { } keyWarning)
            {
                warnings = [keyWarning];
                return false;
            }
            if (CheckArrayLimits(document.RootElement)
                is { } limitWarning)
            {
                warnings = [limitWarning];
                return false;
            }
            // Deserialize from the already-parsed document, so a
            // near-limit form is materialized once, not twice,
            // before the field limits below run.
            envelope = document.RootElement.Deserialize(
                JsonContext.PietStateJson);
        }
        catch (JsonException)
        {
            warnings = [new PietStateJsonWarning(
                PietStateJsonWarningCode.InvalidJson,
                "The state JSON is not a well-formed state envelope.")];
            return false;
        }
        if (envelope is null)
        {
            warnings = [new PietStateJsonWarning(
                PietStateJsonWarningCode.InvalidJson,
                "The state JSON is not a well-formed state envelope.")];
            return false;
        }

        if (!TryValidate(
                envelope, cancellationToken,
                out var data, out var warning))
        {
            warnings = [warning!];
            return false;
        }

        // The embedded source must parse as its format and fit the
        // stored dimensions, exactly as a resuming caller would
        // restore it; the restored program also decides whether
        // the state is already completed (trapped: every move
        // attempt blocked, so resuming would end immediately).
        PietProgram program;
        try
        {
            program = PietStateToken.RestoreProgram(
                data!, cancellationToken: cancellationToken);
        }
        catch (PietStateTokenException ex)
        {
            warnings = [new PietStateJsonWarning(
                PietStateJsonWarningCode.InvalidValue, ex.Message)];
            return false;
        }
        var resume = data!.Resume;
        if (IsTrapped(
                program, resume.X, resume.Y,
                resume.DirectionPointer, resume.CodelChooser))
        {
            warnings = [new PietStateJsonWarning(
                PietStateJsonWarningCode.CompletedState,
                "The state is completed (the interpreter is trapped and cannot move), so no state token is issued for it.")];
            return false;
        }

        var issued = PietStateToken.Encode(
            data.Source!, data.Language, includeSource: true, resume,
            data.InputConsumed, data.InputClosed,
            data.Width, data.Height,
            out var unavailableReason, cancellationToken);
        if (issued is null)
        {
            // The encoder's reason advises embedding only the
            // source hash, which this direction refuses; report
            // the limit without that advice.
            _ = unavailableReason;
            warnings = [new PietStateJsonWarning(
                PietStateJsonWarningCode.LimitExceeded,
                "The state JSON describes a state too large to issue as a state token.")];
            return false;
        }

        // Final defence: the issued token must decode back to the
        // same envelope the validated form describes, so a token
        // this surface hands out is one the resume path accepts
        // with the state the caller wrote.
        if (verifyIssuedToken(data, issued, cancellationToken)
            is { } roundTripWarning)
        {
            warnings = [roundTripWarning];
            return false;
        }

        token = issued;
        warnings = [];
        return true;
    }

    static PietStateJsonWarning RoundTripWarning()
        => new(
            PietStateJsonWarningCode.RoundTripMismatch,
            "The issued state token did not decode back to the same state.");

    // Whether an issued token decodes back to the state it was
    // issued for, compared through the canonical envelope forms
    // so graph node order (first-reach in both) and omitted
    // defaults cannot differ spuriously. Null when it matches;
    // the round-trip warning when it does not decode or describes
    // a different state.
    internal static PietStateJsonWarning? VerifyIssuedToken(
        PietStateTokenData expected,
        string issued,
        CancellationToken cancellationToken = default)
    {
        PietStateTokenData decoded;
        try
        {
            decoded = PietStateToken.Decode(issued, cancellationToken);
        }
        catch (PietStateTokenException)
        {
            return RoundTripWarning();
        }
        return JsonSerializer.Serialize(
                   FromData(expected, cancellationToken),
                   JsonContext.PietStateJson)
               == JsonSerializer.Serialize(
                   FromData(decoded, cancellationToken),
                   JsonContext.PietStateJson)
            ? null
            : RoundTripWarning();
    }

    // Rejects unknown or duplicated keys in the envelope and in x,
    // which the record deserializer would otherwise ignore (or
    // silently take the last of). A non-object root or x is left
    // to the deserializer, which rejects it as InvalidJson.
    static PietStateJsonWarning? CheckKeys(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return null;
        if (CheckObjectKeys(root, EnvelopeKeys, "state JSON") is { } warning)
            return warning;
        if (root.TryGetProperty("x", out var state)
            && state.ValueKind == JsonValueKind.Object)
            return CheckObjectKeys(state, StateKeys, "state JSON x");
        return null;
    }

    static PietStateJsonWarning? CheckObjectKeys(
        JsonElement obj, string[] allowed, string where)
    {
        var seen = new HashSet<string>();
        foreach (var property in obj.EnumerateObject())
        {
            if (!allowed.Contains(property.Name))
                return new PietStateJsonWarning(
                    PietStateJsonWarningCode.UnknownKey,
                    $"The {where} contains the unknown key \"{DisplayKey(property.Name)}\".");
            if (!seen.Add(property.Name))
                return new PietStateJsonWarning(
                    PietStateJsonWarningCode.UnknownKey,
                    $"The {where} contains the key \"{DisplayKey(property.Name)}\" more than once.");
        }
        return null;
    }

    // Rejects stack arrays past the token limits before
    // deserialization materializes them: a near-limit form could
    // otherwise hold tens of millions of elements (the JSON text,
    // the parsed document, and the CLR arrays alive at once)
    // before the structural validation could refuse it. Only
    // array shapes are measured; anything else is left to the
    // deserializer, which rejects it as InvalidJson. The
    // structural validation below therefore does not repeat
    // these bounds.
    static PietStateJsonWarning? CheckArrayLimits(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("x", out var state)
            || state.ValueKind != JsonValueKind.Object)
            return null;
        if (state.TryGetProperty("s", out var stack)
            && stack.ValueKind == JsonValueKind.Array
            && stack.GetArrayLength()
                > PietStateToken.MaxStackElements)
            return StackTooLarge();
        if (state.TryGetProperty("pa", out var parents)
            && parents.ValueKind == JsonValueKind.Array
            && parents.GetArrayLength()
                > PietStateToken.MaxParentDepth)
            return new PietStateJsonWarning(
                PietStateJsonWarningCode.LimitExceeded,
                "The state JSON parent depth exceeds the maximum.");
        if (!state.TryGetProperty("n", out var nodes)
            || nodes.ValueKind != JsonValueKind.Array)
            return null;
        if (nodes.GetArrayLength() > PietStateToken.MaxStackNodes)
            return StackTooLarge();
        long totalElements = 0;
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Array)
                continue;
            totalElements += node.GetArrayLength();
            if (totalElements > PietStateToken.MaxStackElements)
                return StackTooLarge();
        }
        return null;
    }

    static PietStateJsonWarning StackTooLarge()
        => new(
            PietStateJsonWarningCode.LimitExceeded,
            "The state JSON stack exceeds the maximum size.");

    // A key name safe to echo in a warning: truncated, with
    // control characters (terminal escapes included) replaced, so
    // a hostile or accidental form cannot flood or repaint the
    // caller's terminal through the error message.
    static string DisplayKey(string name)
    {
        var length = Math.Min(name.Length, 32);
        // Do not split a surrogate pair at the truncation point.
        if (length < name.Length && char.IsHighSurrogate(name[length - 1]))
            length--;
        var shown = length == name.Length
            ? name
            : name[..length] + "...";
        return string.Create(shown.Length, shown, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                // C0/C1 controls (terminal escapes), bidi and
                // other format characters never reach the terminal.
                span[i] = char.IsControl(source[i])
                    || System.Globalization.CharUnicodeInfo
                        .GetUnicodeCategory(source[i])
                        == System.Globalization.UnicodeCategory.Format
                    ? '?'
                    : source[i];
            }
        });
    }

    // Structural validation of the parsed envelope, building the
    // token content on success. Fail-fast: the first rejection is
    // the warning.
    static bool TryValidate(
        PietStateJson envelope,
        CancellationToken cancellationToken,
        out PietStateTokenData? data,
        out PietStateJsonWarning? warning)
    {
        data = null;
        warning = null;

        if (envelope.FormatVersion != 1)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.UnsupportedVersion,
                $"The state JSON format version must be 1, not {envelope.FormatVersion}.");
            return false;
        }
        if (envelope.Language != LanguageTag)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.LanguageMismatch,
                $"The state JSON language tag must be {LanguageTag} (Piet), not {envelope.Language}.");
            return false;
        }
        if (envelope.Source is not null && envelope.SourceHash is not null)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.InvalidValue,
                "The state JSON must not carry both sr (embedded source) and sh (source hash).");
            return false;
        }
        if (envelope.Source is null)
        {
            warning = envelope.SourceHash is not null
                ? new PietStateJsonWarning(
                    PietStateJsonWarningCode.HashOnlySource,
                    "The state JSON is hash-only (sh without sr); only a form with the source embedded (sr) can be turned back into a state token.")
                : new PietStateJsonWarning(
                    PietStateJsonWarningCode.MissingSource,
                    "The state JSON carries neither sr (embedded source) nor sh (source hash).");
            return false;
        }
        if (System.Text.Encoding.UTF8.GetByteCount(envelope.Source)
            > PietStateToken.MaxSourceLength)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.LimitExceeded,
                "The state JSON embedded source exceeds the maximum size.");
            return false;
        }
        LanguageType language;
        if (envelope.Syntax is null or "ascii-piet")
            language = LanguageType.Piet;
        else if (envelope.Syntax == AsciiPietPlusPlusSyntax)
            language = LanguageType.PietPlusPlus;
        else
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.InvalidValue,
                "The state JSON sy must be \"ascii-piet++\", \"ascii-piet\", or absent (standard Piet).");
            return false;
        }
        if (envelope.Width < 1 || envelope.Height < 1)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.OutOfRange,
                "The state JSON wd and ht must be positive.");
            return false;
        }
        if ((long)envelope.Width * envelope.Height
            > PietStateToken.MaxProgramCodels)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.LimitExceeded,
                "The state JSON program dimensions exceed the maximum size.");
            return false;
        }
        var steps = envelope.Steps ?? 0;
        if (steps < 0)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.OutOfRange,
                "The state JSON st must not be negative.");
            return false;
        }
        if (steps > long.MaxValue - PietStateToken.MaxStepsAdvance)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.LimitExceeded,
                "The state JSON step count exceeds the maximum.");
            return false;
        }
        var inputConsumed = envelope.InputConsumed ?? 0;
        if (inputConsumed < 0)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.OutOfRange,
                "The state JSON ic must not be negative.");
            return false;
        }
        if (inputConsumed > long.MaxValue - PietStateToken.MaxInputAdvance)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.LimitExceeded,
                "The state JSON input count exceeds the maximum.");
            return false;
        }
        if (envelope.State is null)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.InvalidValue,
                "The state JSON must carry the Piet state in x.");
            return false;
        }

        var state = envelope.State;
        var position = state.Position ?? [0, 0];
        if (position.Length != 2)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.InvalidValue,
                "The state JSON x.p must be a [x, y] pair.");
            return false;
        }
        if (position[0] < 0 || position[0] >= envelope.Width
            || position[1] < 0 || position[1] >= envelope.Height)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.OutOfRange,
                "The state JSON x.p lies outside the program dimensions.");
            return false;
        }
        var directionPointer = state.DirectionPointer ?? 0;
        if (directionPointer is < 0 or > 3)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.OutOfRange,
                "The state JSON x.dp must be between 0 and 3.");
            return false;
        }
        var codelChooser = state.CodelChooser ?? 0;
        if (codelChooser is < 0 or > 1)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.OutOfRange,
                "The state JSON x.cc must be 0 or 1.");
            return false;
        }

        PietResumeStack stack;
        IReadOnlyList<PietResumeStack> parents;
        if (language == LanguageType.Piet)
        {
            if (state.Nodes is not null || state.Current is not null
                || state.Parents is not null)
            {
                warning = new PietStateJsonWarning(
                    PietStateJsonWarningCode.InvalidValue,
                    "The state JSON graph form (x.n/x.c/x.pa) is Piet++ only; standard Piet uses x.s.");
                return false;
            }
            var values = state.Stack ?? [];
            stack = new PietResumeStack(
                [.. values.Select(static value => new PietResumeValue(value))]);
            parents = [];
        }
        else
        {
            if (state.Stack is not null)
            {
                warning = new PietStateJsonWarning(
                    PietStateJsonWarningCode.InvalidValue,
                    "The state JSON x.s is standard Piet only; Piet++ uses the graph form (x.n/x.c/x.pa).");
                return false;
            }
            if (!TryBuildGraph(
                    state, cancellationToken,
                    out stack, out parents, out warning))
                return false;
        }

        data = new PietStateTokenData(
            envelope.Source,
            language,
            SourceHash: null,
            new PietResumeState(
                position[0], position[1],
                directionPointer, codelChooser, steps,
                stack, parents),
            inputConsumed,
            envelope.InputClosed ?? false,
            envelope.Width,
            envelope.Height);
        return true;
    }

    // Validates the Piet++ graph form and builds the shared stack
    // graph: reference range, node/element/parent limits, cycles,
    // nesting depth, and unreachable nodes, mirroring the token
    // payload decoder's graph validation.
    static bool TryBuildGraph(
        PietStateJsonState state,
        CancellationToken cancellationToken,
        out PietResumeStack stack,
        out IReadOnlyList<PietResumeStack> parents,
        out PietStateJsonWarning? warning)
    {
        stack = new PietResumeStack([]);
        parents = [];
        warning = null;

        if (state.Nodes is null)
        {
            if (state.Current is not null || state.Parents is not null)
            {
                warning = new PietStateJsonWarning(
                    PietStateJsonWarningCode.InvalidValue,
                    "The state JSON x.c and x.pa require the node table x.n.");
                return false;
            }
            return true;
        }

        var nodes = state.Nodes;
        if (nodes.Length == 0)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.InvalidValue,
                "The state JSON x.n must hold at least the current stack node.");
            return false;
        }
        var current = state.Current ?? 0;
        if (current < 0 || current >= nodes.Length)
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.OutOfRange,
                "The state JSON x.c lies outside the node table x.n.");
            return false;
        }
        var parentIds = state.Parents ?? [];
        foreach (var parentId in parentIds)
        {
            if (parentId < 0 || parentId >= nodes.Length)
            {
                warning = new PietStateJsonWarning(
                    PietStateJsonWarningCode.OutOfRange,
                    "A state JSON x.pa id lies outside the node table x.n.");
                return false;
            }
        }

        for (var i = 0; i < nodes.Length; i++)
        {
            if ((i & 0x3FF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (nodes[i] is null)
            {
                warning = new PietStateJsonWarning(
                    PietStateJsonWarningCode.InvalidValue,
                    "A state JSON x.n node must be an array of elements.");
                return false;
            }
            foreach (var element in nodes[i])
            {
                if (element.IsReference
                    && (element.Value < 0 || element.Value >= nodes.Length))
                {
                    warning = new PietStateJsonWarning(
                        PietStateJsonWarningCode.OutOfRange,
                        "A state JSON x.n reference lies outside the node table.");
                    return false;
                }
            }
        }

        // Cycle, nesting-depth, and reachability validation over
        // the roots (parents outermost first, then the current
        // stack), iterative so deep nesting cannot overflow the
        // call stack. depths[i] stays 0 for an unreachable node.
        var depths = new int[nodes.Length];
        var visiting = new bool[nodes.Length];
        var pending = new Stack<(int Node, bool Finish)>();
        long iterations = 0;
        foreach (var root in parentIds.Append(current))
        {
            if (depths[root] != 0)
                continue;
            pending.Push((root, false));
            while (pending.Count > 0)
            {
                if ((iterations++ & 0x3FF) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                var (node, finish) = pending.Pop();
                if (finish)
                {
                    visiting[node] = false;
                    var depth = 1;
                    foreach (var element in nodes[node])
                    {
                        if (element.IsReference)
                            depth = Math.Max(
                                depth, depths[element.Value] + 1);
                    }
                    if (depth > PietStateToken.MaxNestingDepth)
                    {
                        warning = new PietStateJsonWarning(
                            PietStateJsonWarningCode.LimitExceeded,
                            "The state JSON nesting depth exceeds the maximum.");
                        return false;
                    }
                    depths[node] = depth;
                    continue;
                }
                if (visiting[node])
                {
                    warning = new PietStateJsonWarning(
                        PietStateJsonWarningCode.InvalidValue,
                        "The state JSON stack contains itself.");
                    return false;
                }
                if (depths[node] != 0)
                    continue;
                visiting[node] = true;
                pending.Push((node, true));
                foreach (var element in nodes[node])
                {
                    if (element.IsReference)
                        pending.Push((element.Value, false));
                }
            }
        }
        if (depths.Any(static depth => depth == 0))
        {
            warning = new PietStateJsonWarning(
                PietStateJsonWarningCode.InvalidValue,
                "The state JSON contains unreachable stack nodes.");
            return false;
        }

        // Build every shell first, then wire the references, so
        // sharing (one id, one stack) is preserved exactly.
        var shells = new PietResumeStack[nodes.Length];
        for (var i = 0; i < shells.Length; i++)
            shells[i] = new PietResumeStack();
        for (var i = 0; i < nodes.Length; i++)
        {
            if ((i & 0x3FF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            foreach (var element in nodes[i])
            {
                shells[i].MutableValues.Add(element.IsReference
                    ? new PietResumeValue(shells[element.Value])
                    : new PietResumeValue(element.Value));
            }
        }
        stack = shells[current];
        parents = [.. parentIds.Select(id => shells[id])];
        return true;
    }

    // Whether resuming at this position would trap immediately:
    // the executor's eight move attempts (codel-chooser flip, then
    // direction-pointer rotation, ...) all blocked by black or the
    // program edge, or the first unblocked attempt entering white
    // whose slide fails, which ends the attempt sequence at once.
    // Mirrors PietProcessor / PietPlusPlusExecutor exactly, reusing
    // their flood fill and edge selection.
    static bool IsTrapped(
        PietProgram program, int x, int y,
        int directionPointer, int codelChooser)
    {
        var scratch = new FloodFillScratch(program.Width, program.Height);
        scratch.FloodFill(
            program.Codels, program.Width, program.Height, x, y);
        var dp = directionPointer;
        var cc = codelChooser;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var (edgeX, edgeY) = scratch.Edge(dp, cc);
            var nextX = edgeX + PietProcessor.DpDx(dp);
            var nextY = edgeY + PietProcessor.DpDy(dp);
            if (nextX < 0 || nextX >= program.Width
                || nextY < 0 || nextY >= program.Height
                || program[nextX, nextY] == PietColor.Black)
            {
                PietProcessor.ApplyRetry(attempt, ref dp, ref cc);
                continue;
            }
            if (program[nextX, nextY] == PietColor.White)
                return !SlideSucceeds(program, nextX, nextY, dp);
            return false;
        }
        return true;
    }

    // Whether sliding through white codels from (x, y) in the
    // direction pointer's direction reaches a non-white codel
    // before black or the program edge.
    static bool SlideSucceeds(
        PietProgram program, int x, int y, int directionPointer)
    {
        var dx = PietProcessor.DpDx(directionPointer);
        var dy = PietProcessor.DpDy(directionPointer);
        while (program[x, y] == PietColor.White)
        {
            var nextX = x + dx;
            var nextY = y + dy;
            if (nextX < 0 || nextX >= program.Width
                || nextY < 0 || nextY >= program.Height
                || program[nextX, nextY] == PietColor.Black)
                return false;
            x = nextX;
            y = nextY;
        }
        return true;
    }
}
