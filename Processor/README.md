# Esolang.Piet.Processor

Execution engine primitives for Piet programs.

This package is intended to execute parsed Piet programs and host the core Piet runtime model.

## Install

```bash
dotnet add package Esolang.Piet.Processor
```

This installs the latest stable release (4.1.2); no
`--prerelease` flag is needed. This document describes 4.1.2
plus the features added after 4.1.2 (not yet released);
`PietContext`, step limits/events, step-boundary state, and
state tokens are new in 4.0.0 and are not available in 3.2.2 or
earlier.

## Usage

### Basic Usage (Event Streaming)

This is the basic approach for processing events as a stream.

```csharp
using Esolang.Piet.Parser;
using Esolang.Piet.Processor;
using Esolang.Processor;

var program = PietParser.Parse("hello-world.png");
var processor = new PietProcessor(program);

await foreach (var ev in processor.RunAsyncEnumerable())
{
    // Handle events (OutputInt, OutputChar, etc.)
}
```

### Piet++ Execution

Parsing a `.appp`/`.txt2` file yields the program, but the
language variant is chosen at execution time. Pass
`LanguageType.PietPlusPlus` (from `Esolang.Piet.Parser`) to the
processor or context; the default is standard Piet:

```csharp
using Esolang.Piet.Parser;
using Esolang.Piet.Processor;

var program = PietParser.Parse("dot.appp");
var processor = new PietProcessor(program, LanguageType.PietPlusPlus);
// or: var context = new PietContext(program, LanguageType.PietPlusPlus);
//     var processor = new PietProcessor(context);
```

### Simplified Execution (Extensions)

This approach uses the `Esolang.Processor.Extensions.IO` package to run the processor with an explicit exit code and output target.

```csharp
using Esolang.Piet.Parser;
using Esolang.Piet.Processor;
using Esolang.Processor;
using Esolang.Processor.Extensions.IO; // Requires the Esolang.Processor.Extensions.IO package

var program = PietParser.Parse("hello-world.png");
var processor = new PietProcessor(program);

// Prepare an output sink
using var output = new StringWriter();

// Execute and get the exit code (output is written through the TextWriter argument)
int exitCode = await processor.RunToEndAsync(output: output);

Console.WriteLine($"Exit code: {exitCode}");
Console.WriteLine($"Output: {output}");
```

### Step Limit

`PietContext.MaxSteps` bounds execution deterministically: one
step is one successful move to the next color block (a command transition,
entering/leaving white, or a white slide), while blocked move attempts do
not count. Attempting a step beyond the limit throws
`PietStepLimitException` before that step's command executes, and
`PietContext.Steps` then holds the executed step count. The
default (`null`) is unlimited.

```csharp
var context = new PietContext(program) { MaxSteps = 1_000_000 };
var processor = new PietProcessor(context);
try
{
    await foreach (var ev in processor.RunAsyncEnumerable())
    {
        // Handle events
    }
}
catch (PietStepLimitException)
{
    // context.Steps == 1_000_000
}
```

Passing `emitStepEvents: true` to `RunAsyncEnumerable` additionally
yields an `IOEvent.StepEvent` after each executed step (following any
I/O events that step produced), carrying the number of completed steps
so far. It is disabled by default so existing event consumers see the
historical I/O-only stream.

### Step-Boundary State

`PietContext` records the interpreter state at every completed step
boundary: `LastStep` describes the most recently completed step
(command name, from/to colors, block size, and positions; the command
is `null` for white slides), and `CaptureState()` returns a
`PietStateSnapshot` (position, direction pointer, codel chooser,
current block color and size, a copy of the stack as recursive
`PietStackValue`s, and the Piet++ parent-stack depth). Capturing while
a step is suspended at an I/O event returns the previous boundary, and
`PietContext.Steps` counts completed steps only, so it always agrees
with the boundary state. `CaptureState` accepts optional limits —
top-level element count, total node count (allocated from the top of
the stack downward), and nesting depth — applied while converting, so
a huge or deeply nested Piet++ stack need not be copied in full; the
snapshot's `StackDepth` always reports the full top-level count and
`StackTruncated` whether anything was omitted or cut off (including a
self-containing stack cut at the repetition).

### Resumable State

`PietContext.CaptureResumeState()` captures the complete state at the
last completed step boundary without truncation — position, direction
pointer, codel chooser, completed-step count, the full current stack,
and (Piet++) every parent stack — as a `PietResumeState`. Passing it
to the `PietContext(program, language, initialState)` constructor
resumes execution from exactly that state, with step counting
continuing cumulatively (`Steps`, step events, and the `MaxSteps`
comparison all include the resumed state's steps). Shared Piet++
stacks keep their identity in both directions: a duplicated nested
stack, and the current stack also appearing as an element of its
parent, resume as one shared stack. A Piet++ stack that (transitively)
contains itself has no finite resumable form, so capturing such a
state returns `null`. A `PietResumeState` can also be constructed
directly to start execution from an arbitrary state; the constructor
validates ranges, and the context constructor validates the position
against the program and rejects nested/parent stacks for standard
Piet.

The same state also serializes to an opaque state-token string with
`PietStateToken.Encode` / `PietStateToken.Decode`: the full state
plus the source (or only its SHA-256 hash), the cumulative input
count, whether the input was declared complete (`inputClosed`), and
the program dimensions, compressed (smallest of none/Deflate/Brotli)
and base58-encoded, so execution can be handed off between calls,
processes, or tools — the MCP server's `piet_step`/`piet_run` and the
CLI share this form. The stored source is always converted
ascii-piet/ascii-piet++ text plus the dimensions, never the original
form or a codel size: `PietStateToken.FormatSource` converts a parsed
program to that text (all-black Piet++ rows get a black codel so
re-parsing keeps them), the `Encode(PietProgram, ...)` overload
issues a token directly from a parsed program, and
`PietStateToken.RestoreProgram` parses the converted text back and
pads it with black codels to the stored dimensions, restoring the
trailing black columns the text trims (`PietStateToken.ExpandProgram`
is the padding step on its own, for hosts that already parsed the
text). A host that already receives ascii-piet/ascii-piet++ text (the
MCP server) stores that text as supplied instead of canonicalizing
it; either way the exact stored text is what the source hash binds. The `inputClosed` declaration
is part of the token state: resuming keeps the input closed and must
not append more input. Decoding validates the token (format version,
language, checksum, size, dimension, and stack-structure limits) and
rejects corruption, version mismatch, language mismatch, and limit
excess with distinct `PietStateTokenException` messages. Issuance is
given up with a reason for a self-containing stack or an over-limit
state.

## Notes

- Use this package when you want to build on the execution model as it evolves.
- For image loading and normalization, use `Esolang.Piet.Parser`.

## See also

- Piet language reference: https://www.dangermouse.net/esoteric/piet.html
