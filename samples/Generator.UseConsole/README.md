# Esolang.Piet.Generator.UseConsole Sample

This sample demonstrates how to use Esolang.Piet.Generator with the main method signature patterns.

## Project

- `Esolang.Piet.Generator.UseConsole.csproj`
- `Esolang.Piet.Generator.UseConsole.cs`

## Sample images


This sample uses multiple image formats:

- `samples/no-op.png` (PNG, no input, no output)
- `samples/hello-world.png` (PNG, output)
- `samples/input-output.png` (PNG, input + output)
- `samples/ascii-piet-sample.txt` (ascii-piet text, output)
- `data:text/ascii-piet;codel-size=1,l_ C` (inline ascii-piet data URI, output)
- `samples/ppm-sample.ppm` (PPM, output)
- `samples/dot.gif` (GIF, output)
- `samples/dot-codel-11.gif` (GIF, output, codel size 11)
- `samples/hw1-11.gif` (GIF, input + output, codel size 11)
- `samples/dot.appp` (ascii-piet++ text, Piet++)


Preview:

![no-op.png](samples/no-op.png)
![hello-world.png](samples/hello-world.png)
![input-output.png](samples/input-output.png)
ascii-piet: `samples/ascii-piet-sample.txt`
ppm: `samples/ppm-sample.ppm`
gif: `samples/dot.gif`, `samples/dot-codel-11.gif`, `samples/hw1-11.gif`
ascii-piet++: `samples/dot.appp`

## Config in csproj


Images are connected through `PietImage` items (PNG, .gif, .txt, .appp, .txt2, .ppm all supported). This is the actual
item group from the sample project file; note
`Language="PietPlusPlus"` on `dot.appp`, which selects the
Piet++ language for that source (the `.appp` extension alone
only selects the ascii-piet++ text format — alternatively, pass
`language: LanguageType.PietPlusPlus` on the
`[GeneratePietMethod]` attribute):

```xml
<ItemGroup>
  <PietImage Include="samples\no-op.png" PietLogicalPath="no-op.png" />
  <PietImage Include="samples\hello-world.png" />
  <PietImage Include="samples\input-output.png" PietLogicalPath="input-output.png" />
  <PietImage Include="samples\ascii-piet-sample.txt" PietLogicalPath="ascii-piet-sample.txt" />
  <PietImage Include="samples\ppm-sample.ppm" PietLogicalPath="ppm-sample.ppm" />
  <PietImage Include="samples\dot.gif" />
  <PietImage Include="samples\dot-codel-11.gif" />
  <PietImage Include="samples\hw1-11.gif" />
  <PietImage Include="samples\dot.appp" Language="PietPlusPlus" />
</ItemGroup>
```

## Run

```bash
dotnet run --project samples/Generator.UseConsole/Esolang.Piet.Generator.UseConsole.csproj --framework net10.0
```

Example output:

```text
RunAsciiPiet:
RunInlineAsciiPiet:
RunPpm:
Running Piet generated sample...
Hello, world!
RunToString: Hello, world!

RunToTaskString: Hello, world!

RunToValueTaskString: Hello, world!

RunToEnumerableBytes: Hello, world!

RunToAsyncEnumerableBytes: Hello, world!

RunWithStringInput:
RunWithTextReader:
RunWithPipeReader:
RunWithPipeWriter: Hello, world!

RunWithTextWriter: Hello, world!

RunHw111Gif:Hello, world!
```

## Signature patterns shown in this sample

- `void` with no explicit I/O
- `string` return
- `System.Threading.Tasks.Task<string>` return
- `System.Threading.Tasks.ValueTask<string>` return
- `System.Collections.Generic.IEnumerable<byte>` return
- `System.Collections.Generic.IAsyncEnumerable<byte>` return
- `string` input
- `System.IO.TextReader` input
- `System.IO.Pipelines.PipeReader` input
- `System.IO.Pipelines.PipeWriter` output
- `System.IO.TextWriter` output

### Method to image mapping

- `RunNoOp` -> `no-op.png`
- `RunToString` -> `hello-world.png`
- `RunToTaskString` -> `hello-world.png`
- `RunToValueTaskString` -> `hello-world.png`
- `RunToEnumerableBytes` -> `hello-world.png`
- `RunToAsyncEnumerableBytes` -> `hello-world.png`
- `RunWithStringInput` -> `input-output.png`
- `RunWithTextReader` -> `input-output.png`
- `RunWithPipeReader` -> `input-output.png`
- `RunWithPipeWriter` -> `hello-world.png`
- `RunWithTextWriter` -> `hello-world.png`
- `RunAsciiPiet` -> `ascii-piet-sample.txt`
- `RunPpm` -> `ppm-sample.ppm`
- `RunInlineAsciiPiet` -> `data:text/ascii-piet;codel-size=1,l_ C`
- `RunDotAsciiPietPlusPlus` -> `dot.appp`
- `RunDotGif` -> `dot.gif`
- `RunDotCodel11Gif` -> `dot-codel-11.gif` (codel size 11)
- `RunHw111Gif` -> `hw1-11.gif` (codel size 11)

`RunToConsole` is a handwritten wrapper that forwards to `RunWithTextWriter(Console.Out)`.

## Supported Piet Image Formats

- PNG (standard)
- GIF (static, `.gif`)
- ascii-piet text format (`.txt`, also `.ap` / `.ascii-piet`)
- ascii-piet++ text format (`.appp`, `.txt2`) for Piet++
- Netpbm PPM (P3, `.ppm`)

Image format is detected automatically from the file extension.
The Piet++ language itself is selected with
`Language="PietPlusPlus"` metadata on the `PietImage` item or
`language: LanguageType.PietPlusPlus` on the attribute.

## See also

- Piet language reference: https://www.dangermouse.net/esoteric/piet.html
