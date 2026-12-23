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

These commands install or run the latest stable release (4.2.0); no
`--prerelease` flag is needed.

GitHub Releases also carry MCP Bundles (`.mcpb`) for MCP clients
that install servers from bundles:
`dotnet-piet-mcp-<tag>-<rid>.mcpb` for win-x64, linux-x64,
osx-x64, and osx-arm64, each holding the Native AOT executable
with the `libSkiaSharp` it needs beside it. The bundles are
unsigned and are covered by the same build provenance attestation
as the other release assets, and the MCP Registry entry lists them
alongside the NuGet package. On a platform or architecture
without a bundle, use `dnx dotnet-piet-mcp` instead.

This document describes 4.2.0;
`piet_step`, `piet_parse`, and state tokens are new in 4.0.0
and are not available in 3.2.2 or earlier (which only had
`piet_run`).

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
| `piet_run` | Run a Piet program from ascii-piet text source and return its output, or resume from a state token under a step limit. |
| `piet_step` | Execute a Piet program up to a step count and return the interpreter state at that point, for debugging; resume incrementally from a state token or re-execute from the start. |
| `piet_state` | Decode a state token and return its full contents as JSON, without executing anything. |
| `piet_parse` | Convert between a Piet image and ascii-piet / ascii-piet++ text, in either direction, with the character-to-color table. |

