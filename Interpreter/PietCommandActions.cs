using Esolang.Interpreter;
using Esolang.Piet.Interpreter.Step;
using Esolang.Piet.Parser;
using Esolang.Piet.Processor;
using System.Text;

namespace Esolang.Piet.Interpreter;

static class PietCommandActions
{
    public static async Task<int> RunAsync(string? path, string? asciiPietText, int codelSize, bool asciiPiet, bool pietPlusPlus, string? outputImage, int? imageCodelSize, string? state, long? maxSteps, string? input, bool json, int? timeoutMs, long? maxOutputBytes, CancellationToken cancellationToken)
    {
        // Any of the limited-form options switches the root command
        // from console execution to the shared piet_run core
        // (state-token resume, step/time/output bounds, --input
        // text, --json result). Without them the behavior below is
        // unchanged.
        if (state is not null || maxSteps is not null
            || input is not null || json || timeoutMs is not null
            || maxOutputBytes is not null)
        {
            if (asciiPiet || outputImage is not null)
                return PietStepCommandActions.WriteRunResult(
                    PietStepEngine.InvalidRun(
                        "--ascii-piet and --output-image cannot be combined with --state, --max-steps, --input, --json, --timeout-ms, or --max-output-bytes."),
                    json);
            return await PietStepCommandActions.RunLimitedAsync(
                path, asciiPietText, codelSize, pietPlusPlus, state,
                maxSteps, input, json, timeoutMs, maxOutputBytes,
                cancellationToken);
        }

        var (program, language) = LoadProgram(
            path, asciiPietText, codelSize, pietPlusPlus,
            interpretImageAsPietPlusPlus: outputImage is not null,
            cancellationToken);

        if (outputImage is not null)
            return await WriteImageAsync(
                program, language, outputImage, imageCodelSize, cancellationToken);
        if (asciiPiet)
            return pietPlusPlus || language == LanguageType.PietPlusPlus ? WriteAsciiPietPlusPlus(program) : await WriteAsciiPietAsync(program);

        var processor = new PietProcessor(program, language);
        return await processor.RunToConsoleAsync(cancellationToken);
    }

    public static async Task<int> ParseAsync(string? path, string? asciiPietText, int codelSize, bool pietPlusPlus, string? outputImage, int? imageCodelSize, CancellationToken cancellationToken = default)
    {
        var (program, language) = LoadProgram(
            path, asciiPietText, codelSize, pietPlusPlus,
            interpretImageAsPietPlusPlus: true,
            cancellationToken);
        if (outputImage is not null)
            return await WriteImageAsync(
                program, language, outputImage, imageCodelSize, cancellationToken);
        return pietPlusPlus || language == LanguageType.PietPlusPlus ? WriteAsciiPietPlusPlus(program) : await WriteAsciiPietAsync(program);
    }

    // Loads a program from inline text or a file and reports the
    // language its colors belong to. Text follows --piet-plus-plus;
    // .appp/.txt2 files are ascii-piet++ by extension. For other
    // files the flag only selects the ascii-piet++ text output
    // format (the program is parsed and executed as Piet), except
    // when rendering an image, where it also interprets the image
    // colors as Piet++ colors so the conversion round-trips.
    internal static (PietProgram Program, LanguageType Language) LoadProgram(
        string? path,
        string? asciiPietText,
        int codelSize,
        bool pietPlusPlus,
        bool interpretImageAsPietPlusPlus,
        CancellationToken cancellationToken)
    {
        if (asciiPietText is not null)
        {
            if (asciiPietText.Any(static c => c > 0x7F))
                throw new InvalidDataException("ascii-piet text must be ASCII.");
            var bytes = Encoding.ASCII.GetBytes(asciiPietText);
            var program = PietParser.Parse(bytes, pietPlusPlus ? ".appp" : ".txt", codelSize, cancellationToken);
            return (program, pietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet);
        }

        var ext = Path.GetExtension(path!);
        if (ext.Equals(".appp", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".txt2", StringComparison.OrdinalIgnoreCase))
            return (PietParser.Parse(path!, codelSize, cancellationToken), LanguageType.PietPlusPlus);
        if (pietPlusPlus && interpretImageAsPietPlusPlus)
        {
            var bytes = File.ReadAllBytes(path!);
            var isText = ext.Equals(".txt", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".ap", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".ascii-piet", StringComparison.OrdinalIgnoreCase);
            if (isText)
                return (PietParser.Parse(bytes, ".appp", codelSize, cancellationToken), LanguageType.PietPlusPlus);
            if (PietParser.TryParse(bytes, ext.ToLowerInvariant(), codelSize, LanguageType.PietPlusPlus, out var program, cancellationToken))
                return (program, LanguageType.PietPlusPlus);
            throw new InvalidDataException(
                $"Image pixels do not match the Piet++ colors: {path}");
        }
        return (PietParser.Parse(path!, codelSize, cancellationToken), LanguageType.Piet);
    }

