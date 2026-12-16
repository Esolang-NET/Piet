using Esolang.Piet.Parser;
using Esolang.Piet.Processor;
using Esolang.Processor;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Esolang.Piet.Interpreter.Mcp;

/// <summary>
/// Structured result of a single <c>piet_run</c> MCP tool call.
/// </summary>
/// <param name="Status">
/// One of <c>completed</c>, <c>step_limit</c>, <c>timeout</c>,
/// <c>output_limit</c>, <c>invalid_request</c>, <c>parse_error</c>, or
/// <c>runtime_error</c>.
/// </param>
/// <param name="OutputText">Program output as text (character output as-is, number output followed by a newline).</param>
/// <param name="Steps">Number of executed steps (one step is one move to the next color block, including white slides).</param>
/// <param name="Truncated">Whether output was cut off by the output limit.</param>
/// <param name="Error">Error detail, or <see langword="null"/> on success.</param>
public sealed record PietRunResult(
    [property: JsonPropertyName("status")]
    [property: Description("Outcome of the run: one of completed, step_limit, timeout, output_limit, invalid_request, parse_error, or runtime_error. Always check this field: run outcomes are reported in this structured result and do not set the MCP result's isError flag.")]
    string Status,
    [property: JsonPropertyName("outputText")]
    [property: Description("Program output as text. Character output is appended as-is; number output is appended as decimal digits followed by a newline.")]
    string OutputText,
    [property: JsonPropertyName("truncated")]
    [property: Description("Whether output was cut off by the maxOutputBytes limit.")]
    bool Truncated,
    [property: JsonPropertyName("error")]
    [property: Description("Error or limit detail, or null when status is completed.")]
    string? Error,
    [property: JsonPropertyName("steps")]
    [property: Description("Number of executed steps. One step is one successful move to the next color block, including leaving white and sliding through white; blocked move attempts do not count. Equals the effective step limit when status is step_limit.")]
    long Steps);

/// <summary>
/// Source-generated JSON metadata for the MCP tool surface (Native AOT safe).
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PietRunResult))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(int?))]
[JsonSerializable(typeof(long?))]
sealed partial class PietMcpJsonContext : JsonSerializerContext;

/// <summary>
/// MCP tools exposed by <c>dotnet-piet-mcp</c>.
/// </summary>
[McpServerToolType]
public static class PietMcpTools
{
    /// <summary>Default maximum number of executed steps.</summary>
    public const long DefaultMaxSteps = 10_000_000;
    /// <summary>Server-side cap for the maximum number of executed steps.</summary>
    public const long MaxStepsCap = 100_000_000;
    /// <summary>Default execution timeout in milliseconds.</summary>
    public const int DefaultTimeoutMs = 5_000;
    /// <summary>Server-side cap for the execution timeout in milliseconds.</summary>
    public const int TimeoutMsCap = 30_000;
    /// <summary>Default maximum number of output bytes returned.</summary>
    public const int DefaultMaxOutputBytes = 65_536;
    /// <summary>Server-side cap for the maximum number of output bytes returned.</summary>
    public const int MaxOutputBytesCap = 1_048_576;
    /// <summary>Maximum accepted source length in characters.</summary>
    public const int MaxSourceLength = 1_000_000;
    /// <summary>
    /// Maximum accepted expanded program size in codels (width x height after
    /// the parser pads every row to the widest row). Aligned with
    /// <see cref="MaxSourceLength"/>: without it, a short source with one long
    /// row and many short rows would expand to a far larger rectangle than
    /// the source length suggests.
    /// </summary>
    public const int MaxCodels = 1_000_000;
    /// <summary>Maximum accepted input length in characters.</summary>
    public const int MaxInputLength = 65_536;

    /// <summary>Format name for ascii-piet text source (standard Piet).</summary>
    public const string AsciiPietFormat = "ascii-piet";
    /// <summary>Format name for ascii-piet++ text source (Piet++ language).</summary>
    public const string AsciiPietPlusPlusFormat = "ascii-piet++";

