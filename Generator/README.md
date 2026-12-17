# Esolang.Piet.Generator

Piet source generator for .NET.

## Install

```bash
dotnet add package Esolang.Piet.Generator
```


## Usage

You can use PNG, GIF (.gif), ascii-piet text (.txt), or Netpbm PPM (P3, .ppm) as Piet source images.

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

You can also embed small Piet programs inline using a data URI (`data:text/ascii-piet,...`) instead of a `PietImage` item.

In your project file, specify the image via `PietImage` (PNG, .gif, .txt, .ppm all supported):

```xml
<ItemGroup>
    <PietImage Include="samples\hello-world.png" PietLogicalPath="hello-world.png" />
    <PietImage Include="samples\no-op.png" PietLogicalPath="no-op.png" />
    <PietImage Include="samples\ascii-piet-sample.txt" PietLogicalPath="ascii-piet-sample.txt" />
    <PietImage Include="samples\ppm-sample.ppm" PietLogicalPath="ppm-sample.ppm" />
    <PietImage Include="samples\dot.gif" PietLogicalPath="dot.gif" />
    <PietImage Include="samples\dot-codel-11.gif" PietLogicalPath="dot-codel-11.gif" />
    <PietImage Include="samples\hw1-11.gif" PietLogicalPath="hw1-11.gif" />
</ItemGroup>
```


## Supported Piet Image Formats

- PNG (standard)
- GIF (`.gif`)
- ascii-piet text format (`.txt`)
- Netpbm PPM (P3, `.ppm`)

Image format is detected automatically from the file extension.

## Features

- Resolves Piet image paths from `PietImage` items.
- Converts PNG to generator-readable AdditionalFiles via build targets.
- Supports explicit input and output bindings.

## Supported Method Signatures

| Category | Supported types |
| --- | --- |
| Return type | `void`, `int`, `System.Threading.Tasks.Task<int>`, `System.Threading.Tasks.ValueTask<int>`, `string`, `System.Threading.Tasks.Task<string>`, `System.Threading.Tasks.ValueTask<string>`, `System.Collections.Generic.IEnumerable<byte>`, `System.Collections.Generic.IAsyncEnumerable<byte>` |
| Input parameter | `string`, `System.IO.TextReader`, `System.IO.Pipelines.PipeReader` |
| Output parameter | `System.IO.TextWriter`, `System.IO.Pipelines.PipeWriter` |
| Other parameter | `System.Threading.CancellationToken` |

## Required I/O Diagnostics

Exit-code signatures (`int` / `Task<int>` / `ValueTask<int>`) are supported and currently return `0` for normal Piet completion.

When the analyzed Piet program requires I/O, the method signature must expose a compatible mechanism.

- `PT0007` is reported when output is required but no output mechanism is provided.
  Output mechanism means either a non-`void` return type, `System.IO.TextWriter`, or `System.IO.Pipelines.PipeWriter`.
- `PT0008` is reported when input is required but no input mechanism is provided.
  Input mechanism means `string`, `System.IO.TextReader`, or `System.IO.Pipelines.PipeReader`.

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

Returns `Task.FromResult(output)`.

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

- At most one input source: `string`, `TextReader`, or `PipeReader`.
- At most one output destination: `TextWriter` or `PipeWriter`.
- `TextWriter` / `PipeWriter` output parameters can be combined with `void`, `int`, `Task`, `Task<int>`, `ValueTask`, and `ValueTask<int>` return types.
- `TextWriter` / `PipeWriter` output parameters **cannot** be combined with string or byte-sequence return types (`string`, `Task<string>`, `ValueTask<string>`, `IEnumerable<byte>`, `IAsyncEnumerable<byte>`) — reports `PT0011`.
- `CancellationToken` may be combined with other supported parameters.
- Use at most one `CancellationToken` parameter.

## Language Version

- Generated code expects C# 8.0 or later features (for example, async iterators and nullable context directives).
- If the consumer project language version is lower than C# 8.0, the generator reports `PT0012` as a warning.

## Logger Support

The generator automatically detects and injects logging support if an `ILogger` or `ILogger<T>` is available. It searches in the following order:

1. **Method Parameters**: If a parameter of type `ILogger` or `ILogger<T>` is declared, it is used directly.
2. **Primary Constructor Parameters**: If a primary constructor parameter of type `ILogger` or `ILogger<T>` is present in the class, it is used.
3. **Class Fields**: If no parameter or constructor argument is provided, the generator searches for a field of type `ILogger` or `ILogger<T>` within the containing class (including accessible fields in base classes).

When a logger is detected, the generated Piet code will emit `Trace` level logs for each color-transition command execution (see [Generated runtime scope](#generated-runtime-scope) for what is and is not logged; the generated Piet++ runtime accepts and ignores the logger).

**Example:**
```csharp
public partial class MyPiet(ILogger<MyPiet> logger)
{
    [GeneratePietMethod("hello-world.png")]
    public partial void Run(); // 'logger' from primary constructor will be used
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
  the cancellation difference below) or the process ends, exactly
  like any other loop in the application. To run a program under a
  step/time/output bound, or to inspect or resume its state, use
  `Esolang.Piet.Processor` (`PietContext`), `dotnet-piet step` (or
  the root command's `--state` / `--max-steps` / `--timeout-ms` /
  `--max-output-bytes` limited form), or the MCP `piet_step` /
  `piet_run` tools instead.
- **Logging as the only observation point.** With an `ILogger`
  (see [Logger Support](#logger-support)), the generated Piet
  runtime emits a `Trace` log for each color transition that
  executes a command. White slides and transitions that execute no
  command are not logged, and the generated Piet++ runtime accepts
  the logger argument but emits no logs at all.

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
- **Cancellation differs by language.** The generated Piet loops
  check the `CancellationToken` on every iteration and throw
  `OperationCanceledException` when it fires. The generated
  Piet++ loops instead stop silently and return normally (with
  whatever output was produced so far), so a cancelled Piet++
  method is indistinguishable from one that terminated.

## Samples

For a concrete sample project and runnable examples, see [samples/Generator.UseConsole/README.md](../samples/Generator.UseConsole/README.md).

## Diagnostics

| ID | Meaning |
| --- | --- |
| [PT0001](Rules/PT0001.md) | Invalid image path parameter on attribute. |
| [PT0002](Rules/PT0002.md) | Unsupported return type. |
| [PT0003](Rules/PT0003.md) | Unsupported parameter type. |
| [PT0004](Rules/PT0004.md) | Duplicate parameter kind (for input, output, or cancellation token). |
| [PT0005](Rules/PT0005.md) | Image file not found. |
| [PT0006](Rules/PT0006.md) | Invalid image format. |
| [PT0007](Rules/PT0007.md) | Required output interface not provided. |
| [PT0008](Rules/PT0008.md) | Required input interface not provided. |
| [PT0009](Rules/PT0009.md) | Duplicate image path mapping. |
| [PT0010](Rules/PT0010.md) | Input interface provided but not required (Hidden). |
| [PT0011](Rules/PT0011.md) | String or byte-sequence return type conflicts with explicit output parameter (`TextWriter`/`PipeWriter`). |
| [PT0012](Rules/PT0012.md) | Consumer language version may be too low (C# 8.0 or later is recommended). |
| [PT0013](Rules/PT0013.md) | Method must be partial. |

## See also

- Piet language reference: https://www.dangermouse.net/esoteric/piet.html
- ascii-piet encoding specification: https://github.com/dloscutoff/ascii-piet#encoding-specification
