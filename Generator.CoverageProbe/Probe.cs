using System.IO.Pipelines;
using Microsoft.Extensions.Logging;

namespace Esolang.Piet.Generator.CoverageProbe;

// Generated-method declarations exercised by Generator.Tests so the
// emitted runtime is executed under the coverage collector. Programs
// are inline ascii-piet / ascii-piet++ data URIs (base64 so the black
// codels, which are spaces, survive verbatim). Each program is a
// one-row block sequence whose color transitions encode commands,
// ending in an L-shaped final block that traps the interpreter.
//
// Piet program A: push 8, dup, multiply, push 1, add, dup, out char,
// out number  ->  "AA" (out number is a single byte)
// Piet program B: in number, in char, add, dup, out number, pop
// Piet program C: subtract/divide/mod/not/greater arithmetic chain
// Piet program D: roll, then out number three times
// Piet program E: all commands. Program W: white slide into a trap.
// Piet++ programs mirror A and B, plus an all-commands program C and
// a white-slide program W.
public static partial class PietProbe
{
    const string ProgramA = "data:text/ascii-piet;base64,dHR0dHR0dHRsaXVtbGlzSiAgICAgICAgICAgICBqako=";
    const string ProgramB = "data:text/ascii-piet;base64,dGFjYWJ2RiAgICBmZkY=";
    const string ProgramC = "data:text/ascii-piet;base64,dHR0dHR0dHR0dHR0dHR0dHR0dHRsbGxsbGxkdnVpaWlpYWRhc3Nzc3NrZW5tYWFhYWFhYXF2dWlRICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgcXFR";
    const string ProgramD = "data:text/ascii-piet;base64,dGxsZGRkdHR0bGRxa2JWICAgICAgICAgICAgdnZW";
    // All-commands program: arithmetic, divide/mod by zero, stack,
    // roll, pointer/switch, input.
    const string ProgramE = "data:text/ascii-piet;base64,dHR0dHR0bGxsZGZ0dHR0dHRsbGxkdmxsbGxsbGRkZHRmdHR0dHR0dGxsZGJ2dnZ2dnZ2bm5uZnNqampqampqamJiYmJiYmJicnJycnJycnJqY2Vxa2tra2tra2tjY2NjY2NjY3Nzc3Nzc3Nza2F0bWFxaWVuZGRkZGR0YnZ2dm5uZmFzc2tra2NkdXV1dXV1dW1rYnZ2dnZ2dnZubm5ubm5ubm5mbmR0dGxsbGRkZHRsYXNqZmZmZnZpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWFrY2xsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGRtbWVqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqYm51aWtSICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgcnJS";

    [GeneratePietMethod(ProgramA)]
    public static partial string RunSync();

    [GeneratePietMethod(ProgramB)]
    public static partial string RunSyncWithInput(string input);

    [GeneratePietMethod(ProgramC)]
    public static partial void RunSyncToTextWriter(TextWriter output);

    [GeneratePietMethod(ProgramD)]
    public static partial void RunSyncWithLogger(TextWriter output, ILogger logger);

