using Esolang.Piet.Interpreter.Step;
using Esolang.Piet.Processor;
using System.Text;

namespace Esolang.Piet.Interpreter;

// The `state` subcommand: decode a state token and write its
// read-only JSON form (the short-key envelope the MCP piet_state
// tool returns in its state field) to standard output. Nothing is
// executed and no token is issued; the JSON describes the token, it
// cannot be turned back into one.
static class PietStateCommandActions
{
    public static async Task<int> StateAsync(
        string token, CancellationToken cancellationToken)
    {
        try
        {
            // "-" reads the token from standard input, so a token
            // captured from a step/run result can be piped in
            // without shell quoting or argument-length limits.
            // Surrounding whitespace (the trailing newline of a
            // piped line) is trimmed; an argument token is taken
            // exactly as given.
            if (token == "-")
            {
                var stdinToken = await ReadTokenFromStdinAsync(
                    cancellationToken);
                if (stdinToken is null)
                {
                    Console.Error.WriteLine(
                        $"error: The state token exceeds the maximum length of {PietStateToken.MaxTokenLength} characters.");
                    return 1;
                }
                token = stdinToken;
            }
            var result = PietStateTokenJson.ConvertToken(
                token, cancellationToken);
            if (result.State is { } state)
            {
                Console.Out.WriteLine(state.GetRawText());
                return 0;
            }
            Console.Error.WriteLine($"error: {result.Error}");
            return 1;
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            // Ctrl+C: exit quietly, as the step command does.
            return 0;
        }
    }

    // Reads standard input up to a bound a little past the maximum
    // token length (the slack covers surrounding whitespace), so a
    // piped stream cannot be buffered without limit before the
    // decoder's own length check can run. Returns the trimmed
    // token, or null when the input exceeds the bound.
    static async Task<string?> ReadTokenFromStdinAsync(
        CancellationToken cancellationToken)
    {
        var limit = PietStateToken.MaxTokenLength + 65_536;
        var builder = new StringBuilder();
        var buffer = new char[8192];
        int read;
        while ((read = await Console.In.ReadAsync(
                   buffer.AsMemory(), cancellationToken)) > 0)
        {
            builder.Append(buffer, 0, read);
            if (builder.Length > limit)
                return null;
        }
        return builder.ToString().Trim();
    }
}
