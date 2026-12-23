namespace Esolang.Piet.Interpreter.Mcp.Tests;

public class PietMcpStateTests
{
    // Golden tokens shared with Processor.Tests (see
    // Interpreter.Tests StateCommandTests for their contents).
    const string StandardToken =
        "7vCM7LXd8cJNJnRhnV77WarmBeKK1AhyLCDK3MEEPVy9DJCF";
    const string GraphToken =
        "CE1FM7xTgYsmvc3tEK9wnnfTeJBMT1uGqLJi2TAT33qiH3J96EzDvXoFiPYpztoT3Vo";

    [Test]
    public async Task StateAsync_StandardToken_CompletedEnvelope(
        CancellationToken cancellationToken)
    {
        var result = await PietMcpTools.StateAsync(
            StandardToken, cancellationToken: cancellationToken);

        await Assert.That(result.Status).IsEqualTo("completed");
        await Assert.That(result.Error).IsNull();
        var state = result.State!.Value;
        await Assert.That(state.GetProperty("v").GetInt32())
            .IsEqualTo(1);
        await Assert.That(state.GetProperty("lg").GetInt32())
            .IsEqualTo(2);
        await Assert.That(state.GetProperty("sr").GetString())
            .IsEqualTo("source");
        await Assert.That(state.TryGetProperty("sy", out _)).IsFalse();
        await Assert.That(state.GetProperty("st").GetInt64())
            .IsEqualTo(12345);
        await Assert.That(state.GetProperty("cl").GetBoolean())
            .IsTrue();
        var x = state.GetProperty("x");
        await Assert.That(x.GetProperty("s").GetRawText())
            .IsEqualTo("[-1,-2147483648,42]");
        await Assert.That(x.TryGetProperty("st", out _)).IsFalse();
    }

    [Test]
    public async Task StateAsync_GraphToken_GraphFormAndSyntax(
        CancellationToken cancellationToken)
    {
        var result = await PietMcpTools.StateAsync(
            GraphToken, timeoutMs: 999_999,
            cancellationToken: cancellationToken);

        await Assert.That(result.Status).IsEqualTo("completed");
        var state = result.State!.Value;
        await Assert.That(state.GetProperty("sy").GetString())
            .IsEqualTo("ascii-piet++");
        await Assert.That(state.TryGetProperty("sr", out _)).IsFalse();
        await Assert.That(state.GetProperty("sh").GetString())
            .IsEqualTo("6a1bcab6070bbf48888c2906034d8fbc");
        var x = state.GetProperty("x");
        await Assert.That(x.GetProperty("n").GetRawText())
            .IsEqualTo("[[[1]],[[2],[2]],[5]]");
        await Assert.That(x.GetProperty("c").GetInt32()).IsEqualTo(1);
        await Assert.That(x.GetProperty("pa").GetRawText())
            .IsEqualTo("[0]");
    }

    [Test]
    public async Task StateAsync_InvalidToken_InvalidRequest(
        CancellationToken cancellationToken)
    {
        var result = await PietMcpTools.StateAsync(
            "bogus", cancellationToken: cancellationToken);

        await Assert.That(result.Status).IsEqualTo("invalid_request");
        await Assert.That(result.State).IsNull();
        await Assert.That(result.Error)
            .Contains("malformed or corrupted");
    }

    [Test]
    public async Task StateAsync_MissingState_InvalidRequest(
        CancellationToken cancellationToken)
    {
        var result = await PietMcpTools.StateAsync(
            cancellationToken: cancellationToken);

        await Assert.That(result.Status).IsEqualTo("invalid_request");
        await Assert.That(result.Error).IsEqualTo("state is required.");
    }

    [Test]
    public async Task StateAsync_StateTooLong_InvalidRequest(
        CancellationToken cancellationToken)
    {
        var result = await PietMcpTools.StateAsync(
            new string('a', PietMcpTools.MaxStateTokenLength + 1),
            cancellationToken: cancellationToken);

        await Assert.That(result.Status).IsEqualTo("invalid_request");
        await Assert.That(result.Error)
            .Contains("exceeds the maximum length");
    }

    [Test]
    public async Task StateAsync_NonPositiveTimeout_InvalidRequest(
        CancellationToken cancellationToken)
    {
        var result = await PietMcpTools.StateAsync(
            StandardToken, timeoutMs: 0,
            cancellationToken: cancellationToken);

        await Assert.That(result.Status).IsEqualTo("invalid_request");
        await Assert.That(result.Error)
            .Contains("timeoutMs must be positive");
    }

    [Test]
    public async Task StateCore_TimeoutOverride_TimeoutResult()
    {
        using var timeout = new CancellationTokenSource();
        await timeout.CancelAsync();

        var result = PietMcpTools.StateCore(
            StandardToken, timeoutMs: 5000, CancellationToken.None,
            timeout.Token);

        await Assert.That(result.Status).IsEqualTo("timeout");
        await Assert.That(result.State).IsNull();
        await Assert.That(result.Error)
            .Contains("timed out after 5000 ms");
    }

    [Test]
    public async Task StateAsync_PreCancelledToken_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var cancelled = false;
        try
        {
            await PietMcpTools.StateAsync(
                StandardToken, cancellationToken: cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        await Assert.That(cancelled).IsTrue();
    }
}