    [GeneratePietMethod(ProgramA)]
    public static partial Task<string> RunAsync(CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramB)]
    public static partial ValueTask<string> RunValueTaskAsync(string input, CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramA)]
    public static partial IEnumerable<byte> RunEnumerable();

    [GeneratePietMethod(ProgramB)]
    public static partial IAsyncEnumerable<byte> RunAsyncEnumerable(string input, CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramB)]
    public static partial string RunWithTextReader(TextReader input);

    [GeneratePietMethod(ProgramB)]
    public static partial string RunWithPipeReader(PipeReader input);

    [GeneratePietMethod(ProgramA)]
    public static partial void RunWithPipeWriter(PipeWriter output);

    [GeneratePietMethod(ProgramC)]
    public static partial Task<string> RunArithmeticAsync(CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramC)]
    public static partial IEnumerable<byte> RunArithmeticEnumerable();

    [GeneratePietMethod(ProgramD)]
    public static partial IAsyncEnumerable<byte> RunRollAsyncEnumerable(CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramE)]
    public static partial string RunAllCommands(string input);

    [GeneratePietMethod(ProgramE)]
    public static partial Task<string> RunAllCommandsAsync(string input, CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramE)]
    public static partial IEnumerable<byte> RunAllCommandsEnumerable(string input);

    [GeneratePietMethod(ProgramE)]
    public static partial IAsyncEnumerable<byte> RunAllCommandsAsyncEnumerable(string input, CancellationToken cancellationToken = default);

    // In number, in number, add, dup, out number, pop.
    const string ProgramF = "data:text/ascii-piet;base64,dGFqa25kTCAgICBsbEw=";

    [GeneratePietMethod(ProgramF)]
    public static partial string RunTwoNumbers(PipeReader input);

    const string ProgramW = "data:text/ascii-piet;base64,dCBsTHQ/bEwgIGxM";

    [GeneratePietMethod(ProgramW)]
    public static partial string RunWhiteSlide();

    [GeneratePietMethod(ProgramW)]
    public static partial Task<string> RunWhiteSlideAsync(CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramW)]
    public static partial IEnumerable<byte> RunWhiteSlideEnumerable();

    [GeneratePietMethod(ProgramW)]
    public static partial IAsyncEnumerable<byte> RunWhiteSlideAsyncEnumerable(CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramB)]
    public static partial void RunInputWithoutInterface();

    [GeneratePietMethod(ProgramB)]
    public static partial Task RunInputWithoutInterfaceAsync(CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramA)]
    public static partial void RunOutputWithoutInterface();

    // LightRed, White, Black: the white slide runs into black and
    // execution ends without output.
    [GeneratePietMethod("data:text/ascii-piet;base64,dD9A")]
    public static partial string RunWhiteSlideBlocked();

    [GeneratePietMethod(ProgramB)]
    public static partial Task<string> RunWithPipeReaderAsync(PipeReader input, CancellationToken cancellationToken = default);
}

public static partial class PietPlusPlusProbe
{
    const string ProgramA = "data:text/ascii-piet++;base64,a2tra2tra2tBQjRramtXY3wgICAgICAgICAgICAgY2NjfA==";
    const string ProgramB = "data:text/ascii-piet++;base64,azliZWJoMXwgICAgMTExfA==";
    // All-commands program: arithmetic, divide/mod by zero, stack,
    // nested-stack navigation and guards, pointer/toggle, input.
    const string ProgramC = "data:text/ascii-piet++;base64,a2tra2trQUFBUVA5OTk5OTlwcHBGVWVlZWVlZXV1dUtkZmZmZmZmZnZ2THlRUVFRUVFRNDQ0a29LS0tLS1NhczJDVVVVVVU4SU9PTzIyMmlqRkZWVlY5dXd3d01NMFFhYWFhYWFhYXFjWDFqampqampqanpwdHZSWnVoQUFBQUFBQVFSN3R0dHR0dHRKSkpKSkpKSkpaSkw3N25ubkRERFQ3b0tNNkM3dHR0dHR0dEpIMG1BV0V1d3d3d3d3d01NTU1NTU1NTTBOZkJQOURvYW9aZGR0cmJYckp0dHR0SjAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwZ1M2VlZWVlZWVlZWVlZWVlZWVlZWVlZWVlZWVlZWVlZWVlZWVlZWVlZWVlZWVlZWVlZWVlZWVlZWVlZWVlZWVlZWVlZWOUhIWHl5eXl5eXl5eXl5eXl5eXl5eXl5eXl5eXl5eXl5eXl5eXl5eXl5eXl5eXl5eXl5eXl5eXl5eXl5eXl5eXl5eXl5eXlPazlyaFB8ICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICBQUFB8";

    [GeneratePietMethod(ProgramA, language: LanguageType.PietPlusPlus)]
    public static partial string RunSync();

    [GeneratePietMethod(ProgramB, language: LanguageType.PietPlusPlus)]
    public static partial string RunSyncWithInput(string input);

