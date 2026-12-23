using Esolang.Piet.Interpreter.Step;
using Esolang.Piet.Parser;
using Esolang.Piet.Processor;
using System.Text;

namespace Esolang.Piet.Interpreter.Tests;

// The JSON-to-token direction (dotnet-piet state --from-json and
// the TryGetState/TrySetState pair behind it): embedded source
// only, hash-only and completed (trapped) states refused, the
// Piet++ graph validated structurally, and the issued token
// decoded back before it is handed out.
public class StateJsonToTokenTests
{
    const string StandardJson =
        """{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"st":5,"ic":2,"cl":true,"x":{"p":[1,0],"dp":2,"cc":1,"s":[-1,42]}}""";

    static (bool Ok, string? Token, IReadOnlyList<PietStateJsonWarning> Warnings)
        Set(string json)
    {
        var ok = PietStateTokenJson.TrySetState(
            json, out var token, out var warnings);
        return (ok, token, warnings);
    }

    static async Task AssertRejected(
        string json, PietStateJsonWarningCode code)
    {
        var (ok, token, warnings) = Set(json);
        await Assert.That(ok).IsFalse();
        await Assert.That(token).IsNull();
        await Assert.That(warnings.Count).IsEqualTo(1);
        await Assert.That(warnings[0].Code).IsEqualTo(code);
        await Assert.That(warnings[0].Message).IsNotEmpty();
    }

    [Test]
    public async Task TrySetState_StandardForm_IssuesDecodableToken()
    {
        var (ok, token, warnings) = Set(StandardJson);

        await Assert.That(ok).IsTrue();
        await Assert.That(warnings).IsEmpty();
        var data = PietStateToken.Decode(token!);
        await Assert.That(data.Source).IsEqualTo("ab");
        await Assert.That(data.Language).IsEqualTo(LanguageType.Piet);
        await Assert.That(data.Width).IsEqualTo(2);
        await Assert.That(data.Height).IsEqualTo(1);
        await Assert.That(data.Resume.X).IsEqualTo(1);
        await Assert.That(data.Resume.DirectionPointer).IsEqualTo(2);
        await Assert.That(data.Resume.CodelChooser).IsEqualTo(1);
        await Assert.That(data.Resume.Steps).IsEqualTo(5);
        await Assert.That(data.InputConsumed).IsEqualTo(2);
        await Assert.That(data.InputClosed).IsTrue();
        await Assert.That(data.Resume.Stack.Values
            .Select(static value => value.IntValue))
            .IsEquivalentTo([-1, 42]);
    }

    [Test]
    public async Task TryGetStateThenTrySetState_RoundTripsToken()
    {
        // A token this surface issued converts to JSON and back to
        // the identical token string (issuance is deterministic).
        var nested = new PietResumeStack([new PietResumeValue(9)]);
        var current = new PietResumeStack(
            [new PietResumeValue(nested), new PietResumeValue(nested)]);
        var parent = new PietResumeStack([new PietResumeValue(current)]);
        var resume = new PietResumeState(
            0, 0, 1, 0, 7, current, [parent]);
        var issued = PietStateToken.Encode(
            "12", LanguageType.PietPlusPlus, includeSource: true,
            resume, 0, false, 2, 1, out var reason);
        await Assert.That(reason).IsNull();

        var got = PietStateTokenJson.TryGetState(
            issued!, out var envelope, out var getWarnings);
        await Assert.That(got).IsTrue();
        await Assert.That(getWarnings).IsEmpty();

        var json = System.Text.Json.JsonSerializer.Serialize(
            envelope, PietStepJsonContext.Default.PietStateJson);
        var (ok, token, warnings) = Set(json);
        await Assert.That(ok).IsTrue();
        await Assert.That(warnings).IsEmpty();
        await Assert.That(token).IsEqualTo(issued);

        // Sharing survives: the two references to the nested stack
        // are one stack again, and the parent holds the current.
        var data = PietStateToken.Decode(token!);
        await Assert.That(data.Resume.ParentStacks.Count).IsEqualTo(1);
        await Assert.That(
            data.Resume.ParentStacks[0].Values[0].Stack)
            .IsSameReferenceAs(data.Resume.Stack);
        await Assert.That(data.Resume.Stack.Values[0].Stack)
            .IsSameReferenceAs(data.Resume.Stack.Values[1].Stack);
    }

