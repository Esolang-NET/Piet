# dotnet-piet

Command-line interpreter for Piet programs.

This package provides a .NET global tool entry point for running Piet image files from the command line.

## Install

```bash
dotnet tool install --global dotnet-piet
```

This installs the latest stable release (4.1.1); no
`--prerelease` flag is needed. This document describes 4.1.1;
the `step` subcommand, state-token resume, and `--output-image`
conversion are new in 4.0.0 and are not available in 3.2.2 or
earlier.

## Usage

```bash
dotnet-piet path/to/program.png
```

You can also run inline ascii-piet text directly without providing a path:

```bash
dotnet-piet --ascii-piet-text "l_ C"
```

To convert a parsed program to ascii-piet text and write it to standard output without a trailing newline:

```bash
dotnet-piet path/to/program.png --ascii-piet
```

This also works with inline ascii-piet text:

```bash
dotnet-piet --ascii-piet-text "l_ C" --ascii-piet
```

Or with a dedicated parse command:

```bash
dotnet-piet parse path/to/program.png
```

To output in ascii-piet++ format instead of ascii-piet:

```bash
dotnet-piet parse path/to/program.png --piet-plus-plus
dotnet-piet path/to/program.png --ascii-piet --piet-plus-plus
```

To convert text back to an image (PNG, or PPM with a `.ppm` path;
`-` writes PNG to standard output), use `--output-image` on the
`parse` command or the root command. `--image-codel-size` sets the
pixels per codel (default 10); `--codel-size` remains the sampling
stride for image input:

```bash
dotnet-piet parse --ascii-piet-text "l_ C" --output-image program.png
dotnet-piet parse program.txt --output-image program.ppm --image-codel-size 1
dotnet-piet --ascii-piet-text "~|" --piet-plus-plus --output-image program.png
```

With `--piet-plus-plus`, `parse` interprets image colors as Piet++
colors, so an image rendered from ascii-piet++ text parses back to
the same text. The `colors` command shows each color's character,
end-of-line marker, and exact `#RRGGBB` image color.

To run an inline ascii-piet++ program directly:

```bash
dotnet-piet --ascii-piet-text "~|" --piet-plus-plus
```

In ascii-piet++, row separators can be either `|` or `@`. Actual newline characters (`\r`, `\n`) are ignored while parsing.

Language determination on the root command: inline
`--ascii-piet-text` follows `--piet-plus-plus`, and
`.appp`/`.txt2` files are Piet++ by extension (with or without
the flag). Other files — images and ascii-piet text — execute
as standard Piet; for them `--piet-plus-plus` only selects the
ascii-piet++ output format of `--ascii-piet`; when converting
with `--output-image` instead of executing, the input image
colors are interpreted as Piet++ colors so the conversion
round-trips. The `step` subcommand follows the same
determination as root execution. The `parse`
subcommand differs in one respect: with `--piet-plus-plus` it
always interprets its input as Piet++ — text files as
ascii-piet++ and image colors as Piet++ colors — so
`parse program.png --piet-plus-plus` reads a Piet++ image,
while the root command would execute the same file as Piet.

To show the ascii-piet character encoding table:

```bash
dotnet-piet colors
```

To show the ascii-piet++ character encoding table:

```bash
dotnet-piet colors --piet-plus-plus
```

## Debugging with `step` and state tokens

The `step` subcommand executes up to a step count and shows the
interpreter state at that point, with the same semantics as the
MCP server's `piet_step` tool: `--steps` is the total step count
to reach from the start (default 1000, no upper limit; `0`
observes the initial state), one step is one successful move to
the next color block (including white slides), and `--input`
supplies the input text in full (`--input -` reads standard input
in full). Exhausting the input stops with `waiting_input` unless
`--input-closed` declares it complete, in which case reads past
the end push nothing. Program output goes to standard output and
the status/state summary to standard error, so the output can be
piped on its own:

```bash
dotnet-piet step path/to/program.png --steps 5
# stdout: the output produced by the first 5 steps
# stderr:
# status: paused (steps 5/5)
# position: (283, 0)  dp: right  cc: left
# block: blue (size 1)
# last: push (light-blue -> blue, block size 108)
# stack (depth 1): [108]
# input consumed: 0
# stateToken: <token>
```

(The position/block/stack lines above are from the repository's
hello-world sample image.) Language determination matches the root
command: `--ascii-piet-text` follows `--piet-plus-plus`,
`.appp`/`.txt2` files are Piet++, and other files (including
images, with `--codel-size` as the sampling stride) execute as
Piet. `--ascii-piet` is not accepted by `step`; use `parse` for
conversion. `--timeout-ms` and `--max-output-bytes` bound the
execution when specified (both are unbounded by default, unlike
the MCP server's caps).

Every stop at a resumable state (`paused`, `waiting_input`,
`timeout`, `output_limit`, `runtime_error`) prints a `stateToken`
when one can be issued (otherwise `stateToken: (none)` with a
`stateToken unavailable:` reason line, for example for a Piet++
stack that contains itself or a state too large to encode):
an opaque, compressed, base58-encoded string capturing the full
interpreter state. Pass it back with `--state` and
`--advance-steps` to resume incrementally from that exact point
without re-executing and without the source (the token embeds the
converted ascii-piet/ascii-piet++ text plus the program
dimensions, so a token issued from an image resumes without the
image; a supplied source must match the token). When resuming,
`--input` is only the appended input beyond the previous
`input consumed` count. The same token works with the MCP
server's `piet_step`/`piet_run` `state` argument, and vice versa.

```bash
dotnet-piet step --state <token> --advance-steps 100
```

With `--json`, `step` writes the MCP `piet_step` result shape
(`status`, `outputText`, `steps`, `requestedSteps`, `truncated`,
`inputConsumed`, `waitingForInput`, `state`, `error`,
`stateToken`, `stateTokenUnavailableReason`) as one JSON object
to standard output, including for `invalid_request` errors such
as a malformed `--state` token. Exit codes: `0` for
`completed`/`paused`/`output_limit`, `3` for `waiting_input`,
`124` for `timeout`, and `1` for `invalid_request`/`parse_error`/
`runtime_error`. Ctrl+C exits quietly with code `0` and no result,
as in plain root execution. `--timeout-ms` bounds the execution
(and, in the `--state` form, token decoding and source parsing);
loading a supplied image/text file and reading `--input -` from
standard input happen before that budget starts.

The root command accepts the same token for a step-limited run
(the MCP `piet_run` form): `--state` resumes without a source,
`--max-steps` bounds this run's additional steps, and `--input`,
`--timeout-ms`, `--max-output-bytes`, and `--json` (the `piet_run`
result shape) work as in `step`, except that the input is always
declared complete for the call. Specifying any of these options
switches the root command from console execution to this limited
form; without them, root execution is unchanged.

```bash
dotnet-piet --state <token> --max-steps 1000
dotnet-piet path/to/program.png --max-steps 1000 --json
```

Or with the included launch profile in this repository:

```bash
dotnet run --project Interpreter/Esolang.Piet.Interpreter.csproj -f net11.0 --launch-profile Piet.HelloWorld
```

The tool parses the image file and forwards the resulting `PietProgram` to `Esolang.Piet.Processor`.

## Notes

- Use this package when you want the command-line entry point for Piet programs.
- For compile-time method generation, see `Esolang.Piet.Generator`.
- For parsing APIs, see `Esolang.Piet.Parser`.

## See also

- Piet language reference: https://www.dangermouse.net/esoteric/piet.html
