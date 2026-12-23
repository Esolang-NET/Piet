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
            Description = "Path to a Piet image or ascii-piet text file (omit when resuming with --state).",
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
            Description = "Use ascii-piet++ format: interpret --ascii-piet-text as ascii-piet++ (Piet++ language; .appp/.txt2 files are Piet++ by extension), and write ascii-piet++ output when --ascii-piet is specified. Other files still execute as Piet; when converting with --output-image, their colors are interpreted as Piet++ colors.",
        };

        var outputImageOption = new Option<string?>("--output-image")
        {
            Description = "Write the parsed program as an image file (.png or .ppm; \"-\" for PNG on standard output) instead of executing it.",
        };
        var imageCodelSizeOption = new Option<int?>("--image-codel-size")
        {
            Description = "Pixels per codel in the --output-image image (default 10).",
        };

        var stateOption = new Option<string?>("--state")
        {
            Description = "State token from a previous step/run result to resume from (path and --ascii-piet-text may be omitted when the token embeds the source; a supplied source must match the token).",
        };
        var maxStepsOption = new Option<long?>("--max-steps")
        {
            Description = "Maximum steps to execute in this run (with --state, additional steps beyond the token's cumulative count). Specifying --state, --max-steps, --input, --json, --timeout-ms, or --max-output-bytes switches to the limited form: input is supplied up front, and the status and state token are reported on standard error (or as JSON with --json). Exit codes in the limited form: 0 completed/step_limit/output_limit, 124 timeout, 1 error.",
        };
        var inputOption = new Option<string?>("--input")
        {
            Description = "Input text supplied up front (\"-\" reads standard input in full); reads past the end push nothing. With --state, only the appended input beyond the token's inputConsumed.",
        };
        var jsonOption = new Option<bool>("--json")
        {
            Description = "Write the run result as JSON (the MCP piet_run result shape, including stateToken) to standard output.",
        };
        var timeoutMsOption = new Option<int?>("--timeout-ms")
        {
            Description = "Execution timeout in milliseconds (default: none).",
        };
        var maxOutputBytesOption = new Option<long?>("--max-output-bytes")
        {
            Description = "Maximum output bytes returned (default: none).",
        };

        var parseCommand = BuildParseCommand(codelSizeOption);
        var colorsCommand = BuildColorsCommand();
        var stepCommand = BuildStepCommand(codelSizeOption);
        var stateCommand = BuildStateCommand();
        rootCommand.Description = "Run Piet programs from image or ascii-piet text files, or resume from a state token.";
        rootCommand.Add(inputArgument);
        rootCommand.Add(codelSizeOption);
        rootCommand.Add(asciiPietOption);
        rootCommand.Add(asciiPietTextOption);
        rootCommand.Add(pietPlusPlusOption);
        rootCommand.Add(outputImageOption);
        rootCommand.Add(imageCodelSizeOption);
        rootCommand.Add(stateOption);
        rootCommand.Add(maxStepsOption);
        rootCommand.Add(inputOption);
        rootCommand.Add(jsonOption);
        rootCommand.Add(timeoutMsOption);
        rootCommand.Add(maxOutputBytesOption);
        rootCommand.Add(parseCommand);
        rootCommand.Add(colorsCommand);
        rootCommand.Add(stepCommand);
        rootCommand.Add(stateCommand);

        rootCommand.Validators.Add(parseResult =>
        {
            var path = parseResult.GetValue(inputArgument);
            var asciiPietText = parseResult.GetValue(asciiPietTextOption);
            var hasPath = !string.IsNullOrWhiteSpace(path);
            var hasAsciiPietText = asciiPietText is not null;
            var hasState = parseResult.GetValue(stateOption) is not null;
            // The limited form reports these combinations itself
            // (as invalid_request JSON with --json), so the
            // validator only guards plain console execution.
            var hasLimitedOption = hasState
                || parseResult.GetValue(maxStepsOption) is not null
                || parseResult.GetValue(inputOption) is not null
                || parseResult.GetValue(jsonOption)
                || parseResult.GetValue(timeoutMsOption) is not null
                || parseResult.GetValue(maxOutputBytesOption) is not null;

            if (!hasPath && !hasAsciiPietText && !hasLimitedOption)
            {
                parseResult.AddError("Specify either path, --ascii-piet-text, or --state.");
                return;
            }

            if (hasPath && hasAsciiPietText && !hasLimitedOption)
                parseResult.AddError("path and --ascii-piet-text cannot be specified together.");

            if (parseResult.GetValue(asciiPietOption)
                && parseResult.GetValue(outputImageOption) is not null
                && !hasLimitedOption)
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
            var state = parseResult.GetValue(stateOption);
            var maxSteps = parseResult.GetValue(maxStepsOption);
            var input = parseResult.GetValue(inputOption);
            var json = parseResult.GetValue(jsonOption);
            var timeoutMs = parseResult.GetValue(timeoutMsOption);
            var maxOutputBytes = parseResult.GetValue(maxOutputBytesOption);
            return PietCommandActions.RunAsync(path, asciiPietText, codelSize, asciiPiet, pietPlusPlus, outputImage, imageCodelSize, state, maxSteps, input, json, timeoutMs, maxOutputBytes, cancellationToken);
        });
        return rootCommand;
    }

    static Command BuildStepCommand(Option<int> codelSizeOption)
    {
        var inputArgument = new Argument<string?>("path")
        {
            Description = "Path to a Piet image or ascii-piet text file (omit when resuming with --state).",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var asciiPietTextOption = new Option<string?>("--ascii-piet-text")
        {
            Description = "Inline ascii-piet text to execute directly (path can be omitted).",
        };
        var pietPlusPlusOption = new Option<bool>("--piet-plus-plus")
        {
            Description = "Interpret --ascii-piet-text as ascii-piet++ (Piet++ language). .appp/.txt2 files are Piet++ by extension; other files execute as Piet, as in the root command.",
        };
        var stepsOption = new Option<long?>("--steps")
        {
            Description = "Total step count to reach from the start (default 1000, no upper limit; 0 observes the initial state). Mutually exclusive with --state.",
        };
        var advanceStepsOption = new Option<long?>("--advance-steps")
        {
            Description = "Step increment to execute when resuming with --state (default 1000; 0 observes the resumed state).",
        };
        var inputOption = new Option<string?>("--input")
        {
            Description = "Input text in full (\"-\" reads standard input in full and implies --input-closed); when resuming, only the appended input beyond the previous inputConsumed. Exhausting it (including an unterminated number line) stops with waiting_input unless --input-closed is specified; a token issued with the input closed stays closed when resuming and rejects appended input.",
        };
        var inputClosedOption = new Option<bool>("--input-closed")
        {
            Description = "Declare the input complete: reads past the end push nothing instead of stopping with waiting_input. The declaration is stored in the issued state token once the input was fully consumed.",
        };
        var jsonOption = new Option<bool>("--json")
        {
            Description = "Write the step result as JSON (the MCP piet_step result shape, including stateToken) to standard output.",
        };
        var stateOption = new Option<string?>("--state")
        {
            Description = "State token from a previous step/run result to resume from, without re-executing (path and --ascii-piet-text may be omitted when the token embeds the source; a supplied source must match the token).",
        };
        var timeoutMsOption = new Option<int?>("--timeout-ms")
        {
            Description = "Execution timeout in milliseconds (default: none).",
        };
        var maxOutputBytesOption = new Option<long?>("--max-output-bytes")
        {
            Description = "Maximum output bytes returned (default: none).",
        };

        var stepCommand = new Command("step", "Execute up to a step count and show the interpreter state: program output on standard output, status and state (including the stateToken to resume from) on standard error, or the MCP piet_step JSON shape with --json. Exit codes: 0 completed/paused/output_limit, 3 waiting_input, 124 timeout, 1 error.")
        {
            inputArgument,
            codelSizeOption,
            asciiPietTextOption,
            pietPlusPlusOption,
            stepsOption,
            advanceStepsOption,
            inputOption,
            inputClosedOption,
            jsonOption,
            stateOption,
            timeoutMsOption,
            maxOutputBytesOption,
        };

        stepCommand.SetAction((parseResult, cancellationToken) =>
        {
            var path = parseResult.GetValue(inputArgument);
            var codelSize = parseResult.GetValue(codelSizeOption);
            var asciiPietText = parseResult.GetValue(asciiPietTextOption);
            var pietPlusPlus = parseResult.GetValue(pietPlusPlusOption);
            var steps = parseResult.GetValue(stepsOption);
            var advanceSteps = parseResult.GetValue(advanceStepsOption);
            var input = parseResult.GetValue(inputOption);
            var inputClosed = parseResult.GetValue(inputClosedOption);
            var json = parseResult.GetValue(jsonOption);
            var state = parseResult.GetValue(stateOption);
            var timeoutMs = parseResult.GetValue(timeoutMsOption);
            var maxOutputBytes = parseResult.GetValue(maxOutputBytesOption);
            return PietStepCommandActions.StepAsync(path, asciiPietText, codelSize, pietPlusPlus, steps, advanceSteps, input, inputClosed, json, state, timeoutMs, maxOutputBytes, cancellationToken);
        });

        return stepCommand;
    }

    static Command BuildStateCommand()
    {
        var tokenArgument = new Argument<string>("token")
        {
            Description = "State token from a previous step/run result, or with --from-json the state JSON form to turn back into a token (\"-\" reads either from standard input).",
        };
        var fromJsonOption = new Option<bool>("--from-json")
        {
            Description = "Turn a state JSON form (as written by this command without --from-json) back into a state token, written to standard output. Only a form with the source embedded (sr) is accepted: a hash-only form (sh) and a completed (trapped) state are refused. The form is validated structurally (including the Piet++ node graph) and the issued token is decoded back to confirm it carries the same state. There is no MCP equivalent and no --force flag: Piet has no fingerprint state to drop, so nothing is lost on the way back.",
        };

        var stateCommand = new Command("state", "Decode a state token and write its contents as JSON without executing anything: the compact short-key envelope (v format version, lg language tag 2 = Piet, sr embedded source or sh source hash, sy \"ascii-piet++\" for Piet++ and absent for standard Piet, wd/ht program dimensions, st cumulative steps, ic input consumed, cl input declared complete, x the Piet state with p position, dp/cc, and s stack or the Piet++ n/c/pa graph form; null, false, and zero values are omitted). With --from-json, turn such a form with an embedded source back into a state token instead. Exit codes: 0 success, 1 invalid token or JSON form.")
        {
            tokenArgument,
            fromJsonOption,
        };

        stateCommand.SetAction((parseResult, cancellationToken) =>
        {
            var token = parseResult.GetValue(tokenArgument)!;
            var fromJson = parseResult.GetValue(fromJsonOption);
            return PietStateCommandActions.StateAsync(token, fromJson, cancellationToken);
        });

        return stateCommand;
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
