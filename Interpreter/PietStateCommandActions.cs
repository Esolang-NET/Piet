using Esolang.Piet.Interpreter.Step;
using Esolang.Piet.Processor;
using System.Text;

namespace Esolang.Piet.Interpreter;

// The `state` subcommand: decode a state token and write its
// JSON form (the short-key envelope the MCP piet_state tool
// returns in its state field) to standard output, or with
// --from-json turn such a form (embedded source only) back into a
// state token. Nothing is executed either way. There is no
// --force flag: Piet has no fingerprint state to drop on the way
// back, so a conversion either loses nothing or is refused.
static class PietStateCommandActions
{
    public static async Task<int> StateAsync(
        string token, bool fromJson, CancellationToken cancellationToken)
    {
        try
        {
            // "-" reads the token (or, with --from-json, the JSON
            // form) from standard input, so a token captured from
            // a step/run result or a JSON form can be piped in
            // without shell quoting or argument-length limits.
            // Surrounding whitespace (the trailing newline of a
            // piped line) is trimmed; an argument is taken exactly
            // as given.
            if (token == "-")
            {
                var limit = fromJson
                    ? PietStateTokenJson.MaxJsonLength + 65_536
                    : PietStateToken.MaxTokenLength + 65_536;
                var stdin = await ReadFromStdinAsync(
                    limit, cancellationToken);
                if (stdin is null)
                {
                    Console.Error.WriteLine(fromJson
                        ? $"error: The state JSON exceeds the maximum length of {PietStateTokenJson.MaxJsonLength} characters."
                        : $"error: The state token exceeds the maximum length of {PietStateToken.MaxTokenLength} characters.");
                    return 1;
                }
                token = stdin;
            }
            if (fromJson)
                return FromJson(token, cancellationToken);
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

    // The --from-json direction: validate the form and write the
    // issued token to standard output. Rejection warnings go to
    // standard error as errors with exit code 1; a successful
    // conversion warns about nothing (nothing is dropped), but
    // any warning would still be reported on standard error
    // without failing the command.
    static int FromJson(
        string json, CancellationToken cancellationToken)
    {
        var converted = PietStateTokenJson.TrySetState(
            json, out var issued, out var warnings, cancellationToken);
        foreach (var warning in warnings)
        {
            Console.Error.WriteLine(converted
                ? $"warning: {warning.Message}"
                : $"error: {warning.Message}");
        }
        if (!converted)
            return 1;
        Console.Out.WriteLine(issued);
        return 0;
    }

    // Reads standard input up to the given bound, so a piped
    // stream cannot be buffered without limit before the length
    // checks can run. Returns the trimmed input, or null when it
    // exceeds the bound.
    static async Task<string?> ReadFromStdinAsync(
        int limit, CancellationToken cancellationToken)
    {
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
