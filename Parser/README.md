# Esolang.Piet.Parser

Core parsing primitives for Piet programs.

This package loads Piet source images and normalizes them into an in-memory program model that can be consumed by processors and tools.

## Install

```bash
dotnet add package Esolang.Piet.Parser
```

This installs the latest stable release (4.1.2); no
`--prerelease` flag is needed. This document describes 4.1.2
plus the features added after 4.1.2 (not yet released);
`PietColorTable`, `PietImageEncoder`, and
`PietParser.TryGetImageDimensions` are new in 4.0.0 and are not
available in 3.2.2 or earlier.


## Usage

```csharp
using Esolang.Piet.Parser;

// Supports PNG, ascii-piet (.txt), ascii-piet++ (.appp/.txt2), and PPM (.ppm)
var program = PietParser.Parse("hello-world.png");
var program2 = PietParser.Parse("ascii-piet.txt");
var program3 = PietParser.Parse("sample.ppm");
var program4 = PietParser.Parse("dot.appp"); // ascii-piet++ (Piet++)

Console.WriteLine($"Size: {program.Width} x {program.Height}");
Console.WriteLine($"Top-left codel: {program[0, 0]}");
```

## API Surface

- `PietParser.Parse(string path)` loads a Piet image file and returns a `PietProgram`; the format is selected from the file extension (`.appp`/`.txt2` parse as ascii-piet++).
- `PietParser`, `AsciiPietParser`, and `AsciiPietPlusPlusParser` also accept `ReadOnlySpan<byte>` (added after 4.1.2): the ascii-piet / ascii-piet++ formats are parsed from the span in place, while GIF, PPM, and the SkiaSharp-decoded image formats are first copied to a `byte[]` for their array/stream-based decoders. `PietParser.TryGetImageDimensions(ReadOnlySpan<byte>, ...)` reads GIF and PNG (IHDR) headers in place and copies only for the other formats.
- `AsciiPietParser` / `AsciiPietPlusPlusParser` parse ascii-piet / ascii-piet++ byte arrays directly, and `AsciiPietFormatter` / `AsciiPietPlusPlusFormatter` format a `PietProgram` back to text.
- `LanguageType` (`Piet` / `PietPlusPlus`) names the language variant; parsing does not select the execution language, so pass `LanguageType.PietPlusPlus` to `Esolang.Piet.Processor` when running a Piet++ program.
- `PietProgram` exposes `Width`, `Height`, `Codels`, and an indexer for coordinate access.
- `PietColor` represents the normalized Piet palette including black, white, and the 18 command colors.
- `PietColorTable.Entries(language)` returns the canonical ascii-piet / ascii-piet++ character-to-color table (character, end-of-line marker, name, exact RGB).
- `PietImageEncoder.EncodePng` / `EncodePpm` render a `PietProgram` back to an image at a given codel size (the inverse of image parsing; PNG encoding uses SkiaSharp, already a dependency for decoding).
- `PietParser.TryGetImageDimensions` reads an image's pixel dimensions from its header without decoding, so callers can bound the decoded size.


## Supported Formats

- PNG (standard Piet images)
- GIF (`.gif`)
- ascii-piet text format (`.txt`, also `.ap` / `.ascii-piet`)
- ascii-piet++ text format (`.appp`, `.txt2`) for Piet++
- Netpbm PPM (P3, `.ppm`)

Other common static raster formats supported by SkiaSharp (such as JPEG) can also be loaded.

Image format is detected automatically from the file extension.
For Piet++ image files (colors beyond the standard Piet
palette), use the `PietParser.TryParse(bytes, ext, codelSize,
LanguageType.PietPlusPlus, out program)` overload so pixels are
matched against the Piet++ colors.

## Notes

- Input is read from an image file path (PNG, .gif, .txt, .appp, .txt2, .ppm and other SkiaSharp-supported static formats)
- Netpbm PPM (`.ppm`) is handled by the built-in P3 parser because SkiaSharp does not decode that format directly.
- Unsupported colors or unknown ascii-piet chars cause parsing to fail.
- This package focuses on normalization, not execution.

## See also

- Piet language reference: https://www.dangermouse.net/esoteric/piet.html
- ascii-piet encoding specification: https://github.com/dloscutoff/ascii-piet#encoding-specification
