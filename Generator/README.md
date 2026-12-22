# Esolang.Piet.Generator

Piet source generator for .NET.

## Install

```bash
dotnet add package Esolang.Piet.Generator
```

This installs the latest stable release (4.1.2); no
`--prerelease` flag is needed. This document describes 4.1.2
plus the features added after 4.1.2 (not yet released);
the generated-runtime scope notes below are new in 4.0.0 and do
not apply to 3.2.2 or earlier.


## Usage

You can use PNG, GIF (.gif), ascii-piet text (.txt), ascii-piet++
text (.appp, .txt2), or Netpbm PPM (P3, .ppm) as Piet source
images. For Piet++ sources you must also select the language;
see [Piet++ sources](#piet-sources) below.

Use `GeneratePietMethodAttribute` on a `partial` method. The C# snippets in
this document are complete `Program.cs` files using top-level statements:
the call sites come first, and the `partial` class carrying the generated
methods follows. They assume the default console template's implicit usings
(`<ImplicitUsings>enable</ImplicitUsings>`).

```csharp
using Esolang.Piet;

Console.WriteLine(PietSample.RunToString());
Console.WriteLine(PietSample.RunInlineAsciiPiet());
Console.WriteLine(PietSample.RunAsciiPiet());
Console.WriteLine(PietSample.RunPpm());
Console.WriteLine(PietSample.RunHw111Gif());

partial class PietSample
{
    [GeneratePietMethod("hello-world.png")]
    public static partial string RunToString();

    [GeneratePietMethod("data:text/ascii-piet;codel-size=1,l_ C")]
    public static partial string RunInlineAsciiPiet();

    [GeneratePietMethod("no-op.png")]
    public static partial void RunNoOp();

    [GeneratePietMethod("ascii-piet-sample.txt")]
    public static partial string RunAsciiPiet();

    [GeneratePietMethod("ppm-sample.ppm")]
    public static partial string RunPpm();

    // GIF with explicit codel size
    [GeneratePietMethod("dot.gif", codelSize: 1)]
    public static partial void RunDotGif();

    [GeneratePietMethod("dot-codel-11.gif", codelSize: 11)]
    public static partial void RunDotCodel11Gif();

    [GeneratePietMethod("hw1-11.gif", codelSize: 11)]
    public static partial string RunHw111Gif(string? input = null);
}
```

Nullable string input is supported; when `null` is passed, the generated adapter treats it as empty input.

You can also embed small Piet programs inline using a data URI (`data:text/ascii-piet,...`, or `data:text/ascii-piet++,...` together with `language: LanguageType.PietPlusPlus`) instead of a `PietImage` item.

In your project file, specify the image via `PietImage` (PNG, .gif, .txt, .appp, .txt2, .ppm all supported). Without a `PietImage` registration the generator cannot find the file and reports `PT0005`. The attribute argument matches the file name, or the `PietLogicalPath` metadata when set:

```xml
<ItemGroup>
    <PietImage Include="samples\hello-world.png" PietLogicalPath="hello-world.png" />
    <PietImage Include="samples\no-op.png" PietLogicalPath="no-op.png" />
    <PietImage Include="samples\ascii-piet-sample.txt" PietLogicalPath="ascii-piet-sample.txt" />
    <PietImage Include="samples\ppm-sample.ppm" PietLogicalPath="ppm-sample.ppm" />
    <PietImage Include="samples\dot.gif" PietLogicalPath="dot.gif" />
    <PietImage Include="samples\dot-codel-11.gif" PietLogicalPath="dot-codel-11.gif" />
    <PietImage Include="samples\hw1-11.gif" PietLogicalPath="hw1-11.gif" />
    <PietImage Include="samples\dot.appp" Language="PietPlusPlus" />
</ItemGroup>
```


## Supported Piet Image Formats

- PNG (standard)
- GIF (`.gif`)
- ascii-piet text format (`.txt`, also `.ap` / `.ascii-piet`)
- ascii-piet++ text format (`.appp`, `.txt2`) for Piet++
- Netpbm PPM (P3, `.ppm`)

The text/image format is detected automatically from the file
extension. The language variant is not: see the next section.

## Piet++ sources

The `.appp`/`.txt2` extension selects the ascii-piet++ text
format, but it does not by itself select the Piet++ language in
the generator. Select Piet++ in one of two ways:

1. The attribute's `language` argument:

   ```csharp
   using Esolang.Piet;

   PietSample.RunDot();

   partial class PietSample
   {
       [GeneratePietMethod("dot.appp", language: LanguageType.PietPlusPlus)]
       public static partial void RunDot();
   }
   ```

   with `<PietImage Include="samples\dot.appp" />` in the
   project file. This is also the way to select Piet++ for an
   inline `data:text/ascii-piet++,...` URI, which has no
   `PietImage` item.

2. `Language="PietPlusPlus"` metadata on the `PietImage` item,
   as in the project-file example above; the attribute's
   `language` argument can then be omitted
   (`[GeneratePietMethod("dot.appp")]`).

If both are given, a non-default attribute `language` argument
wins over the `PietImage` metadata. `LanguageType.Piet` is the
attribute argument's default value, so explicitly passing
`language: LanguageType.Piet` cannot override
`Language="PietPlusPlus"` metadata back to standard Piet. The `CodelSize` metadata on
`PietImage` likewise supplies the default codel size, which the
attribute's `codelSize` argument overrides when positive.

Invalid codel size / language specifications are ignored in favor of
the fallback value, with a warning: `PT0015` for a codel size that is
not a positive integer (a negative attribute `codelSize`, non-positive
or unparsable `CodelSize` metadata, or an invalid or duplicate data
URL `codel-size` parameter; attribute `codelSize: 0` is the
unspecified sentinel and does not warn) and `PT0016` for an undefined
attribute `language` value or `Language` metadata other than `Piet` /
`PietPlusPlus`. A data URL with an unsupported media type or no `,`
separator reports the `PT0014` error for that method instead.

## Features

- Resolves Piet image paths from `PietImage` items.
- Converts PNG to generator-readable AdditionalFiles via build targets.
- Supports explicit input and output bindings.

## Supported Method Signatures

| Category | Supported types |
| --- | --- |
| Return type | `void`, `int`, `System.Threading.Tasks.Task`, `System.Threading.Tasks.Task<int>`, `System.Threading.Tasks.ValueTask`, `System.Threading.Tasks.ValueTask<int>`, `string`, `string?`, `System.Threading.Tasks.Task<string>`, `System.Threading.Tasks.Task<string?>`, `System.Threading.Tasks.ValueTask<string>`, `System.Threading.Tasks.ValueTask<string?>`, `System.Collections.Generic.IEnumerable<byte>`, `System.Collections.Generic.IAsyncEnumerable<byte>` |
| Input parameter | `string`, `string?`, `System.IO.TextReader`, `System.IO.Pipelines.PipeReader` |
| Output parameter | `System.IO.TextWriter`, `System.IO.Pipelines.PipeWriter` |
| Other parameter | `System.Threading.CancellationToken`, `Microsoft.Extensions.Logging.ILogger`, `Microsoft.Extensions.Logging.ILogger<T>` |

Nullable string input (`string?`) treats `null` as empty input.
`byte[]` / `byte[]?` input is not supported and reports
`PT0003`. A logger parameter is one of the ways to supply an
`ILogger`; see [Logger Support](#logger-support).

The containing type may be generic and/or nested
(`partial class Outer<T> { public partial class Inner { ... } }`);
the generated partial declaration repeats the whole containing
chain, including type parameter lists and interface variance.
The method itself may also be generic: its type parameter list
and constraint clauses (`class` / `class?` / `struct` /
`notnull` / `unmanaged` / `new()` / base-type, interface, and
type-parameter constraints, including `allows ref struct`) are
repeated on the generated implementation, as a partial method
requires. The parameter and return types must still be among
the supported types above, so a parameter or return value of a
type parameter type reports `PT0003` / `PT0002`, and a `ref` /
`ref readonly` return reports `PT0002`. Every
containing type must be declared `partial` and must not be
`file`-local (the generated part lives in a different file and
cannot merge with a `file`-local type); otherwise the method
reports `PT0018` and nothing is generated for it.

## Required I/O Diagnostics

Exit-code signatures (`int` / `Task<int>` / `ValueTask<int>`) are supported and currently return `0` for normal Piet completion.

When the analyzed Piet program requires I/O, the method signature should expose a compatible mechanism.

- `PT0007` is reported when output is required but no output mechanism is provided.
  Output mechanism means a string or byte-sequence return type (`string`, `string?`, `Task<string>`, `Task<string?>`, `ValueTask<string>`, `ValueTask<string?>`, `IEnumerable<byte>`, `IAsyncEnumerable<byte>`), `System.IO.TextWriter`, or `System.IO.Pipelines.PipeWriter`. Exit-code and void-equivalent returns (`int`, `Task<int>`, `ValueTask<int>`, `Task`, `ValueTask`, `void`) do not count as an output mechanism.
- `PT0008` is reported when input is required but no input mechanism is provided.
  Input mechanism means `string` / `string?`, `System.IO.TextReader`, or `System.IO.Pipelines.PipeReader`.

Both diagnostics (and `PT0010`, input provided but not
required, and `PT0017`, a `TextWriter` / `PipeWriter` output
parameter provided but not required) have **Hidden** severity by default: they do not
appear in build output, and generation still succeeds — but if
execution actually reaches an output command with no output
mechanism, or an input command with no input mechanism, the
generated method throws `InvalidOperationException` at that
point. The I/O scan is a sound over-approximation (it considers
every adjacent codel pair), so these diagnostics can fire for
I/O commands that execution never reaches. To surface them, raise the severity in `.editorconfig`,
for example `dotnet_diagnostic.PT0007.severity = warning`.

## Signature Patterns

The generator accepts one input source and one output destination at most.

### 1. `void` with no explicit I/O

```csharp
using Esolang.Piet;

PietSample.RunNoOp();
PietSample.RunToConsole();

partial class PietSample
{
    [GeneratePietMethod("no-op.png")]
    public static partial void RunNoOp();

    [GeneratePietMethod("hello-world.png")]
    public static partial void RunWithTextWriter(System.IO.TextWriter output);

    // If you want console behavior, write a wrapper explicitly.
    public static void RunToConsole() => RunWithTextWriter(Console.Out);
}
```

No implicit `Console.In` or `Console.Out` is injected.

### 2. Return as `string`

```csharp
using Esolang.Piet;

var asString = PietSample.RunToString();
Console.WriteLine($"RunToString: {asString}");

partial class PietSample
{
    [GeneratePietMethod("hello-world.png")]
    public static partial string RunToString();
}
```

Collects the output bytes and returns them UTF-8-decoded as a string (see [Generated runtime scope](#generated-runtime-scope) for the one-byte output semantics).

### 3. Return as `Task<string>`

```csharp
using Esolang.Piet;

var taskString = await PietSample.RunToTaskString();
Console.WriteLine($"RunToTaskString: {taskString}");

partial class PietSample
{
    [GeneratePietMethod("hello-world.png")]
    public static partial System.Threading.Tasks.Task<string> RunToTaskString();
}
```

The generated method is `async`: it awaits the same asynchronous
execution core as the `ValueTask<string>` form below and returns
the collected output, so a `CancellationToken` parameter (when
present) can interrupt a long-running program instead of the call
blocking until completion.

### 4. Return as `ValueTask<string>`

```csharp
using Esolang.Piet;

var valueTaskString = await PietSample.RunToValueTaskString();
Console.WriteLine($"RunToValueTaskString: {valueTaskString}");

partial class PietSample
{
    [GeneratePietMethod("hello-world.png")]
    public static partial System.Threading.Tasks.ValueTask<string> RunToValueTaskString();
}
```

### 5. Return as `IEnumerable<byte>`

```csharp
using Esolang.Piet;
using System.Text;

var bytes = new List<byte>(PietSample.RunToEnumerableBytes());
Console.WriteLine($"RunToEnumerableBytes: {Encoding.UTF8.GetString(bytes.ToArray())}");

partial class PietSample
{
    [GeneratePietMethod("hello-world.png")]
    public static partial System.Collections.Generic.IEnumerable<byte> RunToEnumerableBytes();
}
```

Yields output bytes as they are produced (Piet++ is the buffered exception; see [Generated runtime scope](#generated-runtime-scope)).

### 6. Return as `IAsyncEnumerable<byte>`

```csharp
using Esolang.Piet;
using System.Text;

var asyncBytes = new List<byte>();
await foreach (var b in PietSample.RunToAsyncEnumerableBytes(CancellationToken.None))
    asyncBytes.Add(b);
Console.WriteLine($"RunToAsyncEnumerableBytes: {Encoding.UTF8.GetString(asyncBytes.ToArray())}");

partial class PietSample
{
    [GeneratePietMethod("hello-world.png")]
    public static partial System.Collections.Generic.IAsyncEnumerable<byte> RunToAsyncEnumerableBytes(
        System.Threading.CancellationToken cancellationToken = default);
}
```

Async iterator that streams output bytes progressively through a pipe.
Cancellation is checked between reads and each yielded byte.

### 7. Input from `string`

```csharp
using Esolang.Piet;

var withStringInput = PietSample.RunWithStringInput("123");
Console.WriteLine($"RunWithStringInput: {withStringInput}");

partial class PietSample
{
    [GeneratePietMethod("input-output.png")]
    public static partial string RunWithStringInput(string input);
}
```

Uses `input` as a `StringReader` source.

### 8. Input from `TextReader`

```csharp
using Esolang.Piet;

var withTextReader = PietSample.RunWithTextReader(new StringReader("456\n"));
Console.WriteLine($"RunWithTextReader: {withTextReader}");

partial class PietSample
{
    [GeneratePietMethod("input-output.png")]
    public static partial string RunWithTextReader(System.IO.TextReader input);
}
```

Uses `input` directly as text input (`null` is treated as `TextReader.Null`).

### 9. Input from `PipeReader`

```csharp
using Esolang.Piet;
using System.IO.Pipelines;
using System.Text;

var inputPipe = new Pipe();
await inputPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("789\n"));
inputPipe.Writer.Complete();
var withPipeReader = PietSample.RunWithPipeReader(inputPipe.Reader);
Console.WriteLine($"RunWithPipeReader: {withPipeReader}");

partial class PietSample
{
    [GeneratePietMethod("input-output.png")]
    public static partial string RunWithPipeReader(System.IO.Pipelines.PipeReader input);
}
```

Wraps `PipeReader` as a `StreamReader` for text input.

### 10. Output to `TextWriter`

```csharp
using Esolang.Piet;

var textWriterOutput = new StringWriter();
PietSample.RunWithTextWriter(textWriterOutput);
Console.WriteLine($"RunWithTextWriter: {textWriterOutput}");

partial class PietSample
{
    [GeneratePietMethod("hello-world.png")]
    public static partial void RunWithTextWriter(System.IO.TextWriter output);
}
```

Uses `output` directly (`null` is treated as `TextWriter.Null`).

### 11. Output to `PipeWriter`

```csharp
using Esolang.Piet;
using System.IO.Pipelines;

var outputPipe = new Pipe();
PietSample.RunWithPipeWriter(outputPipe.Writer);
outputPipe.Writer.Complete();
var pipeWriterResult = new StreamReader(outputPipe.Reader.AsStream()).ReadToEnd();
Console.WriteLine($"RunWithPipeWriter: {pipeWriterResult}");

partial class PietSample
{
    [GeneratePietMethod("hello-world.png")]
    public static partial void RunWithPipeWriter(System.IO.Pipelines.PipeWriter output);
}
```

Writes each output byte to the `PipeWriter` as a raw byte.

### 12. GIF with `codelSize`

Specify `codelSize` when the codel size cannot be inferred from the file.

```csharp
using Esolang.Piet;

PietSample.RunDotGif();
PietSample.RunDotCodel11Gif();
Console.WriteLine($"RunHw111Gif: {PietSample.RunHw111Gif()}");

partial class PietSample
{
    [GeneratePietMethod("dot.gif", codelSize: 1)]
    public static partial void RunDotGif();

    [GeneratePietMethod("dot-codel-11.gif", codelSize: 11)]
    public static partial void RunDotCodel11Gif();

    [GeneratePietMethod("hw1-11.gif", codelSize: 11)]
    public static partial string RunHw111Gif();
}
```

`codelSize` sets the pixel width/height of each codel.

## Combination Rules

- At most one input source: `string` / `string?`, `TextReader`, or `PipeReader`.
- At most one output destination: `TextWriter` or `PipeWriter`.
- At most one `ILogger` / `ILogger<T>` parameter.
- `TextWriter` / `PipeWriter` output parameters can be combined with `void`, `int`, `Task`, `Task<int>`, `ValueTask`, and `ValueTask<int>` return types.
- `TextWriter` / `PipeWriter` output parameters **cannot** be combined with string or byte-sequence return types (`string`, `string?`, `Task<string>`, `Task<string?>`, `ValueTask<string>`, `ValueTask<string?>`, `IEnumerable<byte>`, `IAsyncEnumerable<byte>`) — reports `PT0011`.
- `CancellationToken` may be combined with other supported parameters.
- Use at most one `CancellationToken` parameter.

## Language Version

- Generated code expects C# 9.0 or later features (for example, extended partial methods and `is not` patterns, on top of async iterators and nullable context directives).
- If the consumer project language version is lower than C# 9.0, the generator reports `PT0012` as a warning.

## Logger Support

The generator automatically detects and injects logging support if an `ILogger` or `ILogger<T>` is available. It searches in the following order:

1. **Method Parameters**: If a parameter of type `ILogger` or `ILogger<T>` is declared, it is used directly.
2. **Class Fields**: If no method parameter is provided, the generator searches for a field of type `ILogger` or `ILogger<T>` within the containing class (including accessible fields in base classes).
3. **Primary Constructor Parameters**: If no field is found, a primary constructor parameter of type `ILogger` or `ILogger<T>` is used, for instance methods only. A regular constructor parameter is not detected (it is out of scope in the method body); assign it to a field instead.

When a logger is detected, the generated Piet and Piet++ code will emit `Trace` level logs for each color-transition command execution (see [Generated runtime scope](#generated-runtime-scope) for what is and is not logged).

**Example** (requires a reference to
`Microsoft.Extensions.Logging.Abstractions`, directly or
transitively, and the `hello-world.png` `PietImage`
registration from [Usage](#usage)):

```csharp
using Esolang.Piet;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

Console.WriteLine(new MyPiet(NullLogger<MyPiet>.Instance).Run());

public partial class MyPiet(ILogger<MyPiet> logger)
{
    [GeneratePietMethod("hello-world.png")]
    public partial string Run(); // 'logger' from primary constructor will be used
}
```

## Generated runtime scope

The generated runtime is deliberately narrower than
`Esolang.Piet.Processor` and the `dotnet-piet` / `dotnet-piet-mcp`
tools. A generated method embeds a program the developer chose at
compile time, so it sits inside the application's own trust
boundary, unlike the CLI/MCP surfaces, which run programs supplied
at run time. The generated runtime therefore has:

- **No step counting, step limit, or step events.** There is no
  equivalent of `PietContext.MaxSteps` / `Steps` / `LastStep`, no
  `IOEvent.StepEvent`, and no `CaptureState()` /
  `CaptureResumeState()`.
- **No state tokens and no resuming.** Execution state (position,
  direction pointer, codel chooser, stack, including Piet++ parent
  stacks) lives only in local variables for the duration of the
  call; it cannot be observed, captured, or resumed from outside.
- **No resource limits.** The stack and the output are unbounded,
  and a non-terminating program runs until it is cancelled (see
  the cancellation note below) or the process ends, exactly
  like any other loop in the application. To run a program under a
  step/time/output bound, or to inspect or resume its state, use
  `Esolang.Piet.Processor` (`PietContext`), `dotnet-piet step` (or
  the root command's `--state` / `--max-steps` / `--timeout-ms` /
  `--max-output-bytes` limited form), or the MCP `piet_step` /
  `piet_run` tools instead.
- **Logging as the only observation point.** With an `ILogger`
  (see [Logger Support](#logger-support)), the generated Piet and
  Piet++ runtimes emit a `Trace` log for each color transition
  that executes a command (`Executing Piet command: op=...` /
  `Executing Piet++ command: op=...`, with the block size as
  `value`). White slides and transitions that execute no command
  are not logged.

The generated runtime also differs from `Esolang.Piet.Processor`
in a few observable semantics:

- **Output is one byte per output command.** Both out-number and
  out-char (Piet++: out-int, out-char, and write) write the popped
  value truncated to a single byte (`(byte)value`), instead of the
  Processor's decimal-digits-plus-newline for number output and
  the character itself for character output. The byte is then
  adapted to the method's output shape: written as a raw byte to a
  `PipeWriter`, as `(char)byte` to a `TextWriter`, collected and
  UTF-8-decoded for `string` returns, or yielded for
  `IEnumerable<byte>` / `IAsyncEnumerable<byte>` returns. In
  particular, a program that outputs the number 65 produces `A`,
  not `65` followed by a newline.
- **Piet++ `IEnumerable<byte>` is buffered.** The Piet++
  enumerable form runs the program to completion into a list
  before returning it, so no output is observable (and no input is
  consumed lazily) while it runs; a non-terminating program never
  yields. The Piet enumerable form and both
  `IAsyncEnumerable<byte>` forms stream output as it is produced.
- **Cancellation throws.** The generated Piet and Piet++ loops
  check the `CancellationToken` on every iteration and throw
  `OperationCanceledException` when it fires, including a token
  that is already cancelled before the first command. Output
  already written to a `TextWriter`/`PipeWriter` or already
  yielded from a streaming enumerable form (Piet
  `IEnumerable<byte>`, both `IAsyncEnumerable<byte>` forms) stays
  observable;
  buffered output (a `string` return, or the buffered Piet++
  `IEnumerable<byte>` form) is discarded with the exception
  instead of being returned as a partial result.

## Samples

For a concrete sample project and runnable examples, see [samples/Generator.UseConsole/README.md](../samples/Generator.UseConsole/README.md).

## Diagnostics

| ID | Meaning |
| --- | --- |
| [PT0001](Rules/PT0001.md) | Invalid image path parameter on attribute. |
| [PT0002](Rules/PT0002.md) | Unsupported return type. |
| [PT0003](Rules/PT0003.md) | Unsupported parameter type. |
| [PT0004](Rules/PT0004.md) | Duplicate parameter kind (for input, output, cancellation token, or logger). |
| [PT0005](Rules/PT0005.md) | Image file not found. |
| [PT0006](Rules/PT0006.md) | Invalid image format. |
| [PT0007](Rules/PT0007.md) | Required output interface not provided (Hidden). |
| [PT0008](Rules/PT0008.md) | Required input interface not provided (Hidden). |
| [PT0009](Rules/PT0009.md) | Duplicate image path mapping (Warning; the first matching entry is used). |
| [PT0010](Rules/PT0010.md) | Input interface provided but not required (Hidden). |
| [PT0011](Rules/PT0011.md) | String or byte-sequence return type conflicts with explicit output parameter (`TextWriter`/`PipeWriter`). |
| [PT0012](Rules/PT0012.md) | Consumer language version may be too low (C# 9.0 or later is recommended). |
| [PT0013](Rules/PT0013.md) | Method must be partial. |
| [PT0014](Rules/PT0014.md) | Invalid data URL (unsupported media type, or no `,` separator). |
| [PT0015](Rules/PT0015.md) | Invalid codel size specification (Warning; the fallback value is used). |
| [PT0016](Rules/PT0016.md) | Invalid language specification (Warning; the fallback language is used). |
| [PT0017](Rules/PT0017.md) | Output interface provided but not required (Hidden). |

## See also

- Piet language reference: https://www.dangermouse.net/esoteric/piet.html
- ascii-piet encoding specification: https://github.com/dloscutoff/ascii-piet#encoding-specification