    /// <summary>
    /// Runs a Piet program once (one-shot, no session) and returns its output.
    /// </summary>
    /// <param name="source">Piet source code as ascii-piet (default) or ascii-piet++ text, one character per codel.</param>
    /// <param name="format">"ascii-piet" (default, standard Piet) or "ascii-piet++" (Piet++ language).</param>
    /// <param name="input">Optional input text. Character input consumes one character; number input consumes one line and parses it as an integer. Reads past the end push nothing.</param>
    /// <param name="timeoutMs">Execution timeout in milliseconds (default 5000, capped at 30000).</param>
    /// <param name="maxOutputBytes">Maximum output bytes returned, counted as UTF-8 bytes (default 65536, capped at 1048576).</param>
    /// <param name="maxSteps">Maximum executed steps (default 10000000, capped at 100000000).</param>
    /// <param name="cancellationToken">Cancellation token supplied by the MCP host.</param>
    /// <returns>The structured run result.</returns>
    [McpServerTool(
        Name = "piet_run",
        Title = "Run Piet",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(PietRunResult))]
    [Description("Run a Piet program once from ascii-piet text source (or ascii-piet++ text for the Piet++ language, via the format parameter) and return its output. " +
        "Image input is not supported; source is text, one character per codel. " +
        "Input is supplied up front: character input consumes one character from input, number input consumes one line and parses it as an integer; " +
        "reads past the end (or an unparsable number line) push nothing. " +
        "Character output is appended as-is and number output as decimal digits followed by a newline. " +
        "Character I/O is BMP-only: characters outside the Basic Multilingual Plane do not round-trip. " +
        "Execution is bounded by maxSteps, timeoutMs, and maxOutputBytes (server-side caps apply). " +
        "One step is one successful move to the next color block, including white slides; blocked move attempts do not count. " +
        "There is no interactive I/O or session state. Check the status field of the result for the outcome.")]
    public static async Task<PietRunResult> RunAsync(
        [Description("Piet source code as text, one character per codel, in the format selected by the format parameter. At most 1000000 characters, and the expanded width x height rectangle at most 1000000 codels.")] string source,
        [Description("Source format: \"ascii-piet\" (default, standard Piet) or \"ascii-piet++\" (Piet++ language).")] string? format = null,
        [Description("Optional input text (at most 65536 characters). Character input consumes one character (BMP only; non-BMP characters do not round-trip); number input consumes one line and parses it as an integer. Reads past the end push nothing.")] string? input = null,
        [Description("Execution timeout in milliseconds, including source parsing. Default 5000, capped at 30000.")] int? timeoutMs = null,
        [Description("Maximum output bytes returned, counted as UTF-8 bytes. Default 65536, capped at 1048576.")] int? maxOutputBytes = null,
        [Description("Maximum executed steps. One step is one successful move to the next color block, including white slides. Default 10000000, capped at 100000000.")] long? maxSteps = null,
        CancellationToken cancellationToken = default)
    {
        if (source is null)
            return Invalid("source is required.");
        if (source.Length > MaxSourceLength)
            return Invalid($"source must be at most {MaxSourceLength} characters.");
        if (input is not null && input.Length > MaxInputLength)
            return Invalid($"input must be at most {MaxInputLength} characters.");
        if (maxSteps is <= 0 || timeoutMs is <= 0 || maxOutputBytes is <= 0)
            return Invalid("maxSteps, timeoutMs, and maxOutputBytes must be positive when specified.");

        var normalizedFormat = format?.Trim().ToLowerInvariant();
        bool pietPlusPlus;
        if (normalizedFormat is null or "" or AsciiPietFormat)
            pietPlusPlus = false;
        else if (normalizedFormat is AsciiPietPlusPlusFormat)
            pietPlusPlus = true;
        else
            return Invalid($"format must be \"{AsciiPietFormat}\" or \"{AsciiPietPlusPlusFormat}\".");

        if (!HasAcceptableDimensions(source, pietPlusPlus))
            return Invalid(
                $"source expands to more than {MaxCodels} codels (width x height after row padding).");

        var effectiveMaxSteps = Math.Min(maxSteps ?? DefaultMaxSteps, MaxStepsCap);
        var effectiveTimeoutMs = Math.Min(timeoutMs ?? DefaultTimeoutMs, TimeoutMsCap);
        var effectiveMaxOutputBytes = Math.Min(maxOutputBytes ?? DefaultMaxOutputBytes, MaxOutputBytesCap);

        // The processor loop never yields for non-I/O instructions, so run it on a
        // worker thread to keep the MCP transport responsive to cancellation.
        return await Task.Run(
            () => RunCore(source, pietPlusPlus, input ?? string.Empty, effectiveMaxSteps, effectiveTimeoutMs, effectiveMaxOutputBytes, cancellationToken),
            CancellationToken.None).ConfigureAwait(false);
    }

    static PietRunResult Invalid(string error)
        => new("invalid_request", string.Empty, false, error, 0);

    // Internal so tests can pass a pre-cancelled timeout token and
    // exercise the parse-timeout path deterministically instead of
    // racing a 1 ms budget against the parser.
    internal static async Task<PietRunResult> RunCore(
        string source,
        bool pietPlusPlus,
        string input,
        long maxSteps,
        int timeoutMs,
        int maxOutputBytes,
        CancellationToken cancellationToken,
        CancellationToken? timeoutTokenOverride = null)
    {
        // Start the timeout budget before parsing so parse time counts
        // against timeoutMs. The parsers check the token per character;
        // the dimension cap bounds the uninterruptible padding step.
        using var timeoutSource = timeoutTokenOverride is null
            ? new CancellationTokenSource(timeoutMs)
            : null;
        var timeoutToken = timeoutTokenOverride ?? timeoutSource!.Token;
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutToken);
        var token = linkedSource.Token;