    // Writes the program as an image: PNG for .png and "-", PPM
    // (P3) for .ppm. The default scale is 10 pixels per codel so
    // the image stays visible; --image-codel-size overrides it.
    static async Task<int> WriteImageAsync(
        PietProgram program,
        LanguageType language,
        string outputImage,
        int? imageCodelSize,
        CancellationToken cancellationToken)
    {
        var codelSize = imageCodelSize ?? 10;
        byte[] bytes;
        if (outputImage == "-"
            || outputImage.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            bytes = PietImageEncoder.EncodePng(program, language, codelSize, cancellationToken);
        else if (outputImage.EndsWith(".ppm", StringComparison.OrdinalIgnoreCase))
            bytes = PietImageEncoder.EncodePpm(program, language, codelSize, cancellationToken);
        else
            throw new ArgumentException(
                $"Unsupported output image format: {outputImage} (use .png, .ppm, or - for PNG on standard output).",
                nameof(outputImage));
        if (outputImage == "-")
        {
            await using var stdout = Console.OpenStandardOutput();
            await stdout.WriteAsync(bytes, cancellationToken);
        }
        else
        {
            await File.WriteAllBytesAsync(outputImage, bytes, cancellationToken);
        }
        return 0;
    }

    public static Task<int> ColorsAsync(bool pietPlusPlus)
    {
        if (pietPlusPlus)
            WriteAsciiPietPlusPlusTable();
        else
            WriteAsciiPietTable();
        return Task.FromResult(0);
    }

    static Task<int> WriteAsciiPietAsync(PietProgram program)
    {
        Console.Out.Write(AsciiPietFormatter.Format(program));
        return Task.FromResult(0);
    }

    static int WriteAsciiPietPlusPlus(PietProgram program)
    {
        Console.Out.Write(AsciiPietPlusPlusFormatter.Format(program));
        return 0;
    }

    static void WriteAsciiPietTable()
    {
        Console.WriteLine("ascii-piet color encoding:");
        Console.WriteLine($"{"Color",-16}  {"Char",5}  {"EOL",5}  {"Hex",7}");
        foreach (var entry in PietColorTable.Entries(LanguageType.Piet))
            Console.WriteLine($"{entry.DisplayName,-16}  {$"'{entry.Character}'",5}  {$"'{entry.EndOfLineCharacter}'",5}  {entry.Hex,7}");
    }

    static void WriteAsciiPietPlusPlusTable()
    {
        Console.WriteLine("ascii-piet++ color encoding:");
        Console.WriteLine($"{"Index",5}  {"Char",5}  {"Hex",7}");
        foreach (var entry in PietColorTable.Entries(LanguageType.PietPlusPlus))
        {
            var suffix = entry.Index switch
            {
                0 => "  (Black)",
                63 => "  (White)",
                _ => string.Empty,
            };
            Console.WriteLine($"{entry.Index,5}  {$"'{entry.Character}'",5}  {entry.Hex,7}{suffix}");
        }
        Console.WriteLine($"{"EOL",-5}  {"'|' / '@'",5}  (row separators; CR/LF are ignored)");
    }
}