    [GeneratePietMethod(ProgramA, language: LanguageType.PietPlusPlus)]
    public static partial Task<string> RunAsync(CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramB, language: LanguageType.PietPlusPlus)]
    public static partial ValueTask<string> RunValueTaskAsync(string input, CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramA, language: LanguageType.PietPlusPlus)]
    public static partial IEnumerable<byte> RunEnumerable();

    [GeneratePietMethod(ProgramB, language: LanguageType.PietPlusPlus)]
    public static partial IAsyncEnumerable<byte> RunAsyncEnumerable(string input, CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramA, language: LanguageType.PietPlusPlus)]
    public static partial void RunSyncWithLogger(TextWriter output, ILogger logger);

    [GeneratePietMethod(ProgramA, language: LanguageType.PietPlusPlus)]
    public static partial string RunSyncWithCancellation(CancellationToken cancellationToken);

    [GeneratePietMethod(ProgramA, language: LanguageType.PietPlusPlus)]
    public static partial IEnumerable<byte> RunEnumerableWithCancellation(CancellationToken cancellationToken);

    [GeneratePietMethod(ProgramA, language: LanguageType.PietPlusPlus)]
    public static partial Task<string> RunAsyncWithLogger(ILogger logger, CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramA, language: LanguageType.PietPlusPlus)]
    public static partial IEnumerable<byte> RunEnumerableWithLogger(ILogger logger);

    [GeneratePietMethod(ProgramA, language: LanguageType.PietPlusPlus)]
    public static partial IAsyncEnumerable<byte> RunAsyncEnumerableWithLogger(ILogger logger, CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramA, language: LanguageType.PietPlusPlus)]
    public static partial void RunSyncWithLoggerAndCancellation(TextWriter output, ILogger logger, CancellationToken cancellationToken);

    [GeneratePietMethod(ProgramA, language: LanguageType.PietPlusPlus)]
    public static partial IEnumerable<byte> RunEnumerableWithLoggerAndCancellation(ILogger logger, CancellationToken cancellationToken);

    [GeneratePietMethod(ProgramC, language: LanguageType.PietPlusPlus)]
    public static partial string RunAllCommands(string input);

    [GeneratePietMethod(ProgramC, language: LanguageType.PietPlusPlus)]
    public static partial Task<string> RunAllCommandsAsync(string input, CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramC, language: LanguageType.PietPlusPlus)]
    public static partial IEnumerable<byte> RunAllCommandsEnumerable(string input);

    [GeneratePietMethod(ProgramC, language: LanguageType.PietPlusPlus)]
    public static partial IAsyncEnumerable<byte> RunAllCommandsAsyncEnumerable(string input, CancellationToken cancellationToken = default);

    const string ProgramW = "data:text/ascii-piet++;base64,ayBsbHxrfmxsfCAgbGx8";

    [GeneratePietMethod(ProgramW, language: LanguageType.PietPlusPlus)]
    public static partial string RunWhiteSlide();

    [GeneratePietMethod(ProgramW, language: LanguageType.PietPlusPlus)]
    public static partial Task<string> RunWhiteSlideAsync(CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramW, language: LanguageType.PietPlusPlus)]
    public static partial IEnumerable<byte> RunWhiteSlideEnumerable();

    [GeneratePietMethod(ProgramW, language: LanguageType.PietPlusPlus)]
    public static partial IAsyncEnumerable<byte> RunWhiteSlideAsyncEnumerable(CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramB, language: LanguageType.PietPlusPlus)]
    public static partial void RunInputWithoutInterface();

    [GeneratePietMethod(ProgramB, language: LanguageType.PietPlusPlus)]
    public static partial Task RunInputWithoutInterfaceAsync(CancellationToken cancellationToken = default);

    [GeneratePietMethod(ProgramA, language: LanguageType.PietPlusPlus)]
    public static partial void RunOutputWithoutInterface();

    // Color, White, Black: the white slide runs into black and
    // execution ends without output.
    [GeneratePietMethod("data:text/ascii-piet++;base64,a34g", language: LanguageType.PietPlusPlus)]
    public static partial string RunWhiteSlideBlocked();
}