        PietProgram program;
        try
        {
            if (source.Any(static c => c > 0x7F))
                return new PietRunResult("parse_error", string.Empty, false,
                    "source must be ASCII text (one character per codel).", 0);
            var bytes = Encoding.ASCII.GetBytes(source);
            program = pietPlusPlus
                ? AsciiPietPlusPlusParser.Parse(bytes, codelSize: 1, token)
                : AsciiPietParser.Parse(bytes, codelSize: 1, token);
        }
        catch (OperationCanceledException) when (timeoutToken.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return new PietRunResult("timeout", string.Empty, false,
                $"Execution timed out after {timeoutMs} ms.", 0);
        }
        // Caller cancellation matches neither filter and propagates.
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
        {
            return new PietRunResult("parse_error", string.Empty, false, ex.Message, 0);
        }

        var output = new StringBuilder();
        var outputBytes = 0;
        var truncated = false;
        string status;
        string? error = null;

        var inputIndex = 0;
        var context = new PietContext(program, pietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet) { MaxSteps = maxSteps };
        try
        {
            var processor = new PietProcessor(context);
            await foreach (var ioEvent in processor.RunAsyncEnumerable(cancellationToken: token).ConfigureAwait(false))
            {
                switch (ioEvent)
                {
                    case IOEvent.InputCharEvent inputChar:
                        if (inputIndex < input.Length)
                            inputChar.Write(input[inputIndex++]);
                        break;
                    case IOEvent.InputIntEvent inputInt:
                        if (TryReadInputInt(input, ref inputIndex, out var value))
                            inputInt.Write(value);
                        break;
                    case IOEvent.OutputCharEvent outputChar:
                        if (!TryAppend(output, outputChar.Output.ToString(), maxOutputBytes, ref outputBytes))
                        {
                            truncated = true;
                            return Result("output_limit", output, context.Steps, truncated,
                                $"Output limit of {maxOutputBytes} bytes reached.");
                        }
                        break;
                    case IOEvent.OutputIntEvent outputInt:
                        var text = outputInt.Output.ToString(CultureInfo.InvariantCulture) + "\n";
                        if (!TryAppend(output, text, maxOutputBytes, ref outputBytes))
                        {
                            truncated = true;
                            return Result("output_limit", output, context.Steps, truncated,
                                $"Output limit of {maxOutputBytes} bytes reached.");
                        }
                        break;
                    case IOEvent.EndEvent:
                        break;
                }
            }

            // The processor yields a normal End event even when cancelled, so
            // distinguish timeout by our own cancellation state.
            if (timeoutToken.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                status = "timeout";
                error = $"Execution timed out after {timeoutMs} ms.";
            }
            else if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
            else
            {
                status = "completed";
            }
        }
        catch (PietStepLimitException)
        {
            status = "step_limit";
            error = $"Step limit of {maxSteps} reached.";
        }
        // The processor exits gracefully on cancellation, which is
        // distinguished after the loop above; the filter keeps the
        // caller-cancellation throw from becoming a runtime_error.
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            status = "runtime_error";
            error = ex.Message;
        }

        return Result(status, output, context.Steps, truncated, error);

        static PietRunResult Result(string status, StringBuilder output, long steps, bool truncated, string? error)
            => new(status, output.ToString(), truncated, error, steps);
    }

    // Validates the expanded rectangle size (widest row x row count) before
    // parsing. Both parsers pad every row to the widest row, so a source
    // well under the character cap could otherwise expand to billions of
    // codels. Row splitting mirrors the parsers exactly: actual newlines are
    // ignored and rows end at embedded end-of-line marker characters
    // (uppercase color letters / '@' / '_' for ascii-piet, where the marker
    // is itself a codel; '|' / '@' for ascii-piet++, where it is not and
    // consecutive markers produce no empty rows). Unknown characters defer
    // to the parser's parse_error: it throws before padding, so deferring
    // cannot reintroduce the expansion.
    static bool HasAcceptableDimensions(string source, bool pietPlusPlus)
    {
        long width = 0;
        long height = 0;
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
                        height++;
                        width = Math.Max(width, current);
                        current = 0;
                    }
                    continue;
                }
                if (!IsAsciiPietPlusPlusCodel(ch))
                    return true;
                current++;
            }
            else
            {
                if (!IsAsciiPietCodel(ch, out var isEndOfLine))
                    return true;
                if (current == 0)
                    height++;
                current++;
                width = Math.Max(width, current);
                if (isEndOfLine)
                    current = 0;
            }
        }
        if (pietPlusPlus && current > 0)
        {
            height++;
            width = Math.Max(width, current);
        }
        return width * height <= MaxCodels;
    }

    static bool IsAsciiPietCodel(char ch, out bool isEndOfLine)
    {
        // Mirrors AsciiPietParser's character table.
        isEndOfLine = ch is '@' or '_' or >= 'A' and <= 'F' or >= 'I' and <= 'N' or >= 'Q' and <= 'V';
        return isEndOfLine
            || ch is ' ' or '?' or >= 'a' and <= 'f' or >= 'i' and <= 'n' or >= 'q' and <= 'v';
    }

    static bool IsAsciiPietPlusPlusCodel(char ch)
        // Mirrors AsciiPietPlusPlusParser's character table.
        => ch is ' ' or '~' or >= '0' and <= '9' or >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    // Consumes one line from the input and parses it as an integer, matching the
    // console interpreter's ReadLine + int.TryParse behavior. Returns false at
    // end of input or when the line does not parse; nothing is pushed then.
    static bool TryReadInputInt(string input, ref int inputIndex, out int value)
    {
        value = 0;
        if (inputIndex >= input.Length)
            return false;
        var lineEnd = input.IndexOf('\n', inputIndex);
        var line = lineEnd < 0
            ? input[inputIndex..]
            : input[inputIndex..lineEnd];
        inputIndex = lineEnd < 0 ? input.Length : lineEnd + 1;
        return int.TryParse(line.TrimEnd('\r'), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    // Appends as much of text as fits within the UTF-8 byte limit. Returns
    // false when text did not fit entirely (output limit reached).
    static bool TryAppend(StringBuilder output, string text, int maxOutputBytes, ref int outputBytes)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            var runeBytes = rune.Utf8SequenceLength;
            if (outputBytes + runeBytes > maxOutputBytes)
                return false;
            output.Append(rune.ToString());
            outputBytes += runeBytes;
        }
        return true;
    }
}

