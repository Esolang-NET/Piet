# Esolang.Piet

[![.NET](https://github.com/Esolang-NET/Piet/actions/workflows/dotnet.yml/badge.svg)](https://github.com/Esolang-NET/Piet/actions/workflows/dotnet.yml)

> This document describes 4.2.0. The `step` debugging command,
> state tokens, the MCP `piet_step`/`piet_parse` tools, and the
> `PietContext` step/state APIs are new in 4.0.0 and are not
> available in 3.2.2 or earlier.

## Quick Start (Generator)

Write a Piet program once, call it as a C# method. Register each
source file as a `PietImage` item in your project file (without
this registration the generator reports `PT0005`, image file not
found); the attribute argument is the file name, or the
`PietLogicalPath` if you set one:

```xml
<ItemGroup>
    <PietImage Include="Programs\hello.png" />
    <PietImage Include="Programs\hello.appp" />
</ItemGroup>
```

```csharp
using Esolang.Piet;

Console.WriteLine(PietSample.HelloWorld());
Console.WriteLine(PietSample.HelloWorldPietPlusPlus());

partial class PietSample
{
    [GeneratePietMethod("hello.png")]
    public static partial string HelloWorld();

    [GeneratePietMethod("hello.appp", language: LanguageType.PietPlusPlus)]
    public static partial string HelloWorldPietPlusPlus();
}
```

For Piet++ sources, select the language either with the
attribute's `language: LanguageType.PietPlusPlus` argument as
above, or with `Language="PietPlusPlus"` metadata on the
`PietImage` item (then the attribute's `language` argument can
be omitted).
The `.appp`/`.txt2` extension alone does not select Piet++ in
the generator. See [Piet++ Formats](#piet-formats) below and the
[Generator README](./Generator/README.md) for details.

## Generator Guide

For detailed Generator signatures, patterns, and source specification (including inline sources), see:

- [Generator README](./Generator/README.md)

The generated runtime is intentionally narrower than the
Processor/CLI/MCP surfaces: a compile-time-embedded program sits
inside the application's own trust boundary, so generated methods
have no step counting or step limit, no step events, no state
capture or state tokens, and no resource limits, and their state
is observable only through `ILogger` `Trace` logs (Piet and
Piet++ color transitions). For bounded execution, state inspection, or
resuming from a state token, use `Esolang.Piet.Processor`,
`dotnet-piet step`, or the MCP `piet_step`/`piet_run`/`piet_state` tools. See
[Generated runtime scope](./Generator/README.md#generated-runtime-scope)
for the full list, including the output semantic differences and
the cancellation behavior.

### Generator Signatures

| Category | Supported types |
| :--- | :--- |
| Attribute argument | `string` image path (a registered `PietImage` file name or `PietLogicalPath`), or an inline `data:` URI; optional `codelSize` and `language` arguments |
| Return type | `void`, `int`, `Task`, `Task<int>`, `ValueTask`, `ValueTask<int>`, `string`, `string?`, `Task<string>`, `Task<string?>`, `ValueTask<string>`, `ValueTask<string?>`, `IEnumerable<byte>`, `IAsyncEnumerable<byte>` |
| Input parameter (at most one) | `string`, `string?`, `TextReader`, `PipeReader` |
| Output parameter (at most one) | `TextWriter`, `PipeWriter` |
| Other parameters | `CancellationToken`, `ILogger` / `ILogger<T>` (a logger can also come from a primary-constructor parameter or a field) |

`byte[]` / `byte[]?` input is not supported. The containing
type may be generic and/or nested, and the method itself may
also be generic (new in 4.2.0). See the
[Generator README](./Generator/README.md#supported-method-signatures)
for the combination rules.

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

These commands install the latest stable release (4.2.0); no
`--prerelease` flag is needed. GitHub Releases also carry
standalone Native AOT executable zips and, for `dotnet-piet-mcp`,
MCP Bundles (`.mcpb`, one per RID: win-x64, linux-x64, osx-x64,
osx-arm64) for MCP clients that install servers from bundles;
see the [dotnet-piet-mcp README](./Interpreter.Mcp/README.md#install).
On a platform or architecture without a bundle, use
`dnx dotnet-piet-mcp` instead.

## Choose Package

| Want to do | Package |
|---|---|
| Generate C# methods from Piet/Piet++ at compile time | Esolang.Piet.Generator |
| Parse source into a Piet program | Esolang.Piet.Parser |
| Execute Piet/Piet++ in-process | Esolang.Piet.Processor |
| Run Piet/Piet++ from CLI (including `step` debugging, state-token resume, and `state` token inspection) | dotnet-piet |
| Run Piet/Piet++ from AI agents (MCP) | dotnet-piet-mcp |

## Piet++ Formats

- `ascii-piet++` text: `.appp`, `.txt2` (row separators `|` or
  `@`; actual newlines are ignored).
- Parser: `PietParser.Parse` selects ascii-piet++ from the
  `.appp`/`.txt2` extension; execute the result as Piet++ by
  passing `LanguageType.PietPlusPlus` to `PietProcessor` /
  `PietContext`.
- Generator: the extension alone does not select Piet++; pass
  `language: LanguageType.PietPlusPlus` on the attribute or set
  `Language="PietPlusPlus"` metadata on the `PietImage` item.
  Inline `data:text/ascii-piet++,...` URIs have no `PietImage`
  item, so they always need the attribute's `language`
  argument.
- CLI: inline `--ascii-piet-text` follows `--piet-plus-plus`,
  and `.appp`/`.txt2` files are Piet++ by extension; see the
  [Interpreter README](./Interpreter/README.md).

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
