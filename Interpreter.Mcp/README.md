# dotnet-piet-mcp

Model Context Protocol (MCP) server for Piet programs, served over stdio.

<!-- mcp-name: io.github.Esolang-NET/piet-mcp -->

## Install

```bash
dotnet tool install -g dotnet-piet-mcp
```

Or run it without installing, via `dnx`:

```bash
dnx dotnet-piet-mcp --yes
```

## Usage

The executable is an MCP server: it speaks JSON-RPC on stdin/stdout and takes no
arguments. Point your MCP client at it, for example:

```json
{
  "servers": {
    "piet": {
      "type": "stdio",
      "command": "dnx",
      "args": ["dotnet-piet-mcp", "--yes"]
    }
  }
}
```

## Tools

| Tool | Description |
| --- | --- |
| `piet_run` | Run a Piet program once from ascii-piet text source and return its output. |

`piet_run` is one-shot: input is supplied up front and there is no session
state or interactive I/O. Source is text only (image input is not supported),
one character per codel: `ascii-piet` format runs standard Piet, and
`ascii-piet++` format runs the Piet++ language.

Input semantics follow the `dotnet-piet` console interpreter: character input
consumes one character from `input`, number input consumes one line and parses
it as an integer, and reads past the end (or an unparsable number line) push
nothing onto the stack. Character output is appended as-is; number output is
appended as decimal digits followed by a newline. Character I/O is BMP-only:
characters outside the Basic Multilingual Plane do not round-trip.

| Parameter | Default | Server-side cap | Meaning |
| --- | --- | --- | --- |
| `source` | (required) | 1,000,000 characters and 1,000,000 expanded codels | Piet source text, one character per codel |
| `format` | `ascii-piet` | - | `ascii-piet` (standard Piet) or `ascii-piet++` (Piet++) |
| `input` | none | 65,536 characters | Input text for character/number input |
| `maxSteps` | 10,000,000 | 100,000,000 | Maximum executed steps (see below) |
| `timeoutMs` | 5,000 | 30,000 | Timeout in milliseconds, including source parsing |
| `maxOutputBytes` | 65,536 | 1,048,576 | Maximum output bytes returned (UTF-8 bytes) |

Execution is bounded by step count, time, and output size. One step is one
successful move of the interpreter to the next color block: a color
transition executing a command, leaving a white block, or
sliding through white codels each count as one step. Blocked move attempts
(the direction pointer / codel chooser retries against black codels or the
program edge) do not count; at most eight attempts precede every move or
program termination, so the step limit still guarantees that execution
stops. The step that would exceed `maxSteps` is not executed.
The expanded-codel cap exists because both text parsers pad every row to the
widest row: without it, a short source with one long row and many short rows
would expand to a far larger rectangle than its length suggests. It is
aligned with the source character cap.

The structured result contains `status` (`completed`, `step_limit`,
`timeout`, `output_limit`, `invalid_request`, `parse_error`, or
`runtime_error` — always check this field for the outcome), `outputText`,
`steps` (executed step count; equals the effective step limit when the status is
`step_limit`), `truncated`, and `error`.

## See also

- [Esolang.Piet](https://github.com/Esolang-NET/Piet) — parser, processor, source generator, and the `dotnet-piet` CLI.

<!-- Release note: .mcp/server.json hardcodes the package version (two places);
     update it together with Directory.Build.props on every version bump. -->
