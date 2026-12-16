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
| `piet_step` | Re-execute a Piet program up to a total step count and return the interpreter state at that point, for debugging. |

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

## Debugging with `piet_step`

`piet_step` executes the program from the start up to a total step count and
returns the interpreter state at that point instead of only the output. The
server is stateless: every call re-executes from the beginning, so increase
`steps` to advance, decrease it to go back, and pass the full `input` text on
every call (`inputConsumed` reports how much of it was read). `steps: 0`
observes the initial state without executing.

| Parameter | Default | Server-side cap | Meaning |
| --- | --- | --- | --- |
| `source` | (required) | 1,000,000 characters and 1,000,000 expanded codels | Piet source text, one character per codel |
| `format` | `ascii-piet` | - | `ascii-piet` (standard Piet) or `ascii-piet++` (Piet++) |
| `input` | none | 65,536 characters | Input text in full |
| `steps` | 1,000 | 100,000,000 | Total step count to reach from the start |
| `inputClosed` | `false` | - | Declare the input complete (see below) |
| `timeoutMs` | 5,000 | 30,000 | Timeout in milliseconds, including source parsing |
| `maxOutputBytes` | 65,536 | 1,048,576 | Maximum output bytes returned (UTF-8 bytes) |

If the program needs more input than supplied, the status is `waiting_input`
(with `waitingForInput.kind` of `char` or `int`) and the input step is not
executed: append input and call again to continue. A number input whose line
is not yet newline-terminated also waits, unconsumed; complete that partial
line by appending the rest of it and a newline. Only with
`inputClosed: true` do reads past the end push nothing (and an unterminated
final number line is read as-is), as in `piet_run`. Character I/O is
BMP-only, as in `piet_run`.

The result contains `status` (`paused` when the requested step count was
reached, `waiting_input`, `completed`, `timeout`, `output_limit`,
`invalid_request`, `parse_error`, or `runtime_error`), `outputText` (the full
output from the start up to the stop point; output of a step that did not
complete is not included), `steps` (completed step count), `requestedSteps`
(after clamping), `truncated`, `inputConsumed`, `waitingForInput`, `state`,
and `error`. `state` is the interpreter state at the last completed step
boundary — `position`, `dp` (`right`/`down`/`left`/`up`), `cc`
(`left`/`right`), `blockColor`, `blockSize`, `lastCommand`, `lastStep`
(command, from/to colors, block size, and positions; the command is `null`
for a white slide), `stack`, `stackDepth`, `parentStackDepth`, and
`stackTruncated` — and is
`null` for `invalid_request`, `parse_error`, and a `timeout` during parsing.
Block colors are kebab-case names (`light-red`, `red`, ..., plus `black` and
`white`) in standard Piet, and `r<R>g<G>b<B>` channel triples (each 0-3,
plus `black` and `white`) in Piet++. The stack is recursive JSON, bottom
element first: integers are numbers and Piet++ nested stacks are arrays. At
most the top 256 elements and 1,024 nodes in total are included (the node
budget is allocated from the top of the stack downward, and within a nested
stack from its top downward), and values nested deeper than 32 levels
(top-level values are level 1) are cut off, with a nested stack at level 32
appearing as an empty array — so a deeply nested Piet++ stack cannot exceed
the JSON depth limit. `stackDepth` always reports the full top-level depth,
`stackTruncated` whether anything was omitted or cut off, and
`parentStackDepth` the Piet++ navigation depth of the current stack.

## See also

- [Esolang.Piet](https://github.com/Esolang-NET/Piet) — parser, processor, source generator, and the `dotnet-piet` CLI.

<!-- Release note: .mcp/server.json hardcodes the package version (two places);
     update it together with Directory.Build.props on every version bump. -->
