using System.CommandLine;

namespace Esolang.Piet.Interpreter;

/// <summary>
/// Extension methods for building the Piet interpreter command-line interface.
/// </summary>
public static class PietInterpreterExtensions
{
    /// <summary>
    /// Builds the root command for the dotnet-piet CLI.
    /// </summary>
    public static T AddPietCommands<T>(this T rootCommand)
        where T : Command
    {
        var inputArgument = new Argument<string?>("path")
        {
            Description = "Path to a Piet image file.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var codelSizeOption = new Option<int>("--codel-size", "-cs")
        {
            DefaultValueFactory = _ => 1,
            Description = "Codel size to use when parsing the image.",
        };
        var asciiPietOption = new Option<bool>("--ascii-piet")
        {
            Description = "Write the parsed program as ascii-piet text without a trailing newline and exit.",
        };
        var asciiPietTextOption = new Option<string?>("--ascii-piet-text")
        {
            Description = "Inline ascii-piet text to execute directly (path can be omitted).",
        };
        var pietPlusPlusOption = new Option<bool>("--piet-plus-plus")
        {
            Description = "Use ascii-piet++ format: interpret --ascii-piet-text as ascii-piet++, and write ascii-piet++ output when --ascii-piet is specified.",
        };

        var outputImageOption = new Option<string?>("--output-image")
        {
            Description = "Write the parsed program as an image file (.png or .ppm; \"-\" for PNG on standard output) instead of executing it.",
        };
        var imageCodelSizeOption = new Option<int?>("--image-codel-size")
        {
            Description = "Pixels per codel in the --output-image image (default 10).",
        };

        var parseCommand = BuildParseCommand(codelSizeOption);
        var colorsCommand = BuildColorsCommand();
        rootCommand.Description = "Run Piet programs from image files.";
        rootCommand.Add(inputArgument);
        rootCommand.Add(codelSizeOption);
        rootCommand.Add(asciiPietOption);
        rootCommand.Add(asciiPietTextOption);
        rootCommand.Add(pietPlusPlusOption);
        rootCommand.Add(outputImageOption);
        rootCommand.Add(imageCodelSizeOption);
        rootCommand.Add(parseCommand);
        rootCommand.Add(colorsCommand);

        rootCommand.Validators.Add(parseResult =>
        {
            var path = parseResult.GetValue(inputArgument);
            var asciiPietText = parseResult.GetValue(asciiPietTextOption);
            var hasPath = !string.IsNullOrWhiteSpace(path);
            var hasAsciiPietText = asciiPietText is not null;

            if (!hasPath && !hasAsciiPietText)
            {
                parseResult.AddError("Specify either path or --ascii-piet-text.");
                return;
            }

            if (hasPath && hasAsciiPietText)
                parseResult.AddError("path and --ascii-piet-text cannot be specified together.");

            if (parseResult.GetValue(asciiPietOption)
                && parseResult.GetValue(outputImageOption) is not null)
                parseResult.AddError("--ascii-piet and --output-image cannot be specified together.");
        });
        rootCommand.SetAction((parseResult, cancellationToken) =>
        {
            var path = parseResult.GetValue(inputArgument);
            var codelSize = parseResult.GetValue(codelSizeOption);
            var asciiPiet = parseResult.GetValue(asciiPietOption);
            var asciiPietText = parseResult.GetValue(asciiPietTextOption);
            var pietPlusPlus = parseResult.GetValue(pietPlusPlusOption);
            var outputImage = parseResult.GetValue(outputImageOption);
            var imageCodelSize = parseResult.GetValue(imageCodelSizeOption);
            return PietCommandActions.RunAsync(path, asciiPietText, codelSize, asciiPiet, pietPlusPlus, outputImage, imageCodelSize, cancellationToken);
        });
        return rootCommand;
    }

    static Command BuildParseCommand(Option<int> codelSizeOption)
    {
        var inputArgument = new Argument<string?>("path")
        {
            Description = "Path to a Piet image or ascii-piet text file.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var asciiPietTextOption = new Option<string?>("--ascii-piet-text")
        {
            Description = "Inline ascii-piet text to convert directly (path can be omitted).",
        };
        var pietPlusPlusOption = new Option<bool>("--piet-plus-plus")
        {
            Description = "Use ascii-piet++ format: interpret text input as ascii-piet++, write ascii-piet++ text, and interpret/render image colors as Piet++ colors with --output-image.",
        };
        var outputImageOption = new Option<string?>("--output-image")
        {
            Description = "Write the parsed program as an image file (.png or .ppm; \"-\" for PNG on standard output) instead of ascii-piet text.",
        };
        var imageCodelSizeOption = new Option<int?>("--image-codel-size")
        {
            Description = "Pixels per codel in the --output-image image (default 10).",
        };

        var parseCommand = new Command("parse", "Convert a Piet source between image and ascii-piet (or ascii-piet++) text: write text without a trailing newline, or an image with --output-image.")
        {
            inputArgument,
            codelSizeOption,
            asciiPietTextOption,
            pietPlusPlusOption,
            outputImageOption,
            imageCodelSizeOption,
        };

        parseCommand.Validators.Add(parseResult =>
        {
            var hasPath = !string.IsNullOrWhiteSpace(parseResult.GetValue(inputArgument));
            var hasAsciiPietText = parseResult.GetValue(asciiPietTextOption) is not null;
            if (!hasPath && !hasAsciiPietText)
                parseResult.AddError("Specify either path or --ascii-piet-text.");
            if (hasPath && hasAsciiPietText)
                parseResult.AddError("path and --ascii-piet-text cannot be specified together.");
        });
        parseCommand.SetAction((parseResult, cancellationToken) =>
        {
            var path = parseResult.GetValue(inputArgument);
            var codelSize = parseResult.GetValue(codelSizeOption);
            var asciiPietText = parseResult.GetValue(asciiPietTextOption);
            var pietPlusPlus = parseResult.GetValue(pietPlusPlusOption);
            var outputImage = parseResult.GetValue(outputImageOption);
            var imageCodelSize = parseResult.GetValue(imageCodelSizeOption);
            return PietCommandActions.ParseAsync(path, asciiPietText, codelSize, pietPlusPlus, outputImage, imageCodelSize, cancellationToken);
        });

        return parseCommand;
    }

    static Command BuildColorsCommand()
    {
        var pietPlusPlusOption = new Option<bool>("--piet-plus-plus")
        {
            Description = "Show the ascii-piet++ character encoding table instead of ascii-piet.",
        };

        var colorsCommand = new Command("colors", "Show the ascii-piet (or ascii-piet++) character encoding table.")
        {
            pietPlusPlusOption,
        };

        colorsCommand.SetAction(parseResult =>
        {
            var pietPlusPlus = parseResult.GetValue(pietPlusPlusOption);
            return PietCommandActions.ColorsAsync(pietPlusPlus);
        });

        return colorsCommand;
    }
}