    [Test]
    public async Task TrySetState_PietPlusPlusDefaultGraphAndExplicitSyntax()
    {
        // n/c/pa all absent is the single empty current stack;
        // "ascii-piet" spelled out is standard Piet.
        var (ok, token, _) = Set(
            """{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{}}""");
        await Assert.That(ok).IsTrue();
        var data = PietStateToken.Decode(token!);
        await Assert.That(data.Language)
            .IsEqualTo(LanguageType.PietPlusPlus);
        await Assert.That(data.Resume.Stack.Values).IsEmpty();
        await Assert.That(data.Resume.ParentStacks).IsEmpty();

        var (okStandard, standardToken, _) = Set(
            """{"v":1,"lg":2,"sr":"ab","sy":"ascii-piet","wd":2,"ht":1,"x":{}}""");
        await Assert.That(okStandard).IsTrue();
        await Assert.That(PietStateToken.Decode(standardToken!).Language)
            .IsEqualTo(LanguageType.Piet);
    }

    [Test]
    [Arguments("bogus", PietStateJsonWarningCode.InvalidToken)]
    [Arguments("4ttyqxpvejuVfq", PietStateJsonWarningCode.UnsupportedVersion)]
    [Arguments("4ttygDxRwGVJQb", PietStateJsonWarningCode.LanguageMismatch)]
    public async Task TryGetState_RejectedToken_WarningCode(
        string token, object code)
    {
        var ok = PietStateTokenJson.TryGetState(
            token, out var state, out var warnings);

        await Assert.That(ok).IsFalse();
        await Assert.That(state).IsNull();
        await Assert.That(warnings.Count).IsEqualTo(1);
        await Assert.That(warnings[0].Code)
            .IsEqualTo((PietStateJsonWarningCode)code);
    }

    [Test]
    public async Task TryGetState_OverLongToken_LimitExceeded()
    {
        var ok = PietStateTokenJson.TryGetState(
            new string('2', PietStateToken.MaxTokenLength + 1),
            out var state, out var warnings);

        await Assert.That(ok).IsFalse();
        await Assert.That(state).IsNull();
        await Assert.That(warnings[0].Code)
            .IsEqualTo(PietStateJsonWarningCode.LimitExceeded);
    }