`piet_run` is one-shot: input is supplied up front and there is no session
state or interactive I/O. Source is text, one character per codel
(convert an image first with `piet_parse`): `ascii-piet` format runs standard Piet, and
`ascii-piet++` format runs the Piet++ language. Alternatively, pass a
previous result's `stateToken` as `state` to resume incrementally from that
state without re-executing (and without passing the source again when the
token embeds it) — for example, take an initial token with `piet_step`
`steps: 0` and then execute it with `piet_run` under a step limit. Tokens
are shared between `piet_run` and `piet_step`; see
[Debugging with `piet_step`](#debugging-with-piet_step) for the token form.

Input semantics follow the `dotnet-piet` console interpreter: character input
consumes one character from `input`, number input consumes one line and parses
it as an integer, and reads past the end (or an unparsable number line) push
nothing onto the stack. Character output is appended as-is; number output is
appended as decimal digits followed by a newline. Character I/O is BMP-only:
characters outside the Basic Multilingual Plane do not round-trip.

| Parameter | Default | Server-side cap | Meaning |
| --- | --- | --- | --- |
| `source` | (see below) | 1,000,000 characters and 1,000,000 expanded codels | Piet source text, one character per codel; required unless resuming from a source-embedding token |
| `format` | `ascii-piet` | - | `ascii-piet` (standard Piet) or `ascii-piet++` (Piet++); when resuming, omit to take it from the token |
| `input` | none | 65,536 characters | Input text: in full from the start, appended part only when resuming |
| `maxSteps` | 10,000,000 | 100,000,000 | Step budget for this call: from the start, or additional steps when resuming (see below) |
| `timeoutMs` | 5,000 | 30,000 | Timeout in milliseconds, including source parsing and state token decoding |
| `maxOutputBytes` | 65,536 | 1,048,576 | Maximum output bytes returned (UTF-8 bytes) |
| `state` | none | 1,000,000 characters | State token from a previous `piet_run`/`piet_step` result to resume from |
| `includeStateSource` | `true` (inherits the token's form when resuming) | - | Embed the source in the issued token; `false` embeds only its hash |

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

When resuming, `input` is only the appended part beyond the cumulative
`inputConsumed` (re-supply any unconsumed remainder, such as a partial number
line, which is not retained), `outputText` contains only this call's output
increment, and `steps`/`inputConsumed` stay cumulative; `maxSteps` is this
call's additional step budget on top of the token's cumulative steps. A
hash-only token requires passing the same `source` again, and a `source` or
`format` that does not match the token is `invalid_request`. Input given to
`piet_run` is always declared complete for that call (reads past the end push
nothing, as above): a token issued by `piet_run` stores `inputClosed` once
the supplied input was fully consumed and then cannot take appended input,
while a token stopped with input still unconsumed stays open so the
remainder beyond `inputConsumed` can be re-supplied when resuming. Resuming
a token already issued with `inputClosed` rejects appended input; use
`piet_step` to keep the input open across a `waiting_input` stop.

The structured result contains `status` (`completed`, `step_limit`,
`timeout`, `output_limit`, `invalid_request`, `parse_error`, or
`runtime_error` — always check this field for the outcome), `outputText`,
`steps` (cumulative completed step count; on `step_limit` it equals the
resumed token's steps plus the effective `maxSteps` budget), `truncated`,
`error`, `inputConsumed` (cumulative), `stateToken`, and
`stateTokenUnavailableReason`. A `step_limit`, `timeout`, or `runtime_error`
stop carries a fresh `stateToken` to continue from that point (unless
issuance was given up, when `stateTokenUnavailableReason` says why);
`completed` results carry no token, and neither do `output_limit` results —
their `outputText` already contains a prefix of the incomplete step's output,
which a boundary token would duplicate on resume, so the reason points at
re-running with a larger `maxOutputBytes` or using `piet_step`, whose
`output_limit` token is resumable.

## Debugging with `piet_step`

`piet_step` executes the program up to a step count and returns the
interpreter state at that point instead of only the output. There are
two ways to advance:

- **Re-execution** (no `state` argument): the server is stateless and
  every call re-executes from the beginning up to the `steps` total, so
  increase `steps` to advance, decrease it to go back, and pass the
  full `input` text on every call (`inputConsumed` reports how much of
  it was read). `steps: 0` observes the initial state without
  executing. `outputText` is the full output from the start.
- **Resuming** (`state` set to a previous result's `stateToken`):
  execution continues incrementally from that exact state for
  `advanceSteps` more steps, without re-executing. `input` is then only
  the appended part beyond the cumulative `inputConsumed`, and
  `outputText` contains only this call's output increment. `steps` and
  `inputConsumed` stay cumulative in both forms, and `requestedSteps`
  is the clamped `steps` total or the token's cumulative steps plus
  the clamped `advanceSteps`. `advanceSteps: 0` observes the resumed
  state without executing (its `state.lastStep` is `null`, because the
  token does not carry the last step).

`steps` and `state` are mutually exclusive, and `advanceSteps` is only
valid together with `state`.

Every result that stops at a resumable state (`paused`,
`waiting_input`, `timeout`, `output_limit`, `runtime_error`) carries a
fresh `stateToken`: an opaque, compressed, base58-encoded string
capturing the full interpreter state (position, dp/cc, stack including
Piet++ parent stacks, cumulative steps and input count, whether the input
was declared complete, and the program dimensions). It is a
machine hand-off string, not human-readable state; the `state` field
remains the readable form. `completed`, `invalid_request`, and
`parse_error` results carry no token. Issuance can also be given up —
`stateToken` is then `null` and `stateTokenUnavailableReason` says why
(a Piet++ stack that contains itself has no finite token form, and a
very large state may exceed the issuance size cap); re-execution still
advances past such states. Token issuance runs after execution stops
(including on `timeout`, so a timed-out run stays resumable) and is
bounded by the issuance size caps rather than `timeoutMs`.

By default the token embeds the source and format, so resuming needs
neither `source` nor `format`. The embedded source is ascii-piet/ascii-piet++
text plus the program dimensions (never an original image form or codel
size): tokens issued here store the supplied text as-is, while a token
issued elsewhere from an image stores its converted text and resumes with
its trailing black columns padded back to the stored dimensions. With
`includeStateSource: false` the token embeds only a hash of the source and
format (the first 16 bytes of SHA-256 over the format name and source text),
which keeps tokens small for large sources; resuming then requires passing
the same `source` again. A `source` or `format` passed when resuming must
match the token either way. The same token can be passed to `piet_run`'s
`state` argument to continue under a step limit instead.

State tokens are shared with the `dotnet-piet` CLI: a token
issued here can be resumed with `dotnet-piet step --state <token>`
(or `dotnet-piet --state <token> --max-steps <n>` for the
`piet_run` form), and a token the CLI issues — from an image, as
converted text plus program dimensions — can be passed here as
`state`. The CLI's `step --json` output is this tool's result
shape, so the same state can be verified from either surface.

Tokens are validated when decoded — format version, language (a
Brainfuck or Funge token is rejected by name), checksum, size caps
(1,000,000 characters, 16 MB expanded), and stack structure limits —
and rejected as `invalid_request` with a message distinguishing
corruption, version mismatch, language mismatch, and limit excess.
The token envelope format is shared with the Brainfuck and Funge MCP
servers; only the payload is Piet-specific.

| Parameter | Default | Server-side cap | Meaning |
| --- | --- | --- | --- |
| `source` | (see above) | 1,000,000 characters and 1,000,000 expanded codels | Piet source text, one character per codel; required unless resuming from a source-embedding token |
| `format` | `ascii-piet` | - | `ascii-piet` (standard Piet) or `ascii-piet++` (Piet++); when resuming, omit to take it from the token |
| `input` | none | 65,536 characters | Input text: in full for re-execution, appended part only when resuming |
| `steps` | 1,000 | 100,000,000 | Total step count to reach from the start (re-execution only) |
| `inputClosed` | `false` | - | Declare the input complete (see below) |
| `timeoutMs` | 5,000 | 30,000 | Timeout in milliseconds, including source parsing and state token decoding |
| `maxOutputBytes` | 65,536 | 1,048,576 | Maximum output bytes returned (UTF-8 bytes) |
| `state` | none | 1,000,000 characters | State token from a previous result to resume from |
| `advanceSteps` | 1,000 | 100,000,000 | Step increment to execute when resuming |
| `includeStateSource` | `true` (inherits the token's form when resuming) | - | Embed the source in the issued token; `false` embeds only its hash |

If the program needs more input than supplied, the status is
`waiting_input` (with `waitingForInput.kind` of `char` or `int`) and
the input step is not executed: append input and call again to
continue, either by re-executing with the full input or by resuming
from the result's `stateToken` with the appended input. A number input
whose line is not yet newline-terminated also waits, unconsumed;
complete that partial line by appending the rest of it and a newline
when re-executing, or re-supply the whole line when resuming, because
unconsumed input is not retained by the server or the token. Only with
`inputClosed: true` do reads past the end push nothing (and an
unterminated final number line is read as-is), as in `piet_run`. The
declaration is stored in the issued token once the supplied input was fully
consumed: resuming then keeps it closed without repeating `inputClosed`,
and appending more input to that token is `invalid_request`. While supplied
input is still unconsumed at the stop point, the token stays open so the
remainder beyond `inputConsumed` can be re-supplied when resuming (declare
`inputClosed` again there to close it); passing `inputClosed: false` when
resuming a closed token does not reopen it.
Character I/O is BMP-only, as in `piet_run`.

The result contains `status` (`paused` when the requested step count
was reached, `waiting_input`, `completed`, `timeout`, `output_limit`,
`invalid_request`, `parse_error`, or `runtime_error`), `outputText`
(full output from the start for re-execution, this call's increment
when resuming; output of a step that did not complete is not
included), `steps` (cumulative completed step count),
`requestedSteps` (after clamping), `truncated`, `inputConsumed`
(cumulative), `waitingForInput`, `state`, `error`, `stateToken`, and
`stateTokenUnavailableReason`. `state` is the interpreter state at the
last completed step boundary — `position`, `dp` (`right`/`down`/
`left`/`up`), `cc` (`left`/`right`), `blockColor`, `blockSize`,
`lastCommand`, `lastStep` (command, from/to colors, block size, and
positions; the command is `null` for a white slide), `stack`,
`stackDepth`, `parentStackDepth`, and `stackTruncated` — and is
`null` for `invalid_request`, `parse_error`, and a `timeout` during
parsing or token decoding. Block colors are kebab-case names
(`light-red`, `red`, ..., plus `black` and `white`) in standard Piet,
and `r<R>g<G>b<B>` channel triples (each 0-3, plus `black` and
`white`) in Piet++. The stack is recursive JSON, bottom element first:
integers are numbers and Piet++ nested stacks are arrays. At most the
top 256 elements and 1,024 nodes in total are included (the node
budget is allocated from the top of the stack downward, and within a
nested stack from its top downward), and values nested deeper than 32
levels (top-level values are level 1) are cut off, with a nested stack
at level 32 appearing as an empty array — so a deeply nested Piet++
stack cannot exceed the JSON depth limit. `stackDepth` always reports
the full top-level depth, `stackTruncated` whether anything was
omitted or cut off, and `parentStackDepth` the Piet++ navigation depth
of the current stack. The state token, by contrast, always carries the
full untruncated stack.

## Inspecting a state token with `piet_state`

`piet_state` decodes a previous result's `stateToken` (passed as
`state`, required, at most 1,000,000 characters; `timeoutMs`
defaults to 5,000 and is capped at 30,000) and returns its full
contents without executing anything. The result contains `status`
(`completed`, `invalid_request`, or `timeout`), `state`, and
`error`. `state` is the compact short-key envelope the
`dotnet-piet state` command writes — `v`/`lg`/`sr`/`sh`/`sy`/
`wd`/`ht`/`st`/`ic`/`cl`/`x`, with `null`/`false`/zero values
omitted and the stack in full (standard Piet as the integer array
`x.s`; Piet++ as the `x.n`/`x.c`/`x.pa` node-table graph form
with `[id]` references, preserving stack sharing). See the
[dotnet-piet README](../Interpreter/README.md#inspecting-a-state-token-with-state)
for the full key table. There is no MCP tool for the reverse
direction: turning a form with an embedded source back into a
token is CLI-only (`dotnet-piet state --from-json`); resume here
by passing the token as `state` to `piet_run`/`piet_step`. A malformed,
wrong-language, wrong-version, or over-limit token is
`invalid_request` with the decoder's message.

## Converting with `piet_parse`

`piet_parse` converts between a Piet image and ascii-piet /
ascii-piet++ text, in either direction:

- Pass `imageBase64` (base64-encoded PNG, GIF, PPM, JPEG, or another
  common image format; a `data:` URI is also accepted) to get the
  canonical text, suitable as `piet_run`/`piet_step` source.
  `codelSize` (default 1) is the pixels-per-codel sampling stride.
- Pass `source` text instead to render it as a PNG image, returned
  both as an MCP image content block and as `imageBase64` in the
  structured result. `codelSize` (default 10) is the scale of each
  codel in the output PNG.

Exactly one of `source` and `imageBase64` must be given. `format`
selects `ascii-piet` (default) or `ascii-piet++`; with
`ascii-piet++`, image colors are interpreted and rendered as Piet++
colors. Image pixels must match the format's exact colors.

The structured result contains `status` (`completed`,
`invalid_request`, `parse_error`, or `timeout`), `format`, `width`
and `height` in codels, the canonical `text` (trailing black codels
trimmed per row), `imageBase64`/`imageMimeType`/`imageWidth`/
`imageHeight` for text-to-image conversion, the effective
`codelSize`, `error`, and `colorTable`: the full
character-to-color correspondence for the format (character,
ascii-piet end-of-line marker, color name, and exact `#RRGGBB`
image color), so text can be written and read without guessing.
Ascii-piet in brief: space/`@` is black, `?`/`_` is white, and the
18 command colors are `a`-`f` (dark), `i`-`n` (normal), `q`-`v`
(light) in blue/green/cyan/red/magenta/yellow order, with the
uppercase letter ending the row. Ascii-piet++ in brief: space is
black (index 0), `0`-`9`/`a`-`z`/`A`-`Z` are indices 1-62, `~` is
white (63), and `|` or `@` ends the row.

Limits: `source` at most 1,000,000 characters and 1,000,000
expanded codels; image at most 1,048,576 decoded bytes, 16,777,216
pixels, and 1,000,000 codels; output PNG at most 16,777,216 pixels;
`codelSize` at most 10,000; `timeoutMs` default 5,000, capped at
30,000. Image encoding uses SkiaSharp, already a dependency of the
parser for image decoding.


## See also

- [Esolang.Piet](https://github.com/Esolang-NET/Piet) — parser, processor, source generator, and the `dotnet-piet` CLI.

<!-- Release note: .mcp/server.json hardcodes the package version (two places);
     update it together with Directory.Build.props on every version bump. -->
