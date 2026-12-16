using Esolang.Piet.Interpreter.Mcp;
using System.Diagnostics.CodeAnalysis;

// Process entry point: only wires Ctrl+C to the stdio MCP server, which
// cannot run in-process without hijacking the test runner's stdin/stdout.
// The server loop itself is covered through PietMcpServer's internal
// RunAsync(ITransport, ...) overload over pipe transports (mirrors the
// Interpreter entry-point exclusion).
[ExcludeFromCodeCoverage]
static class Program
{
    static async Task<int> Main()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellationTokenSource.Cancel();
        };
        return await PietMcpServer.RunAsync(cancellationTokenSource.Token);
    }
}