    [Test]
    [Arguments("not json", PietStateJsonWarningCode.InvalidJson)]
    [Arguments("null", PietStateJsonWarningCode.InvalidJson)]
    [Arguments("[1]", PietStateJsonWarningCode.InvalidJson)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"x":5}""",
        PietStateJsonWarningCode.InvalidJson)]
    [Arguments("""{"v":"1","lg":2,"sr":"ab","wd":2,"ht":1,"x":{}}""",
        PietStateJsonWarningCode.InvalidJson)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"x":{},"zz":1}""",
        PietStateJsonWarningCode.UnknownKey)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"x":{"zz":1}}""",
        PietStateJsonWarningCode.UnknownKey)]
    [Arguments("""{"v":1,"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"x":{}}""",
        PietStateJsonWarningCode.UnknownKey)]
    [Arguments("""{"v":2,"lg":2,"sr":"ab","wd":2,"ht":1,"x":{}}""",
        PietStateJsonWarningCode.UnsupportedVersion)]
    [Arguments("""{"lg":2,"sr":"ab","wd":2,"ht":1,"x":{}}""",
        PietStateJsonWarningCode.UnsupportedVersion)]
    [Arguments("""{"v":1,"lg":1,"sr":"ab","wd":2,"ht":1,"x":{}}""",
        PietStateJsonWarningCode.LanguageMismatch)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","sh":"00","wd":2,"ht":1,"x":{}}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sh":"6a1bcab6070bbf48888c2906034d8fbc","wd":2,"ht":1,"x":{}}""",
        PietStateJsonWarningCode.HashOnlySource)]
    [Arguments("""{"v":1,"lg":2,"wd":2,"ht":1,"x":{}}""",
        PietStateJsonWarningCode.MissingSource)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","sy":"piet","wd":2,"ht":1,"x":{}}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":0,"ht":1,"x":{}}""",
        PietStateJsonWarningCode.OutOfRange)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":1000001,"ht":1,"x":{}}""",
        PietStateJsonWarningCode.LimitExceeded)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"st":-1,"x":{}}""",
        PietStateJsonWarningCode.OutOfRange)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"ic":-1,"x":{}}""",
        PietStateJsonWarningCode.OutOfRange)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"x":null}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"x":{"p":[1]}}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"x":{"p":[2,0]}}""",
        PietStateJsonWarningCode.OutOfRange)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"x":{"p":[0,-1]}}""",
        PietStateJsonWarningCode.OutOfRange)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"x":{"dp":4}}""",
        PietStateJsonWarningCode.OutOfRange)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"x":{"cc":-1}}""",
        PietStateJsonWarningCode.OutOfRange)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"x":{"n":[[1]]}}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"s":[1]}}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"c":0}}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"pa":[0]}}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[]}}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[1]],"c":1}}""",
        PietStateJsonWarningCode.OutOfRange)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[1]],"c":-1}}""",
        PietStateJsonWarningCode.OutOfRange)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[1]],"pa":[1]}}""",
        PietStateJsonWarningCode.OutOfRange)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[null]}}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[[1]]]}}""",
        PietStateJsonWarningCode.OutOfRange)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[[-1]]]}}""",
        PietStateJsonWarningCode.OutOfRange)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[[0]]]}}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[],[5]]}}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"a!","wd":2,"ht":1,"x":{}}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"abc","wd":2,"ht":1,"x":{}}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"","wd":1,"ht":1,"x":{}}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[{"a":1,"a":2}]]}}""",
        PietStateJsonWarningCode.InvalidJson)]
    [Arguments("""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"x":{"dp":0,"dp":1}}""",
        PietStateJsonWarningCode.UnknownKey)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[[1]],[[0]]]}}""",
        PietStateJsonWarningCode.InvalidValue)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[1.5]]}}""",
        PietStateJsonWarningCode.InvalidJson)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[3000000000]]}}""",
        PietStateJsonWarningCode.InvalidJson)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[[]]]}}""",
        PietStateJsonWarningCode.InvalidJson)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[[0,1]]]}}""",
        PietStateJsonWarningCode.InvalidJson)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[null]]}}""",
        PietStateJsonWarningCode.InvalidJson)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[["x"]]}}""",
        PietStateJsonWarningCode.InvalidJson)]
    [Arguments("""{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[true]]}}""",
        PietStateJsonWarningCode.InvalidJson)]
    public async Task TrySetState_RejectedForms(
        string json, object code)
        => await AssertRejected(
            json, (PietStateJsonWarningCode)code);

    [Test]
    public async Task TrySetState_CountHeadroom_LimitExceeded()
    {
        await AssertRejected(
            $$$"""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"st":{{{long.MaxValue}}},"x":{}}""",
            PietStateJsonWarningCode.LimitExceeded);
        await AssertRejected(
            $$$"""{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"ic":{{{long.MaxValue}}},"x":{}}""",
            PietStateJsonWarningCode.LimitExceeded);
    }

    [Test]
    [Arguments("""{"v":1,"lg":2,"sr":"a","wd":1,"ht":1,"x":{}}""")]
    [Arguments("""{"v":1,"lg":2,"sr":"a?","wd":2,"ht":1,"x":{}}""")]
    [Arguments("""{"v":1,"lg":2,"sr":"a?","wd":2,"ht":1,"x":{"dp":2}}""")]
    [Arguments("""{"v":1,"lg":2,"sr":" ","wd":1,"ht":1,"x":{}}""")]
    // White slide fails at the edge: trapped at once, even though
    // the codel below could be reached by retrying.
    [Arguments("""{"v":1,"lg":2,"sr":"a_b_","wd":2,"ht":2,"x":{}}""")]
    [Arguments("""{"v":1,"lg":2,"sr":"a ","wd":2,"ht":1,"x":{}}""")]
    [Arguments("""{"v":1,"lg":2,"sr":"1","sy":"ascii-piet++","wd":1,"ht":1,"x":{}}""")]
    public async Task TrySetState_CompletedState_Refused(string json)
        => await AssertRejected(
            json, PietStateJsonWarningCode.CompletedState);

    [Test]
    [Arguments("""{"v":1,"lg":2,"sr":"a?b","wd":3,"ht":1,"x":{}}""")]
    [Arguments("""{"v":1,"lg":2,"sr":"Ab","wd":1,"ht":2,"x":{}}""")]
    [Arguments("""{"v":1,"lg":2,"sr":" ab","wd":3,"ht":1,"x":{}}""")]
    public async Task TrySetState_MovableState_Accepted(string json)
    {
        var (ok, token, warnings) = Set(json);
        await Assert.That(ok).IsTrue();
        await Assert.That(warnings).IsEmpty();
        await Assert.That(token).IsNotNull();
    }

    [Test]
    public async Task TrySetState_OverLongJson_LimitExceeded()
        => await AssertRejected(
            new string(' ', PietStateTokenJson.MaxJsonLength + 1),
            PietStateJsonWarningCode.LimitExceeded);

    [Test]
    public async Task TrySetState_SourceTooLargeToEmbed_LimitExceeded()
    {
        // The source parses to two codels (the newlines are not
        // codels) but its text is past the embedded-source cap, so
        // issuance is given up rather than issuing a token Decode
        // would reject.
        var source = "ab" + new string('\n', 1_000_000);
        var json = "{\"v\":1,\"lg\":2,\"sr\":"
            + System.Text.Json.JsonSerializer.Serialize(source)
            + ",\"wd\":2,\"ht\":1,\"x\":{}}";
        await AssertRejected(
            json, PietStateJsonWarningCode.LimitExceeded);
    }

    [Test]
    public async Task TrySetState_StandardStackTooLarge_LimitExceeded()
    {
        var json = "{\"v\":1,\"lg\":2,\"sr\":\"ab\",\"wd\":2,\"ht\":1,"
            + "\"x\":{\"s\":[" + string.Join(
                ",", Enumerable.Repeat(0,
                    PietStateToken.MaxStackElements + 1))
            + "]}}";
        await AssertRejected(
            json, PietStateJsonWarningCode.LimitExceeded);
    }

    [Test]
    public async Task TrySetState_GraphLimits()
    {
        // Too many nodes.
        var nodes = new StringBuilder(
            """{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[""");
        for (var i = 0; i <= PietStateToken.MaxStackNodes; i++)
            nodes.Append(i == 0 ? "[]" : ",[]");
        nodes.Append("]}}");
        await AssertRejected(
            nodes.ToString(), PietStateJsonWarningCode.LimitExceeded);

        // Too many elements in one node.
        var elements = "{\"v\":1,\"lg\":2,\"sr\":\"12\","
            + "\"sy\":\"ascii-piet++\",\"wd\":2,\"ht\":1,\"x\":{\"n\":[["
            + string.Join(",", Enumerable.Repeat(0,
                PietStateToken.MaxStackElements + 1))
            + "]]}}";
        await AssertRejected(
            elements, PietStateJsonWarningCode.LimitExceeded);

        // Too many parents.
        var parents = "{\"v\":1,\"lg\":2,\"sr\":\"12\","
            + "\"sy\":\"ascii-piet++\",\"wd\":2,\"ht\":1,"
            + "\"x\":{\"n\":[[]],\"pa\":["
            + string.Join(",", Enumerable.Repeat(0,
                PietStateToken.MaxParentDepth + 1))
            + "]}}";
        await AssertRejected(
            parents, PietStateJsonWarningCode.LimitExceeded);

        // Nesting deeper than the limit: a chain of nodes each
        // holding only the next.
        var depth = PietStateToken.MaxNestingDepth + 1;
        var chain = new StringBuilder(
            """{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[""");
        for (var i = 0; i < depth; i++)
            chain.Append("[[") .Append(i + 1).Append("]],");
        chain.Append("[]]}}");
        await AssertRejected(
            chain.ToString(), PietStateJsonWarningCode.LimitExceeded);
    }

    [Test]
    public async Task VerifyIssuedToken_MismatchAndGarbage()
    {
        var data = new PietStateTokenData(
            "ab", LanguageType.Piet, null,
            new PietResumeState(
                0, 0, 0, 0, 0, new PietResumeStack([])),
            0, false, 2, 1);
        var other = PietStateToken.Encode(
            "ab", LanguageType.Piet, includeSource: true,
            new PietResumeState(
                1, 0, 0, 0, 0, new PietResumeStack([])),
            0, false, 2, 1, out _);

        var mismatch = PietStateTokenJson.VerifyIssuedToken(data, other!);
        await Assert.That(mismatch).IsNotNull();
        await Assert.That(mismatch!.Code)
            .IsEqualTo(PietStateJsonWarningCode.RoundTripMismatch);

        var garbage = PietStateTokenJson.VerifyIssuedToken(data, "bogus");
        await Assert.That(garbage).IsNotNull();
        await Assert.That(garbage!.Code)
            .IsEqualTo(PietStateJsonWarningCode.RoundTripMismatch);

        var matching = PietStateToken.Encode(
            "ab", LanguageType.Piet, includeSource: true,
            data.Resume, 0, false, 2, 1, out _);
        await Assert.That(
            PietStateTokenJson.VerifyIssuedToken(data, matching!))
            .IsNull();
    }

    [Test]
    public async Task TrySetState_RoundTripRejection_Propagates()
    {
        // A correct issuance never fails verification; inject a
        // failing verifier to drive the rejection path.
        var ok = PietStateTokenJson.TrySetStateCore(
            StandardJson,
            static (_, _, _) => new PietStateJsonWarning(
                PietStateJsonWarningCode.RoundTripMismatch, "mismatch"),
            out var token, out var warnings);

        await Assert.That(ok).IsFalse();
        await Assert.That(token).IsNull();
        await Assert.That(warnings[0].Code)
            .IsEqualTo(PietStateJsonWarningCode.RoundTripMismatch);
    }

    [Test]
    public async Task TrySetState_UnknownKeyName_IsSanitizedInWarning()
    {
        var longKey = new string('k', 100);
        var (_, _, warnings) = Set(
            "{\"v\":1,\"" + longKey + "\":1}");
        await Assert.That(warnings[0].Code)
            .IsEqualTo(PietStateJsonWarningCode.UnknownKey);
        await Assert.That(warnings[0].Message.Length).IsLessThan(120);
        await Assert.That(warnings[0].Message).Contains("...");

        var (_, _, escapeWarnings) = Set(
            "{\"v\":1,\"\\u001b[31m\":1}");
        await Assert.That(escapeWarnings[0].Message)
            .DoesNotContain("\u001b");
        await Assert.That(escapeWarnings[0].Message).Contains("?[31m");

        // C1 controls and bidi format characters are replaced too.
        var (_, _, c1Warnings) = Set(
            "{\"v\":1,\"\\u009b31m\\u202e\":1}");
        await Assert.That(c1Warnings[0].Message)
            .DoesNotContain("\u009b")
            .And.DoesNotContain("\u202e");

        // Truncation does not split a surrogate pair.
        var surrogateKey = new string('k', 31) + "\U0001F600x";
        var (_, _, surrogateWarnings) = Set(
            "{\"v\":1,\"" + surrogateKey + "\":1}");
        await Assert.That(surrogateWarnings[0].Message)
            .DoesNotContain("\U0001F600");
    }
    [Test]
    public async Task TrySetState_NonFirstReachNodeTable_Accepted()
    {
        // The node table need not be in first-reach order; the
        // issued token reorders it, and the round-trip comparison
        // is through the canonical form.
        var (ok, token, warnings) = Set(
            """{"v":1,"lg":2,"sr":"12","sy":"ascii-piet++","wd":2,"ht":1,"x":{"n":[[5],[[0]]],"c":1}}""");
        await Assert.That(ok).IsTrue();
        await Assert.That(warnings).IsEmpty();
        var data = PietStateToken.Decode(token!);
        await Assert.That(
            data.Resume.Stack.Values[0].Stack!.Values[0].IntValue)
            .IsEqualTo(5);
    }

    [Test]
    public async Task TrySetState_IncompressibleStack_LimitExceeded()
    {
        // Within every structural limit, but the compressed token
        // would be impractically large, so issuance is given up.
        var json = new StringBuilder(
            """{"v":1,"lg":2,"sr":"ab","wd":2,"ht":1,"x":{"s":[""");
        var state = 123456789;
        for (var i = 0; i < 200_000; i++)
        {
            state = state * 1103515245 + 12345;
            if (i > 0)
                json.Append(',');
            json.Append(state);
        }
        json.Append("]}}");
        await AssertRejected(
            json.ToString(), PietStateJsonWarningCode.LimitExceeded);
    }
}
