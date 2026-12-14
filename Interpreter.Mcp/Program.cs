using Esolang.Piet.Interpreter.Mcp;

using var cancellationTokenSource = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellationTokenSource.Cancel();
};
return await PietMcpServer.RunAsync(cancellationTokenSource.Token);
