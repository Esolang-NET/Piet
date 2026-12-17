# Esolang.Piet

[![.NET](https://github.com/Esolang-NET/Piet/actions/workflows/dotnet.yml/badge.svg)](https://github.com/Esolang-NET/Piet/actions/workflows/dotnet.yml)

## Quick Start (Generator)

Write Piet program once, call it as a C# method.

```csharp
using Esolang.Piet;

Console.WriteLine(PietSample.HelloWorld());
Console.WriteLine(PietSample.HelloWorldPietPlusPlus());

partial class PietSample
{
    [GeneratePietMethod("Programs/hello.png")]
    public static partial string HelloWorld();

    [GeneratePietMethod("Programs/hello.appp", language: LanguageType.PietPlusPlus)]
    public static partial string HelloWorldPietPlusPlus();
}
```

## Generator Guide

For detailed Generator signatures, patterns, and source specification (including inline sources), see:

- [Generator README](./Generator/README.md)

The generated runtime is intentionally narrower than the
Processor/CLI/MCP surfaces: a compile-time-embedded program sits
inside the application's own trust boundary, so generated methods
have no step counting or step limit, no step events, no state
capture or state tokens, and no resource limits, and their state
is observable only through `ILogger` `Trace` logs (Piet color
transitions only). For bounded execution, state inspection, or
resuming from a state token, use `Esolang.Piet.Processor`,
`dotnet-piet step`, or the MCP `piet_step`/`piet_run` tools. See
[Generated runtime scope](./Generator/README.md#generated-runtime-scope)
for the full list, including the output/cancellation semantic
differences.

### Generator Signatures

| Attribute Argument | `partial` Method Parameters (Input) | `partial` Method Return Types (Output) |
| :--- | :--- | :--- |
| `string` (Path/Inline) | `string`, `TextReader`, `PipeReader` | `void`, `int`, `Task<int>`, `ValueTask<int>`, `string`, `Task<string>`, `ValueTask<string>`, `IEnumerable<byte>`, `IAsyncEnumerable<byte>` |

## Implementation Status

| Area | Status |
|---|---|
| Piet program parsing | ✅ |
| Image processing (codel size) | ✅ |
| Runtime execution | ✅ |
| Piet specific instructions | ✅ |
| Piet++ language support | ✅ |

## Install

```bash
dotnet add package Esolang.Piet.Generator
dotnet add package Esolang.Piet.Parser
dotnet add package Esolang.Piet.Processor
dotnet tool install -g dotnet-piet
dotnet tool install -g dotnet-piet-mcp
```

## Choose Package

| Want to do | Package |
|---|---|
| Generate C# methods from Piet/Piet++ at compile time | Esolang.Piet.Generator |
| Parse source into a Piet program | Esolang.Piet.Parser |
| Execute Piet/Piet++ in-process | Esolang.Piet.Processor |
| Run Piet/Piet++ from CLI (including `step` debugging and state-token resume) | dotnet-piet |
| Run Piet/Piet++ from AI agents (MCP) | dotnet-piet-mcp |

## Piet++ Formats

- `ascii-piet++` text: `.appp`, `.txt2`
- With Generator, pass `language: LanguageType.PietPlusPlus` when using Piet++ sources.

## License

This project is licensed under the MIT License - see the [LICENSE](./LICENSE) file for details.


## NuGet

| Project | NuGet | Summary |
|---|---|---|
| [dotnet-piet](./Interpreter/README.md) | [![NuGet: dotnet-piet](https://img.shields.io/nuget/v/dotnet-piet?logo=nuget)](https://www.nuget.org/packages/dotnet-piet/) | Piet command-line interpreter. |
| [dotnet-piet-mcp](./Interpreter.Mcp/README.md) | [![NuGet: dotnet-piet-mcp](https://img.shields.io/nuget/v/dotnet-piet-mcp?logo=nuget)](https://www.nuget.org/packages/dotnet-piet-mcp/) | Piet Model Context Protocol (MCP) server. |
| [Esolang.Piet.Generator](./Generator/README.md) | [![NuGet: Esolang.Piet.Generator](https://img.shields.io/nuget/v/Esolang.Piet.Generator?logo=nuget)](https://www.nuget.org/packages/Esolang.Piet.Generator/) | Piet source generator. |
| [Esolang.Piet.Parser](./Parser/README.md) | [![NuGet: Esolang.Piet.Parser](https://img.shields.io/nuget/v/Esolang.Piet.Parser?logo=nuget)](https://www.nuget.org/packages/Esolang.Piet.Parser/) | Piet source parser. |
| [Esolang.Piet.Processor](./Processor/README.md) | [![NuGet: Esolang.Piet.Processor](https://img.shields.io/nuget/v/Esolang.Piet.Processor?logo=nuget)](https://www.nuget.org/packages/Esolang.Piet.Processor/) | Piet execution engine. |

## Framework Support

| Project | Target frameworks |
|---|---|
| Esolang.Piet.Generator | netstandard2.0 |
| Esolang.Piet.Parser | netstandard2.0, netstandard2.1, net10.0, net11.0 |
| Esolang.Piet.Processor | net10.0, net11.0 |
| dotnet-piet | net11.0 |
| dotnet-piet-mcp | net11.0 |

## Changelog

- [CHANGELOG](./CHANGELOG.md)

## See also

- [The official Piet page](https://www.dangermouse.net/esoteric/piet.html)
- [Piet on Esolangs wiki](https://esolangs.org/wiki/Piet)
