# dotnet-piet-mcp

Model Context Protocol (MCP) server for Piet programs, served over stdio.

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
appended as decimal digits followed by a newline.

| Parameter | Default | Server-side cap | Meaning |
| --- | --- | --- | --- |
| `source` | (required) | 1,000,000 characters | Piet source text, one character per codel |
| `format` | `ascii-piet` | - | `ascii-piet` (standard Piet) or `ascii-piet++` (Piet++) |
| `input` | none | 65,536 characters | Input text for character/number input |
| `timeoutMs` | 5,000 | 30,000 | Execution timeout in milliseconds |
| `maxOutputBytes` | 65,536 | 1,048,576 | Maximum output bytes returned (UTF-8 bytes) |

There is no step limit: execution is bounded by time and output size only.

The structured result contains `status` (`completed`, `timeout`,
`output_limit`, `invalid_request`, `parse_error`, or `runtime_error` — always
check this field for the outcome), `outputText`, `truncated`, and `error`.

## See also

- [Esolang.Piet](https://github.com/Esolang-NET/Piet) — parser, processor, source generator, and the `dotnet-piet` CLI.

<!-- Release note: .mcp/server.json hardcodes the package version (two places);
     update it together with Directory.Build.props on every version bump. -->