/// <summary>
/// Hosts the Piet MCP server over stdio.
/// </summary>
public static class PietMcpServer
{
    /// <summary>
    /// Runs the MCP server on stdin/stdout until the client disconnects or
    /// <paramref name="cancellationToken"/> is cancelled. Nothing is written to
    /// stdout except MCP protocol messages.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Process exit code.</returns>
    // Stdio entry point: binds the server to this process's stdin/stdout,
    // so it cannot run in-process without hijacking the test runner's
    // stdio. The server loop itself is covered through the internal
    // RunAsync(ITransport, ...) overload over pipe transports.
    [ExcludeFromCodeCoverage]
    public static async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        var options = CreateOptions();
        var transport = new StdioServerTransport(options, loggerFactory: null);
        return await RunAsync(transport, options, cancellationToken).ConfigureAwait(false);
    }

    internal static McpServerOptions CreateOptions()
    {
        var serializerOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = PietMcpJsonContext.Default,
        };

        return new McpServerOptions
        {
            ServerInfo = new Implementation
            {
                Name = "dotnet-piet-mcp",
                Title = "Piet (Esolang-NET)",
                Version = ServerVersion,
            },
            ServerInstructions =
                "Use piet_run to execute Piet programs from ascii-piet text source " +
                "(or ascii-piet++ text for Piet++) and verify their output. " +
                "Execution is one-shot and bounded by step, time, and output limits.",
            ToolCollection =
            [
                // Explicit registration only; no assembly scanning (Native AOT).
                McpServerTool.Create(
                    (Func<string, string?, string?, int?, int?, long?, CancellationToken, Task<PietRunResult>>)PietMcpTools.RunAsync,
                    new McpServerToolCreateOptions { SerializerOptions = serializerOptions }),
            ],
        };
    }

    internal static async Task<int> RunAsync(ITransport transport, McpServerOptions options, CancellationToken cancellationToken = default)
    {
        await using var server = McpServer.Create(transport, options, loggerFactory: null, serviceProvider: null);
        await RunQuietlyAsync(server, cancellationToken).ConfigureAwait(false);
        return 0;
    }

    // Defensive: McpServer.RunAsync currently completes gracefully on
    // cancellation, so the catch is unreachable through the SDK today.
    // It stays so a future SDK that propagates cancellation still exits
    // quietly on Ctrl+C / host shutdown instead of dumping a stack trace.
    [ExcludeFromCodeCoverage]
    static async Task RunQuietlyAsync(McpServer server, CancellationToken cancellationToken)
    {
        try
        {
            await server.RunAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Ctrl+C / host shutdown: exit quietly.
        }
    }

    static string ServerVersion
    {
        get
        {
            var assembly = typeof(PietMcpServer).Assembly;
            return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? assembly.GetName().Version?.ToString(3)
                ?? "0.0.0";
        }
    }
}
