# Changelog

All notable changes to this repository are documented in this file.

The format is based on Keep a Changelog.

## [Unreleased]

## [4.3.0] - 2026-12-25

### Added

- `dotnet-piet`: the state JSON form can now be turned back into a state token with `dotnet-piet state --from-json <json>` (`-` reads the JSON from standard input), writing the issued token to standard output without executing anything. Only a form with the source embedded (`sr`) is accepted: a hash-only form (`sh` without `sr`) is refused, as is a completed state (the interpreter trapped, unable to move in any direction). The form is validated structurally before issuance — format version and language tag, unknown or duplicated keys, dimensions and cumulative-count bounds, position/`dp`/`cc` ranges, the stack form matching the language, and for Piet++ the node graph (reference range, cycles, unreachable nodes, nesting and parent depth within the token limits) — the embedded source must parse as its format and fit `wd`/`ht`, and the issued token is decoded back to confirm it carries the same state before it is handed out. A refused form is `error: <message>` on standard error with exit code `1`. The conversion is CLI-only: there is no MCP reverse tool, and no `--force` flag, because Piet has no fingerprint state to drop on the way back — a conversion either loses nothing or is refused. Internally both directions share a synchronous `TryGetState`/`TrySetState` pair in the shared CLI/MCP core, returning `false` plus a warning list (stable code plus caller-safe message) on rejection and an empty warning list on success; the Processor assembly now grants the shared core internal access for the Piet++ shell/fill graph construction and the flood-fill/retry rules the completed-state check reuses.

## [4.2.0] - 2026-12-23

### Changed

- Version set to `4.2.0`, aligned with the shared Abstractions 4.2.0 release. Updated `Esolang.Generator.Abstractions`, `Esolang.Interpreter.Abstractions`, and `Esolang.Processor.Abstractions` dependencies to `4.2.0`.

### Added

- `Esolang.Piet.Parser`: `ReadOnlySpan<byte>` overloads for all ten byte-array entry points (`PietParser.TryParse` / `Parse` / `TryGetImageDimensions` / the `LanguageType` `TryParse`, and `AsciiPietParser` / `AsciiPietPlusPlusParser` `LooksLike*` / `Parse` / `TryParse`), so a slice of a larger buffer can be parsed without first copying it to its own array. The ascii-piet / ascii-piet++ formats are scanned and decoded from the span in place, and `TryGetImageDimensions` reads GIF and PNG (IHDR) headers in place; GIF, PPM, and the SkiaSharp-decoded image formats are still copied to a `byte[]` internally, because those decoders take arrays or streams, and the XML documentation says so at each overload. A `byte[]` argument still binds to the existing `byte[]` overload (exact match beats the implicit span conversion), so existing call sites are unambiguous and unchanged; passing `null` to the ascii parsers' `byte[]` overloads now throws `ArgumentNullException` instead of `NullReferenceException`. On netstandard2.0, where `ReadOnlySpan<byte>` comes from the `System.Memory` package, the Parser now references that package explicitly instead of relying on SkiaSharp's transitive dependency to supply the public API type.


- `Esolang.Piet.Generator`: a generic `GeneratePietMethod` method now generates an implementation, aligning Piet with the Brainfuck, Funge, and Whitespace generators. It previously reported `PT0003` (unsupported parameter type) for every generic method, whatever its constraints, and only the error stub repeated the type parameter list and constraint clauses. The generated implementation now repeats them too (including `class?`/nullable constraint annotations, type-parameter constraints such as `where T : U?`, keyword-named type parameters such as `@class`, type parameters named like the built-in constraint keywords (`@notnull`, named bare in the generated declaration where it resolves to the in-scope type parameter, and `@unmanaged`, which keeps its `@` as a contextual keyword), and `allows ref struct`), on generic and nested containing types as well. `PT0003` remains for genuinely unsupported parameter types, including a parameter whose type is a method type parameter, and an unsupported return type still reports `PT0002`; those error stubs keep repeating the type parameters and constraints so only the Piet diagnostic appears. Generated locals are now also allocated against the method's type parameter names, so a type parameter named like a generated local (`__pietBytes`) cannot collide with it (`CS0412`). A `ref` / `ref readonly` return of a supported type (`ref int`) now reports `PT0002` with a matching error stub, matching the Whitespace generator; the binder binds by return type alone, so it previously generated a body returning a value from a by-reference method (for a generic method this was masked by the old `PT0003` rejection).

- `dotnet-piet` / `dotnet-piet-mcp`: a state token can now be inspected as JSON without executing anything, via the new `dotnet-piet state <token>` subcommand (`-` reads the token from standard input) and the new MCP `piet_state` tool (`state` argument, `timeoutMs` default 5000 capped at 30000, structured result `status`/`state`/`error` with `completed`/`invalid_request`/`timeout`). The form is read-only — it describes a token and cannot be edited back into one — and is the compact short-key envelope shared with the other Esolang-NET languages, duplicated on the Piet side with no Abstractions change: `v` format version (1), `lg` language tag (2 for Piet), `sr` embedded source or `sh` source hash as lowercase hex, `sy` `"ascii-piet++"` for Piet++ in the MCP `format` argument's spelling and absent for standard Piet (the `"ascii-piet"` default; Piet has no custom-alphabet option, so `cu` never appears), `wd`/`ht` program dimensions, `st` cumulative steps hoisted to the envelope and not repeated in `x`, `ic` input consumed, `cl` input declared complete, and `x` the Piet state (`p` position `[x,y]`, `dp`/`cc`, and the full untruncated stack: `s` integer array bottom-first for standard Piet, or the Piet++ graph form mirroring the token payload's node table — `n` nodes in first-reach order from the parents then the current stack, integers as numbers and nested stacks as `[id]` references to a node's index in `n` so sharing is preserved, `c` current node id, `pa` parent node ids outermost first). Keys are one or two characters (`JsonPropertyName` on the model, source-generated serialization, Native AOT safe), and `null`/`false`/zero values are omitted throughout, so an absent key reads as its default (including `x` defaults `[0,0]`/dp 0/cc 0/empty stack, and the whole `n`/`c`/`pa` table for a single empty Piet++ current stack with no parents). The conversion lives in the shared CLI/MCP core (`Interpreter.Step`), not as a new Processor library API. An invalid token is `error: <message>` on standard error with exit code 1 from the CLI, and `invalid_request` with the decoder's caller-safe message from MCP, mirroring how `step`/`piet_step` report a bad `--state`/`state` argument.

### Changed

- `Esolang.Piet.Processor` / `Esolang.Piet.Generator`: flood-filling the current color block and sliding through white codels no longer allocate on every step. The interpreter only needs the block's codel count and the eight edge codels (one per direction-pointer / codel-chooser pair), so the per-step `List` of block cells, `Queue`, visited `bool[]`, and the white slide's `HashSet` are gone: a counting flood fill now reuses generation-stamp and index-queue arrays allocated once per run, tracks the block extremes while filling, and selects the edge codel from them, and the white slide is a straight line that needs no visited set (a direction pointer outside 0-3 keeps its historical failed-slide / already-arrived behavior explicitly). The generated Piet and Piet++ runtimes carry the same change, so generated methods allocate nothing per step for block filling or white slides either. Semantics and the public API are unchanged. Measured through the public API on a 220x50 program bouncing between two 5,000-codel blocks through a 20-codel white strip (`GC.GetAllocatedBytesForCurrentThread`, 2,000 steps after warmup): allocation fell from about 144,965 bytes/step to about 94 bytes/step, and the marginal cost between 2,000- and 20,000-step runs is 48 bytes/step, which is the per-step `PietStepInfo` alone — the flood fill and white slide themselves allocate zero bytes per step after the one-time scratch allocation (two `int` arrays sized by the program, plus a 16-entry edge table in generated code). `PietContext.CaptureState` reuses its own scratch across snapshots, separate from the run's, so capturing state per step does not allocate program-sized arrays either.

### Fixed

- `Esolang.Piet.Generator`: the `PietImage` conversion targets now follow the Brainfuck generator's hardened shape. Item preparation runs on every build, so the generated `AdditionalFiles` are always registered for compilation and editorconfig generation even when the conversion itself is skipped as up-to-date (previously an up-to-date skip dropped them and the generator could report `PT0005`, image not found, on incremental builds). Same-named images in different directories no longer overwrite each other in the intermediate directory (the relative directory is kept, with `..` segments and drive-letter colons neutralized so the output cannot escape it), the default logical path falls back to the item's `Link` metadata before the bare file name, a read-only intermediate file no longer fails the overwrite, the intermediate files are registered in `FileWrites` so Clean removes them, `PietImage` items are registered as IDE up-to-date-check inputs, directories are created explicitly, and the separators the targets add are forward slashes. Editing `CodelSize` / `Language` / `PietLogicalPath` metadata in the project file (or an imported props/targets file) also re-runs the conversion, because the project files are conversion inputs; unchanged output is not rewritten, so an unrelated project edit does not force a recompile. The `AnalyzerReleases.Shipped.md` / `AnalyzerReleases.Unshipped.md` files are now registered as `AdditionalFiles` in the Generator project, as in the other Esolang-NET generators, so the Roslyn release-tracking analyzers actually see them.
- Documentation: the Generator README no longer claims the `Task<string>` form returns `Task.FromResult(output)`; the generated method is `async` and awaits the asynchronous execution core. The package READMEs now describe 4.2.0; during development they described themselves as covering 4.1.2 plus the features added after 4.1.2 (not yet released), matching the Funge wording, instead of claiming to describe 4.1.2 while documenting unreleased features.
- CI: PR CI now asserts that the `.snupkg` symbol packages are actually produced (Parser/Processor in the pack job, both tools for every RID/`any` in the Native AOT job), and probes the osx-x64, osx-arm64, and portable `any` MCP executables with `initialize` / `tools/list` / `piet_parse`, joining the win-x64 and linux-x64 bundle smoke tests so no packed MCP shape goes unlaunched. The medium-risk timing tests (infinite loop plus a wall-clock timeout) no longer assume 300 ms is enough to parse and take the first step on a starved runner: the state/resume assertions use a 2 s budget whose outcome does not race machine speed, and the remaining short-budget and cancel-during-execution tests document why their outcomes are speed-independent.

## [4.1.2] - 2026-12-22

### Changed

- Version set to `4.1.2`, aligned with the shared Abstractions 4.1.2 release. Updated `Esolang.Generator.Abstractions`, `Esolang.Interpreter.Abstractions`, and `Esolang.Processor.Abstractions` dependencies to `4.1.2`, which escapes keyword names in binder expressions and fixes logger auto-detection accessibility.

### Added

- `dotnet-piet-mcp`: GitHub Releases now also carry MCP Bundles (`.mcpb`), one per RID (`dotnet-piet-mcp-<tag>-win-x64.mcpb`, `-linux-x64`, `-osx-x64`, `-osx-arm64`), for MCP clients that install servers from bundles. Each bundle holds the Native AOT executable with the `libSkiaSharp` it needs beside it under `server/` (the same flat layout as the standalone executable zips, extracted from the RID tool package), a generated `manifest.json` (manifest_version 0.3, binary server, platform restricted to the bundle's OS, the icon resized to 512x512, and static `initialize` / `tools/list` responses captured from the linux-x64 executable and shared by all four bundles), and `LICENSE`. The release workflow validates and packs the bundles with a pinned, hash-verified `mcpb.cli` before NuGet staging, smoke-tests the unpacked linux-x64 bundle against the static responses (including a `piet_parse` PNG render through the bundled `libSkiaSharp`), and includes the bundles in the build provenance attestation and the Release assets (asserting 8 standalone zips and 4 bundles); the Windows bundle gets the same build-and-smoke treatment in the Native AOT CI win-x64 job (the linux-x64 bundle path is exercised there too), and the release workflow probes the win-x64 executable with `libSkiaSharp.dll` beside it on its Windows AOT runner before anything is staged. The bundles are unsigned. The MCP Registry submission is generated at publish time: `publish-mcp.yml` downloads the four bundles from the GitHub Release `v<version>` by exact asset name, verifies each bundle's build-provenance attestation and bundled manifest name/version, computes their SHA-256, and appends them as `registryType: "mcpb"` packages (asset URL identifier, `fileSha256`, stdio transport) to a submission copy of `server.json`, failing clearly if an asset is missing; the repository `server.json` stays NuGet-only so no hash is committed stale. The manifest description and long description name `dnx dotnet-piet-mcp` as the fallback for platforms or architectures without a bundle.

### Fixed

- `Esolang.Piet.Generator`: keyword-named parameters, logger fields, and logger primary constructor parameters now compile. The generated declaration already escaped keyword method/parameter/containing-type/type-parameter/namespace names, but the generated body emitted the binder's raw names as expressions, so a string input named `@using`, a `TextWriter` named `@public`, a cancellation token named `@protected`, or a logger field named `@class` produced unparsable generated code with no Piet diagnostic. Binder names are now verbatim-escaped at every emission site in the generated body (input, output, cancellation token, and logger expressions, including the nullable-string input normalization); escaping is idempotent, so it stays correct if the shared binder starts escaping names itself. Generated locals and local functions (`__pietBytes`, `__pietReadNumber`, `__pietByte`, and the inner `__line`/`__ct`-style names) are now allocated against the names already in scope in the generated body (method parameters and type parameters, plus containing and base types' type parameters, member names, and constructor parameter names), gaining trailing underscores on collision: a user parameter with such a name previously collided with the generated declaration (`CS0136`), and a logger field or primary constructor parameter with such a name was shadowed by the generated local, so the logger expression silently referred to the local. With no collision the historical generated names are unchanged. The generated `GeneratedPietInfo` attribute is now fully qualified (`global::Esolang.Piet.GeneratedPietInfo`), so a user type named `Esolang` in an enclosing namespace no longer shadows it. Error-stub paths (generic method `PT0003`, missing image `PT0005`, unsupported return type `PT0002`, and the `PT0018` non-partial containing type path) were audited with keyword names throughout and already compiled with only the Piet diagnostic; regression tests now cover them together with the success paths.
- `Esolang.Piet.Generator`: the generated Piet++ runtime now honors cancellation and the detected logger, matching the generated Piet runtime. Its three execution loops (sync/enumerable, async, async-enumerable) previously stopped silently when the `CancellationToken` fired and returned normally with whatever partial output had been produced, so a cancelled Piet++ method was indistinguishable from one that terminated; they now check the token on every iteration and throw `OperationCanceledException`, including for an already-cancelled token. Output already written to a `TextWriter`/`PipeWriter` or already yielded from an `IAsyncEnumerable<byte>` stays observable, while buffered output (a `string` return or the buffered Piet++ `IEnumerable<byte>` form) is discarded with the exception instead of being returned as a partial result. The Piet++ runtime also previously accepted the detected `ILogger` argument and ignored it; it now emits a `Trace` log per color-transition command (`Executing Piet++ command: op={Op}, value={Value}, index={Index}`, event id 1, distinct from Piet's message/event id 0 because the op numbering differs), with white slides and no-command transitions not logged, as in Piet. `LoggerUtilities` now carries each language's log method only when a method of that language is generated. The Processor side was checked and is unchanged: `Esolang.Piet.Processor` has no logger surface, and both its Piet and Piet++ event loops end with a normal `End` event on cancellation (the step engine distinguishes timeout/caller cancellation from its own token state), so there is no Piet/Piet++ mismatch there to align.

## [4.1.1] - 2026-12-21

### Changed

- Version set to `4.1.1`, aligned with the shared Abstractions 4.1.1 release. Updated `Esolang.Generator.Abstractions`, `Esolang.Interpreter.Abstractions`, and `Esolang.Processor.Abstractions` dependencies to `4.1.1`, which fixes `MethodSignatureBinder` logger auto-detection binding names that are out of scope or shadowed in the generated method body.

### Fixed

- `dotnet-piet` / `dotnet-piet-mcp`: the portable `any` tool packages now ship symbol packages (`.snupkg`) again, so their PDBs are registered on NuGet.org's symbol server like the other Esolang-NET languages. Both tool projects carried an unconditional `<IncludeSymbols>false</IncludeSymbols>` (added 2026-12-03 together with the native SkiaSharp PDB exclusion), which suppressed symbols for every pack shape. It is now the same conditional override the Funge CLI uses: symbols are disabled only for the RID-less pointer pack, which has no implementation files and would fail packing a snupkg with `NU5017`, while RID-specific and `any` packs keep theirs. Verified by packing both tools with `-r any`: each `.snupkg` contains only the managed `Esolang.Piet.Interpreter.Step` / `Esolang.Piet.Parser` / `Esolang.Piet.Processor` PDBs under `tools/net11.0/any/` — no native `libSkiaSharp.pdb` (the existing `ExcludeNativePdbsFromToolPackage` target still keeps it out of the tool packages) — and the no-RID pointer packs still produce only the pointer `.nupkg`. The release workflow already stages the `any` packages without `--no-symbols` (only the RID-specific AOT packages get it), so the snupkgs are picked up automatically from the next release; no workflow change was needed, and the published 4.1.0 packages are unaffected.

- `Esolang.Piet.Generator`: a `GeneratePietMethod` method in a generic or nested containing type now generates a matching implementation, aligning Piet with the Brainfuck, Funge, and Whitespace generators. The generated partial declaration previously repeated only the innermost type name, dropping its type parameter list and every outer type, so it declared a different type and the compilation failed with `CS8795`/`CS0759` and no Piet diagnostic. The whole containing chain is now repeated (type parameter lists with interface variance and verbatim escaping for keyword type/type-parameter/namespace names; constraints and base lists are not repeated, as a partial type carries them on one part only), on the error-stub paths as well as the success path, so a generic method (`PT0003`, still unsupported) or a missing image (`PT0005`) inside a generic or nested type also reports only the Piet diagnostic. The error stub additionally copies `unsafe` from an unsafe containing type, so a stub signature naming a pointer type no longer fails with `CS0214`; the success path deliberately does not copy it, as an async/iterator body inside an unsafe type would fail with `CS4004`/`CS1629`. A containing type that is not declared `partial`, or is `file`-local, cannot be merged with at all (the generated part would conflict with it, `CS0260`, or declare a different type from the generated file, `CS8795`/`CS0759`); such a method now reports the new `PT0018` error and nothing is generated for it, instead of broken code with no Piet diagnostic.

- Documentation: the Generator README logger auto-detection order now matches the implementation (method parameter, then containing-type field, then primary constructor parameter for instance methods); it previously listed the primary constructor parameter before fields.

- CI: the coverage job now adds the GitHub Packages NuGet source like the other jobs, so it can restore a just-released Abstractions version before NuGet.org promotion.

## [4.1.0] - 2026-12-21

### Changed

- Updated `Esolang.Generator.Abstractions`, `Esolang.Interpreter.Abstractions`, and `Esolang.Processor.Abstractions` dependencies to `4.1.0`, following the shared Abstractions 4.1.0 release, and these packages' version to `4.1.0`.

### Fixed

- `Esolang.Piet.Generator`: a generic `GeneratePietMethod` method now reports only `PT0003` (generic methods are unsupported). The generated error stub previously omitted the type parameter list, its constraints, and the `static` modifier, so it did not match the defining partial declaration and the compiler added spurious `CS0759`/`CS8795` errors for every generic method, constrained or not. The stub now repeats the type parameters and their constraints (including `class?`/nullable constraint annotations and `allows ref struct`), so no `CS0761`/`CS8667` appears either. The same stub matching applies on the other error paths (for example a missing image, `PT0005`) when the method is generic. The generated implementing declaration (error stub and success path alike) also now matches the defining declaration's `unsafe`/`readonly` modifiers and omitted accessibility, escapes keyword method/parameter names (`@class`), and preserves `ref`/`ref readonly` and nullable (`string?`/`T?`) return types, which previously produced `CS0764`/`CS8663`/`CS8799`/`CS8818` or nullability warnings for those shapes.

- `samples/Generator.PackageProbe`: the local package source (`artifacts/local-packages`) is now only added to restore when the folder exists, so building the probe in a fresh clone no longer fails with `NU1301` (local source does not exist). Pack the Generator into that folder first to verify the local nupkg; without it, restore uses the published package from nuget.org. The probe's `Esolang.Piet.Generator` reference was also updated from the stale `1.0.0` to the current `4.1.0`, so a locally packed current build is actually the version restore selects, and the probe itself was repaired to build and run against the current Generator: its `hello-world.png` was a 1x1 placeholder that fails with `PT0006`, replaced with the real hello-world image from `samples/Generator.UseConsole`, and the generated method now returns `string` (a `void` method over an output program throws `PT0007` at run time).

## [4.0.1] - 2026-12-18

### Added

- Release workflow: GitHub Releases now automatically include standalone Native AOT executable zips (`dotnet-piet-<tag>-<rid>.zip` and `dotnet-piet-mcp-<tag>-<rid>.zip` for win-x64, linux-x64, osx-x64, and osx-arm64), each holding the executable flat alongside the `libSkiaSharp` it needs for image decoding and conversion, extracted from the corresponding RID tool package and covered by the same build provenance attestation as the packages. The 4.0.0 zips were assembled and uploaded by hand; from the next release on they are produced by the workflow.

### Fixed

- `dotnet-piet-mcp`: shortened the MCP Registry `server.json` description to 92 characters. The 4.0.0 description was 162 characters, over the registry's 100-character limit, so publishing 4.0.0 to the registry failed validation (422); the shortened text still names `piet_run`, `piet_step` with state tokens, and `piet_parse`. No package behavior changed, and the registry entry for 4.0.0 references the already-published NuGet package, so no re-release was needed.

- `dotnet-piet` / `dotnet-piet-mcp`: the top-level tool packages are now RID pointer packages, so `dnx` and `dotnet tool install` automatically select the Native AOT package for the user's platform (win-x64, linux-x64, osx-x64, osx-arm64), falling back to the portable `any` package elsewhere. Previously the release workflow packed the top-level packages with `-p:ToolPackageRuntimeIdentifiers=""`, which made them portable DLL packages almost identical to `any`, so the RID-specific AOT packages were never selected and every install ran the portable build. The tool projects now enable `PublishAot` unless the RID is the `any` fallback (set in the project, not as a global property, so it does not propagate into the netstandard2.0 target of `Esolang.Piet.Parser`), and the no-RID pack defaults `CreateRidSpecificToolPackages` to `false` in the tool projects because the RID packages are built separately on each OS (without it, the pointer pack would also try to build the host RID package inline and fail with `NETSDK1047`). The RID and `any` packages, the standalone executable zips, and the MCP Registry `server.json` / `McpServer` package type on the `dotnet-piet-mcp` pointer package are unchanged; this takes effect from the next release, and the published 4.0.0 packages are unaffected.

## [4.0.0] - 2026-12-18

This is the stable 4.0.0 release. It consolidates the 4.0.0 prerelease line
(`4.0.0-alpha`, `4.0.0-alpha.2`, and the unreleased `4.0.0-alpha.4`
development state described below) on the stable shared Abstractions
`4.0.0`; the entries below are the changes since `4.0.0-alpha.2`, and the
`4.0.0-alpha` / `4.0.0-alpha.2` sections further down remain part of this
release. Upgrading from 3.2.2 therefore includes those prerelease changes
as well, including the breaking `RunAsyncEnumerable(bool emitStepEvents,
CancellationToken)` signature change from `4.0.0-alpha.2`.

### Added

- `Esolang.Piet.Generator`: added `PT0017` (Output interface provided but not required, Hidden), the output counterpart of `PT0010`: a `TextWriter` / `PipeWriter` parameter on a program with no output command now reports a Hidden diagnostic. String / byte-sequence return types do not report it, and generation is unchanged.
- `dotnet-piet`: added a `step` subcommand and state-token acceptance, mirroring the MCP `piet_step`/`piet_run` semantics. `step [path] [--steps N] [--input TEXT] [--input-closed] [--json] [--codel-size N] [--ascii-piet-text TEXT] [--piet-plus-plus]` executes up to a total step count (default 1,000, no upper limit; `0` observes the initial state) with the root command's language determination (inline text follows `--piet-plus-plus`, `.appp`/`.txt2` files are Piet++, other files execute as Piet; `--ascii-piet` is not accepted), writing program output to standard output and the status/state summary (position, dp/cc, current block, last step, stack, input consumed, and the `stateToken` to resume from) to standard error. `--input` supplies the input in full (`--input -` reads standard input in full and implies `--input-closed`); exhausting it stops with `waiting_input` unless `--input-closed` declares it complete (reads past the end then push nothing), and the declaration is stored in the issued token once the input was fully consumed. `--state <token>` with `--advance-steps N` (default 1,000) resumes incrementally from a token issued by `step`, the root command, or the MCP tools, without re-executing and without a source (the token embeds the converted ascii-piet/ascii-piet++ text plus the program dimensions, so an image-origin token resumes without the image; a supplied source must match the token, and `--input` is then only the appended part beyond `inputConsumed`). `--json` writes the MCP `piet_step` result shape (including `stateToken`) to standard output, also for `invalid_request` errors such as a malformed token. Exit codes: `0` for `completed`/`paused`/`output_limit`, `3` for `waiting_input`, `124` for `timeout`, `1` for `invalid_request`/`parse_error`/`runtime_error`. CLI bounds are relaxed relative to the MCP caps: steps are uncapped, and `--timeout-ms`/`--max-output-bytes` bound the execution only when specified. The root command gained the matching `piet_run` form: `--state <token>` resumes source-less under an optional `--max-steps` budget (additional steps when resuming; without it the run executes to completion), and `--input`/`--timeout-ms`/`--max-output-bytes`/`--json` (the `piet_run` result shape) work as in `step` except that the input is always declared complete for the call; specifying any of these options switches the root command from console execution to the limited form, and root execution without them (including `parse --output-image` and `colors`) is unchanged. The step/run execution core and result records moved from `dotnet-piet-mcp` into a new internal `Interpreter.Step` project (`Esolang.Piet.Interpreter.Step`, not published as a package; shipped inside both tool packages) shared by the CLI and the MCP server, with the hosts passing their own bounds (MCP caps vs. the CLI's relaxed limits), so the result shape, state tokens, and semantics cannot drift between the surfaces; the MCP tools' behavior, caps, and result fields are unchanged.
- `dotnet-piet-mcp`: added a `piet_parse` tool converting between Piet images and ascii-piet / ascii-piet++ text in either direction. Passing `imageBase64` (base64 PNG/GIF/PPM/JPEG, or a `data:` URI) returns the canonical text suitable as `piet_run`/`piet_step` source; passing `source` text renders a PNG returned both as an MCP image content block and as `imageBase64` in the structured result (default scale 10 pixels per codel). The result always carries `colorTable`, the full character-to-color correspondence for the format (character, ascii-piet end-of-line marker, color name, exact `#RRGGBB`), and the server instructions summarize the encoding, so agents no longer need to guess which character is which color. Bounds align with `piet_run`/`piet_step`: source 1,000,000 characters / 1,000,000 expanded codels, image 1,048,576 decoded bytes / 16,777,216 pixels (checked from the image header before decoding) / 1,000,000 codels, output PNG 16,777,216 pixels, `timeoutMs` default 5,000 capped at 30,000; outcomes are `completed` / `invalid_request` / `parse_error` / `timeout` in the structured result with `isError` unset, as in the other tools. `dotnet-piet` gained the same conversion: `parse` (and the root command) accept `--output-image <path>` (`.png`, `.ppm`, or `-` for PNG on standard output) with `--image-codel-size` (default 10), `parse` also accepts inline `--ascii-piet-text`, and `parse --piet-plus-plus` now interprets image colors as Piet++ colors so rendered images parse back to the same text (previously it only reformatted Piet color indices as ascii-piet++ characters); the root command's `--piet-plus-plus` execution behavior is unchanged. The conversion core lives in `Esolang.Piet.Parser` and is shared by both surfaces: `PietColorTable` (canonical character/color/RGB table, also backing the CLI `colors` command, which now shows the hex color), `PietImageEncoder.EncodePng`/`EncodePpm` (new text-to-image rendering; PNG via SkiaSharp, already a parser dependency for decoding, PPM via a built-in P3 writer), and `PietParser.TryGetImageDimensions` (header-only dimension read for GIF/PPM/SkiaSharp formats and the raw PNG fallback).
- `Esolang.Piet.Processor`: added resumable execution state. `PietContext.CaptureResumeState()` captures the complete state at the last completed step boundary without truncation (position, direction pointer, codel chooser, completed-step count, the full current stack, and in Piet++ every parent stack) as a `PietResumeState` of `PietResumeStack`/`PietResumeValue` nodes, and the new `PietContext(program, language, initialState)` constructor resumes execution from such a state with cumulative step counting (`Steps`, step events, and the `MaxSteps` comparison include the resumed steps). Shared Piet++ stacks keep their identity in both directions (a duplicated nested stack and the current stack appearing in its parent resume as one shared stack); a stack that contains itself cannot be captured and `CaptureResumeState()` returns `null` for it. States can also be constructed directly to start from an arbitrary state, with range validation in the state constructor and position/language validation in the context constructor. The bounded display snapshot `CaptureState()` is unchanged. State-token serialization also lives in this package so the MCP server and the CLI share one form: `PietStateToken.Encode`/`Decode` convert between a `PietResumeState` (plus source or its SHA-256 hash, language, cumulative input count, whether the input was declared complete (`inputClosed`), and the program dimensions) and an opaque compressed base58 token string, with `PietStateTokenData`, `PietStateTokenException`/`PietStateTokenErrorKind` distinguishing corruption, version mismatch, language mismatch, and limit excess, and the size limits exposed as constants. The stored source is always converted ascii-piet/ascii-piet++ text plus the dimensions (never the original form or a codel size): `PietStateToken.FormatSource` produces that text from a parsed program (writing all-black Piet++ rows with a black codel so re-parsing keeps them), the `Encode(PietProgram, ...)` overload issues a token directly from a parsed program, and `PietStateToken.RestoreProgram`/`ExpandProgram` parse the converted text back and pad it with black codels to the stored dimensions, restoring the trailing black columns the text trims. The `inputClosed` declaration is part of the token state, matching Brainfuck: resuming keeps the input closed and must not append more input. The envelope format (magic, version, language tag, flags, CRC32, smallest-of none/Deflate/Brotli compression) is shared with the other Esolang-NET languages; only the payload is Piet-specific.
- `dotnet-piet-mcp`: `piet_step` gained state tokens for incremental execution alongside the existing stateless re-execution. Results that stop at a resumable state (`paused`, `waiting_input`, `timeout`, `output_limit`, `runtime_error`) now carry an opaque `stateToken` (compressed, base58-encoded; `null` on `completed`, or with `stateTokenUnavailableReason` explaining why issuance was given up, e.g. a Piet++ stack that contains itself or a state too large to encode). Passing it back as `state` with `advanceSteps` (default 1,000, capped at 100,000,000) resumes from that exact state without re-executing: `outputText` then contains only this call's increment, `input` only the appended part beyond the cumulative `inputConsumed` (unconsumed input such as a partial number line is not retained and must be re-supplied), and `steps`/`requestedSteps` stay cumulative. By default the token embeds the source and format, so resuming needs neither; `includeStateSource: false` embeds only a SHA-256 source hash (first 16 bytes over format name and source), so resuming requires the same source again. `steps` and `state` are mutually exclusive, and a source/format passed when resuming must match the token. Tokens are validated on decode (magic, format version, language, flags, CRC32, base58, 1,000,000-character and 16 MB expanded-size caps, payload structure, and stack size/nesting/parent-depth limits) and rejected as `invalid_request` with distinct messages for corruption, version mismatch, language mismatch, and limit excess, never echoing token content. Serialization is `Esolang.Piet.Processor`'s `PietStateToken` API, shared with the CLI; the envelope format is shared with the Brainfuck and Funge implementations. `source` is now optional in the tool schema (required unless resuming from a source-embedding token), and `PietStepResult` gained `stateToken`/`stateTokenUnavailableReason` fields appended after the existing ones. The token also stores the `inputClosed` declaration and the program dimensions alongside the ascii-piet/ascii-piet++ source text (stored as supplied by the MCP tools; a token issued elsewhere from an image stores its converted text): once the supplied input was fully consumed under an `inputClosed` declaration, resuming keeps it closed without repeating `inputClosed` and appending more input is `invalid_request` (while supplied input is still unconsumed at the stop point, the token stays open so the remainder can be re-supplied when resuming), and a token issued elsewhere (for example by the CLI from an image, as converted text plus dimensions) resumes with its trailing black columns padded back. `piet_run` accepts the same token through a new `state` argument (with `includeStateSource` alongside): `source`/`format` may be omitted when the token embeds the source, a hash-only token requires the same source again, and a mismatched source/format or appended input after `inputClosed` is `invalid_request`, so a `piet_step` `steps: 0` initial token can be executed source-less under a step limit. In `piet_run`, `maxSteps` is the call's step budget (from the start, or additional steps when resuming), `outputText` is only the call's increment when resuming, and the new `steps`/`inputConsumed` reporting is cumulative; `step_limit`, `timeout`, and `runtime_error` stops carry a fresh `stateToken` to continue from, while `output_limit` carries only `stateTokenUnavailableReason` (its `outputText` already contains a prefix of the incomplete step's output, which a boundary token would duplicate; `piet_step`'s `output_limit` token remains resumable). Input given to `piet_run` is always declared complete for that call: tokens it issues store `inputClosed` once the supplied input was fully consumed, and stay open while unconsumed input remains so the remainder can be re-supplied when resuming; use `piet_step` to keep the input open across a `waiting_input` stop. `PietRunResult` gained `inputConsumed`/`stateToken`/`stateTokenUnavailableReason` fields appended after the existing ones, and `piet_run`'s `source` is now optional in the tool schema.

- `Esolang.Piet.Processor`: added step-boundary state reporting. `PietContext` now records the interpreter state at every completed step boundary and exposes it through the new `LastStep` property (`PietStepInfo`: command name, from/to colors, block size, and positions; the command is `null` for white slides) and `CaptureState()`, which returns a `PietStateSnapshot` (position, direction pointer, codel chooser, current block color and size, a copy of the stack as recursive `PietStackValue`s, the Piet++ parent-stack depth, and the full top-level `StackDepth` plus a `StackTruncated` flag). `CaptureState` accepts optional limits (top-level element count, total node count allocated from the top of the stack downward, and nesting depth) that are applied while converting, iteratively, so a huge or deeply nested Piet++ stack is never copied in full only to be truncated by the caller and deep nesting cannot overflow the call stack. Capturing while a step is suspended at an I/O event returns the previous boundary, and a trapped program end records the final direction pointer / codel chooser after the blocked-move retries. Applies to both Piet and Piet++ execution; the Generator's generated runtime does not use `PietContext` and is unaffected.
- `dotnet-piet-mcp`: added a `piet_step` tool for debugging. It re-executes the program statelessly from the start up to a total step count (`steps`, default 1,000, capped at 100,000,000; `0` observes the initial state) and returns the output so far plus the interpreter state (position, dp/cc, current block, last step, and the stack as recursive JSON, truncated to the top 256 elements / 1,024 nodes allocated from the top of the stack downward / 32 nesting levels, with the full depth reported as `stackDepth` and any omission flagged as `stackTruncated`; the depth cap keeps a deeply nested Piet++ stack below the JSON depth limit instead of failing to serialize). Input is passed in full on every call with `inputConsumed` reported; exhausting it stops with `waiting_input` (including an unterminated number line, which a later call can complete by appending the rest of the line and a newline) unless `inputClosed` declares the input complete, in which case reads past the end push nothing as in `piet_run`. Character I/O is BMP-only, as in `piet_run`.

### Changed

- Documentation: audited the READMEs and source comments against the 4.0.0 implementation. Each README now states that it describes 4.0.0 and which features are not in 3.2.2 or earlier, with install commands left unpinned for the stable release (no `--prerelease`). The Generator signature tables (root and Generator READMEs) now match the implementation — non-generic `Task`/`ValueTask`, nullable `string?` input and `string?`/`Task<string?>`/`ValueTask<string?>` returns, `TextWriter`/`PipeWriter` output parameters, and `ILogger`/`ILogger<T>` were missing, and `byte[]` input is called out as unsupported — and the root Quick Start now shows the required `PietImage` registration (without it, copy-pasting reported `PT0005`). ascii-piet++ (`.appp`/`.txt2`) is now listed in the Generator, Parser, and sample format lists, with the two ways to select the Piet++ language in the generator (`language: LanguageType.PietPlusPlus` on the attribute or `Language="PietPlusPlus"` metadata on the `PietImage` item; the extension alone does not select it) explained in the root, Generator, and sample READMEs, and Piet++ execution via `LanguageType.PietPlusPlus` documented in the Parser and Processor READMEs. `PT0007`/`PT0008`/`PT0010` are now documented as Hidden by default (generation succeeds; reaching the I/O command without a mechanism throws `InvalidOperationException`), and the `PT0007` output-mechanism definition was corrected: only string/byte-sequence returns and `TextWriter`/`PipeWriter` parameters count, not exit-code or void-equivalent returns (`int`, `Task`, `ValueTask`, and friends) as previously stated, the Logger example gained its `using` directives and package note, the missing `Generator/Rules/PT0012.md` page was created (the diagnostic itself already existed), the sample README now lists `dot.appp` and matches the sample project file, the Interpreter README's launch-profile example targets `net11.0` (the project's only target framework) and its stale initial-development "Current Status" section was removed (as was the Processor README's), and the root `--piet-plus-plus` help text and README now state the full language-determination rule (inline text follows the flag, `.appp`/`.txt2` files are Piet++ by extension, other files execute as Piet with the flag selecting the ascii-piet++ output format, or Piet++ color interpretation with `--output-image`). The MCP Registry `server.json` description now mentions `piet_step`, state tokens, and `piet_parse` instead of only `piet_run`. Source comments: the legacy name "ascii-piet2" in `AsciiPietPlusPlusParser` XML documentation became "ascii-piet++" (the `text/ascii-piet2` data-URI content type remains accepted as a legacy alias, now commented as such), the generated async runtime's header comment no longer claims it returns `Task<byte[]>` (output goes through the `writeOutput` callback), and all empty XML documentation tags (`<param></param>`, `<returns></returns>`, and friends) were filled in or removed. No behavior changed except the CLI help text.
- Documentation: the Generator's generated-runtime scope is now stated explicitly (root README and Generator README, "Generated runtime scope"). A compile-time-embedded program sits inside the application's own trust boundary, unlike the run-time-supplied programs the CLI/MCP surfaces execute, so the generated runtime has no step counting, step limit, step events, `LastStep`/`CaptureState`, state tokens or resuming, and no resource limits (stack and output are unbounded); execution state lives only in local variables, and the only observation point is `ILogger` `Trace` logging of Piet color-transition commands (white slides and no-command transitions are not logged, and the generated Piet++ runtime accepts and ignores the logger). The semantic differences from `Esolang.Piet.Processor` are documented alongside: output is one byte per output command for both out-number and out-char (Piet++ out-int/out-char/write likewise), adapted to the method's output shape, instead of decimal-plus-newline / character output; the Piet++ `IEnumerable<byte>` form is buffered (runs to completion before returning) while the Piet enumerable and both async-enumerable forms stream; and cancellation throws `OperationCanceledException` from the generated Piet loops but stops the generated Piet++ loops silently with a normal return. No generated code changed.
- Documentation and samples: the Generator examples in the root and Generator READMEs are now complete top-level-statement `Program.cs` snippets (call sites first, then the `partial` class carrying the `[GeneratePietMethod]` methods) instead of declaration-only or separate declaration and call fragments; the sample projects already used this form, and the `samples/Generator.UseConsole` README example output was updated to match the sample's actual output. The `dotnet-piet-mcp` entry point was likewise converted from `static class Program { static async Task<int> Main() }` to top-level statements with `[ExcludeFromCodeCoverage] static partial class Program { }`, preserving behavior, exit code, and the coverage exclusion.
- Updated `Esolang.Generator.Abstractions`, `Esolang.Interpreter.Abstractions`, and `Esolang.Processor.Abstractions` dependencies to the stable `4.0.0`, and these packages' version to `4.0.0`, following the shared Abstractions 4.0.0 release (the prerelease line leading to it included the `4.0.0-alpha.4` fix to `StateTokenBase58.Encode` for envelopes past roughly 1.92 MB). The state-token envelope codec (magic, format version, language tag, flags, CRC32, smallest-of none/Deflate/Brotli compression, base58, and the payload varint/string primitives) is no longer duplicated in `Esolang.Piet.Processor`; it now uses the shared `StateTokenFormat` / `StateTokenBase58` / `StateTokenPayloadWriter` / `StateTokenPayloadReader` base from `Esolang.Processor.Abstractions`, with only the Piet payload layout remaining here. The token format version is unchanged (1): tokens issued before this change decode identically, and re-encoding the same state reproduces the same token. Envelope malformations (bad base58/magic/flags/checksum/compression) now share one `Malformed` message ("The state token is malformed or corrupted.") instead of naming the specific defect; version mismatch, language mismatch, and limit excess keep their distinct messages; payload-primitive malformations (truncated/overlong/overflowing varints, invalid UTF-8) likewise share one message per primitive kind instead of naming the specific defect.
- `Esolang.Piet.Generator`: generated declarations (generated methods, the Piet/Piet++ runtimes, and the generated attribute classes) now carry `[GeneratedCode("Esolang.Piet.Generator", "<version>")]`, with the version taken from the generator assembly's informational version, so coverage and analysis tools can include or exclude the generated code per declaration instead of by file name.
- `Esolang.Piet.Generator`: generated code no longer contains dead IO delegates. The IO scan now checks every ordered pair of adjacent codels (all four directions) and distinguishes in-number, in-char, and output commands, so a delegate for a command kind that can never execute is omitted entirely; a required-but-missing IO interface now passes a shared runtime throw helper instead of a per-method throw delegate. Unreachable runtime lines (Piet `case 0`, the `FindEdge` default throw, the white-slide visited set, and the discarded retry update after a failed white slide) were removed, and `#if` branches in the generated input/output adapters were simplified. Generated behavior is unchanged, except that passing `null` as the string input of a program that never reads input no longer throws `ArgumentNullException` from an unused `StringReader`. Note that PT0007/PT0008 may now be reported for programs where an IO command is encoded by a reverse-direction adjacency even if execution never reaches it, because the scan is a sound over-approximation.

### Fixed

- `Esolang.Piet.Generator`: an unsupported data URL media type (for example `data:image/png,...`) no longer throws inside the generator. It previously surfaced as CS8785 and stopped generation for every Piet method in the compilation; it is now the per-method `PT0014` error (the affected method becomes a throwing stub, other methods still generate). A data URL without the `,` separator between header and payload likewise reports `PT0014` instead of the misleading `PT0005` (image file not found).
- `Esolang.Piet.Generator`: invalid codel size / language specifications are no longer silently ignored. They keep falling back (with the exceptions noted below) and now warn: `PT0015` for a negative attribute `codelSize` (attribute `codelSize: 0` remains the unspecified sentinel and does not warn), `PietImage` `CodelSize` metadata that is not a positive integer (`"abc"`, `"0"`, `"-3"`; the latter two previously reached the parser and surfaced as `PT0006`), and invalid or duplicate data URL `codel-size` parameters (a later valid value still wins; non-positive values previously surfaced as `PT0006`, like the metadata ones); `PT0016` for an undefined attribute `language` value such as `(LanguageType)999` (now ignored in favor of the `PietImage` language instead of silently running as Piet) and for `PietImage` `Language` metadata other than `Piet` / `PietPlusPlus` (`"Foo"` previously leaked into the payload and failed as `PT0006`; `"999"` silently ran as Piet; a defined numeric `"0"` / `"1"` is still accepted). Metadata warnings are reported even when the attribute argument overrides the value.
- `Esolang.Piet.Generator`: `PT0012` (language version may be too low) now warns below C# 9.0 instead of below C# 8.0, because the generated code assumes C# 9.0 (extended partial methods, `is not` patterns). The diagnostic ID, category, and Warning severity are unchanged, so no `AnalyzerReleases` Changed Rules entry is needed.
- `Esolang.Piet.Generator`: a generated method (or error stub) whose containing type is a `readonly struct`, `ref struct`, `readonly ref struct`, or `readonly record struct` now copies `readonly` / `ref` into the generated `partial` declaration, as `record` already was. Omitting them made the generated part a different type kind from the user's declaration, so the two did not merge and compilation failed; this matches the Brainfuck generator.
- `Esolang.Piet.Generator`: nullable reader/writer parameters (`TextReader?` / `PipeReader?` / `TextWriter?` / `PipeWriter?`) no longer produce CS8602/CS8604 warnings in the generated code; a null argument is treated like `TextReader.Null` / `TextWriter.Null` (input reads as EOF, output is discarded) instead of throwing at runtime.
- `Esolang.Piet.Generator`: `PT0009` (duplicate image path mapping) is now actually reported. The diagnostic was declared and documented but never emitted, so when multiple `AdditionalFiles` entries matched the attribute's image path — through their own paths or through the `PietImage` logical path recorded in the transformed text — the first entry silently won. It is now a warning (it was declared as an error): generation continues with the first matching entry, and the message lists every `AdditionalFiles` path mapped to the image path so the conflicting entries can be located. A single entry matching through both its own path and its logical path is one mapping and does not warn.
- `Esolang.Piet.Generator`: moved the `PT0013` (Method must be partial) entry from `AnalyzerReleases.Unshipped.md` to `AnalyzerReleases.Shipped.md` under `Release 2.0.0.0`, the version it shipped in; no diagnostic behavior changed.
- `Esolang.Piet.Processor`: `PietContext.Steps` now counts completed steps only, advancing at the step boundary together with `LastStep` / `CaptureState()`; previously it was incremented before the step's command ran, so during an I/O event or after a runtime error (for example a divide overflow) it was one ahead of the boundary state. The `MaxSteps` check still runs before the exceeding step executes, and `PietStepLimitException` still leaves `Steps == MaxSteps`. This also makes the `piet_run` result's `steps` exclude a step stopped by `output_limit`, `timeout`, or `runtime_error`.
- `dotnet-piet`: `--piet-plus-plus` inline text and `.appp`/`.txt2` files now also execute in Piet++ mode; previously such sources were parsed as ascii-piet++ but run as Piet, so Piet++ extended colors could index outside the Piet hue table and crash.
- `Esolang.Piet.Generator`: generated enumerable execution no longer terminates after the first output command; output bytes are yielded and execution continues.
- `Esolang.Piet.Generator`: generated `PipeReader` number input now consumes one line at a time (waiting for a partial line to complete) instead of parsing and discarding the whole buffered content, so following character/number input is preserved.

## [4.0.0-alpha.2] - 2026-12-15

### Changed

- Updated `Esolang.Generator.Abstractions`, `Esolang.Interpreter.Abstractions`, and `Esolang.Processor.Abstractions` dependencies to `4.0.0-alpha.2`. Following the new `IEventProcessor` signature, step-event emission moved from `PietContext.EmitStepEvents` (removed) to the enumeration argument: `RunAsyncEnumerable(bool emitStepEvents = false, CancellationToken cancellationToken = default)`. Existing positional `CancellationToken` arguments must become named (`cancellationToken: ...`) or move after the new first argument. `PietContext.MaxSteps` / `Steps` are unchanged.

## [4.0.0-alpha] - 2026-12-15

### Added

- `Esolang.Piet.Processor`: added `PietContext`, an execution context carrying the program, language variant, an optional step limit (`MaxSteps`, default unlimited), and the executed-step count (`Steps`); `PietProcessor` now takes a context as its primary constructor, with the existing program-based constructor kept for compatibility. One step is one successful move to the next color block, including white slides; blocked move attempts do not count. Exceeding the limit throws the new `PietStepLimitException` before the exceeding step's command executes. Applies to both Piet and Piet++ execution.
- `Esolang.Piet.Processor`: added `PietContext.EmitStepEvents` (default `false`); when enabled, an `IOEvent.StepEvent` is yielded after each executed step, following any I/O events that step produced.
- `dotnet-piet-mcp`: `piet_run` gained a `maxSteps` parameter (default 10,000,000, capped at 100,000,000), a `steps` result field, and a `step_limit` status, aligning the execution bounds with `dotnet-brainfuck-mcp`. The parameter and result field are appended after the existing ones, preserving positional compatibility of `PietMcpTools.RunAsync` and `PietRunResult`.

### Changed

- Updated `Esolang.Generator.Abstractions`, `Esolang.Interpreter.Abstractions`, and `Esolang.Processor.Abstractions` dependencies to `4.0.0-alpha`, which adds `IOEvent.StepEvent` used by `PietContext.EmitStepEvents`.

## [3.2.2] - 2026-12-15

### Fixed

- `dotnet-piet-mcp`: corrected the MCP Registry server name casing to `io.github.Esolang-NET/piet-mcp` (and the matching `mcp-name` ownership marker in the package README). The registry's GitHub namespace permission check is case-sensitive against the organization login, so the lowercase name from 3.2.1 was rejected with 403 on publish.

## [3.2.1] - 2026-12-15

### Changed

- `dotnet-piet-mcp`: prepared for listing in the official MCP Registry. Added the ownership-verification marker (`mcp-name: io.github.esolang-net/piet-mcp`) to the package README, corrected `registryBaseUrl` in `.mcp/server.json` to `https://api.nuget.org/v3/index.json`, and added `"runtimeHint": "dnx"` so registry clients invoke the server via `dnx`.

## [3.2.0] - 2026-12-15

### Added

- Added `dotnet-piet-mcp` (`Esolang.Piet.Interpreter.Mcp`): a Model Context Protocol (MCP) server over stdio exposing a single `piet_run` tool for one-shot Piet execution from ascii-piet text source (or ascii-piet++ text for Piet++), with time (including parsing) and output limits and a cap on the expanded codel count. It ships as a separate Native AOT dotnet tool package with the `McpServer` package type and `.mcp/server.json`, keeping the MCP SDK out of the `dotnet-piet` CLI binary.

### Changed

- Version aligned to `3.2.0` across the Esolang-NET language repositories (Brainfuck, Piet, and Funge); `3.1.0` was skipped for this repository. The shared Abstractions dependencies remain at `3.0.0`.
- `dotnet-piet`: enabled `StripSymbols` for Native AOT tool packages, separating native symbols into a `.dbg` file instead of embedding them in the executable, and excluding symbol files from the publish output so they are not shipped in the RID tool packages. This reduces the linux-x64 executable from about 10.7 MB to about 4.0 MB.

## [3.0.0] - 2026-12-04

### Added

- Added `.NET 11` (`net11.0`) target framework support across libraries, tests, and `dotnet-piet` CLI tool, and upgraded C# language version to C# 15 (`LangVersion=15`).

### Changed

- **Breaking**: Dropped EOL `.NET 8` (`net8.0`) and `.NET 9` (`net9.0`) target frameworks across packages and tests; updated `dotnet-piet` CLI tool to target `net11.0`.
- Updated `Esolang.Generator.Abstractions`, `Esolang.Interpreter.Abstractions`, and `Esolang.Processor.Abstractions` dependencies to `3.0.0`, and aligned shared test/logging dependencies (`Microsoft.Extensions.Logging 10.0.6`, `Basic.Reference.Assemblies.* 1.8.15`).
- CI & Release workflows: installed both `.NET 10` and `.NET 11` runtimes, upgraded Generator Package E2E target to `net11.0`, and aligned RID-specific AOT package staging with `--no-symbols`.

## [2.0.6] - 2026-12-04

### Fixed
- `Esolang.Piet.Generator`: excluded packaged Windows native `libSkiaSharp.dll` files under `analyzers/dotnet/cs/runtimes/` from MSBuild `@(Analyzer)` items in `buildTransitive/Esolang.Piet.Generator.targets` so consuming projects no longer emit `CS8034` warnings (or fail under `TreatWarningsAsErrors=true`).

## [2.0.5] - 2026-12-03

### Added
- Added SLSA build provenance attestations (`actions/attest-build-provenance`) for `.nupkg` and `.snupkg` artifacts across both AOT (`build-aot`) and library/meta-package (`publish`) release jobs.

### Changed
- Enabled `ContinuousIntegrationBuild=true` during release builds and packing for reproducible builds.
- Updated GitHub Actions versions in `release.yml` (`actions/checkout@v6`, `actions/setup-dotnet@v5`, `actions/upload-artifact@v7`, `actions/download-artifact@v8`).

## [2.0.4] - 2026-12-02

### Changed
- Upgraded the .NET SDK version to `11.0.0` in `global.json` and CI workflows.
- Migrated NuGet.org release workflow to Trusted Publishing (OIDC) and Staged Publishing (`dotnet package stage push`).
- Updated `Esolang.Generator.Abstractions`, `Esolang.Interpreter.Abstractions`, and `Esolang.Processor.Abstractions` package references to `2.0.4`.
- Migrated test projects from MSTest to TUnit.
- `Esolang.Piet.Parser`: added `CancellationToken cancellationToken = default` to parse APIs with backward-compatible call patterns, and propagated cancellation through file reads and parse loops.
- `Esolang.Piet.Generator`: now propagates `SourceProductionContext.CancellationToken` to parser calls during source generation.
- `Esolang.Piet.Interpreter` (CLI): streamlined command registration and now propagates command cancellation tokens through parser call paths (including `parse` subcommand action).
- `Esolang.Piet.Parser` / `Esolang.Piet.Generator` / related tests: replaced `SixLabors.ImageSharp` with `SkiaSharp` `4.148.0`, with package versions centrally managed via `Directory.Build.targets`.
- `Esolang.Piet.Parser`: kept Netpbm PPM (P3, `.ppm`) support via a built-in parser because `SkiaSharp` does not decode PPM directly.
- `Esolang.Piet.Generator`: analyzer packaging now ships `SkiaSharp` and required native assets instead of `SixLabors.ImageSharp`.

### Fixed
- `Esolang.Piet.Generator`: fixed runtime source appending and nullable string input support.
- `Esolang.Piet.Parser` (`ascii-piet++`): row separators now accept both `|` and `@` markers while continuing to ignore actual newline characters (`\r`, `\n`).
- `dotnet-piet` (`Esolang.Piet.Interpreter`): updated ascii-piet++ color table/help text to include `|` / `@` as supported row-separator characters.

## [2.0.1] - 2026-06-04

### Added
- `Esolang.Piet.Generator`/ `Esolang.Piet.Processor`: added Piet++ language support.
- `Esolang.Piet.Parser`: added ascii-piet++ text parsing/formatting support (`.appp`, `.txt2`).
- `dotnet-piet` (`Esolang.Piet.Interpreter`): added `colors` subcommand to display the ascii-piet color/character table.
- `dotnet-piet` (`Esolang.Piet.Interpreter`): added `--piet-plus-plus` flag to the `colors` subcommand to display the ascii-piet++ color/character table instead.
- `dotnet-piet` (`Esolang.Piet.Interpreter`): added `--piet-plus-plus` flag to the `parse` subcommand and the root command to parse/run programs as ascii-piet++.

### Changed
- `Esolang.Piet.Parser`: renamed format naming from `ascii-piet2` to `ascii-piet++`.

### Fixed
- `Esolang.Piet.Generator`: fixed language detection override caused by Roslyn default attribute arguments.
- `Esolang.Piet.Parser`: trimmed trailing Black codels in AsciiPiet and AsciiPietPlusPlus formatters.

## [2.0.0] - 2026-06-03

### Changed
- **Breaking**: Migrated `Esolang.Piet.Processor` and `Esolang.Piet.Interpreter` to `Esolang.Abstractions` v2.0.0.

### Added
- `Esolang.Piet.Generator`: Added PT0013 diagnostic for enforcing partial method declaration.

## [1.1.2] - 2026-05-25

### Added
- `Esolang.Piet.Generator`: Implement logging support for runtime instructions.
- `Esolang.Piet.Generator.Tests`: Standardized test utility methods and improved diagnostic logging for test failures.

## [1.1.1] - 2026-05-09

### Added

- `dotnet-piet` (`Esolang.Piet.Interpreter`): added `--ascii-piet-text` option to execute inline ascii-piet text directly without requiring a file path.
- `Esolang.Piet.Interpreter.Tests`: added CLI tests for inline ascii-piet input mode and argument-validation paths (missing input source / conflicting path+inline input).
- `Esolang.Piet.Interpreter.Tests`: added hybrid conformance vectors combining inline ascii-piet checks and sample-file checks (hello-world, ascii-piet text, PPM, GIF) for execution exit-code and representative output verification.
- `Esolang.Piet.Generator.Tests`: added sample-based conformance vectors using real sample assets to verify generation succeeds without diagnostics.
- `Esolang.Piet.Generator`: `PT0008` / `PT0007` Severity `Error`→ `Hidden`

### Changed

- `Esolang.Piet.Generator`: `TextWriter` and `PipeWriter` output parameters can now be combined with `int`, `Task`, `Task<int>`, `ValueTask`, and `ValueTask<int>` return types. Only string/byte-sequence return types (`string`, `Task<string>`, `ValueTask<string>`, `IEnumerable<byte>`, `IAsyncEnumerable<byte>`) still conflict with explicit output parameters (`PT0011`).
- `Esolang.Piet.Generator`: PT0011 diagnostic message updated to clarify that only string or byte-sequence return types conflict with output parameters.
- `dotnet-piet` (`Esolang.Piet.Interpreter`): root command `path` argument is now optional and validated conditionally so either `path` or `--ascii-piet-text` must be supplied.
- Package metadata: added NuGet `PackageTags` for packable Piet packages (`Generator`, `Parser`, `Processor`, `dotnet-piet`) to improve search/discovery.

### Fixed

- `Esolang.Piet.Generator`: `Task` and `ValueTask` return types were missing the `async` modifier on the generated method signature when combined with `TextWriter` or `PipeWriter` parameters.

## [1.1.0] - 2026-05-08

### Added

- `Esolang.Processor.Abstractions` (`Esolang.Processor` namespace): shared execution abstractions package (`IProcessor<TProgram>`, `ITextProcessor<TProgram>`, `IPipeProcessor<TProgram>`).
- `Esolang.Piet.Processor.Tests`: coverage for `RunToEnd(...)` and `RunToEndAsync(...)` on `PietProcessor`.
- `Esolang.Piet.Parser`: Added `AsciiPietFormatter` to convert `PietProgram` instances to ascii-piet text format without trailing newlines.
- `dotnet-piet`: Added `parse` subcommand to parse image files and output ascii-piet text format.
- `dotnet-piet`: Added `--ascii-piet` option to output parsed program as ascii-piet text instead of executing it.

### Changed

- `Esolang.Piet.Processor`: `PietProcessor` now implements `ITextProcessor<PietProgram>` and exposes `RunToEnd(...)` / `RunToEndAsync(...)` with integer exit codes.
- `Esolang.Piet.Processor`: switched abstraction source from local `Processor/IProcessor.cs` to `Esolang.Processor.Abstractions` package.
- `dotnet-piet` (`Esolang.Piet.Interpreter`): command execution path now calls `RunToEnd(...)`.
- `Esolang.Piet.Generator/README.md` and `samples/Generator.UseConsole`: documented and added a sample for inline ascii-piet data URI usage via `GeneratePietMethod("data:text/ascii-piet;codel-size=1,l_ C")`.
- `Esolang.Piet.Generator`: added return-type support for `int`, `Task<int>`, and `ValueTask<int>` (returns `0` on normal completion).
- `Esolang.Piet.Generator`: generated runtime internal class and internal entry methods are now annotated with `[EditorBrowsable(EditorBrowsableState.Never)]`.
- Build/package baseline: incremented `AssemblyVersion` / `FileVersion` to `1.1.0.3`.

### Fixed

- `Esolang.Piet.Generator`: fixed inline data URI MIME handling to accept `text/ascii-piet` (while keeping backward compatibility for legacy `text/acii-piet`).

## [1.0.0] - 2026-05-06

### Added

- Piet.Parser / Piet.Generator: Added support for ascii-piet text format (`.txt`) and Netpbm PPM (P3, `.ppm`).
- Piet.Parser / Piet.Generator: Added GIF (`.gif`) input support.
- dotnet-piet: Added the `--codel-size` option.
- Generator: Added generated `GeneratedPietInfo` metadata attribute.
- Source generator now reports warning `PT0012` when the consumer language version is below C# 8.0.
- Added generator tests to validate C# 12 parse-option compatibility and minimum-language warning behavior.
- Expanded tests across Generator/Parser/Processor and improved overall coverage.

### Changed

- Changed `GeneratedPietInfo.path` output from absolute paths to project-relative paths.
- Standardized generator behavior to emit throwing method bodies even when diagnostics such as `PT0001` are reported.
- Refactored runtime DP branch logic into explicit branches and removed unreachable default paths.
- Translated documentation comments to English and filled missing XML comments on public APIs.
- Build/package baseline: incremented `AssemblyVersion` / `FileVersion` to `1.0.0.2`.
- `dotnet-piet`: enabled trimming/AOT analyzer-related properties and marked tool package as AOT-compatible for `net8.0+`.

### Fixed

- Source generator async byte-stream path now passes a bound cancellation token to `PipeReader.ReadAsync(...)` for better cancellation responsiveness.
- Generator tests: standardized calls to pass the shared test `CancellationToken` where supported.

## [0.1.0-preview-1] - 2026-04-16

### Added

- Initial repository structure for Piet support.
- Parser, processor, and interpreter package skeletons.

[Unreleased]: https://github.com/Esolang-NET/Piet/compare/v4.2.0...HEAD
[4.2.0]: https://github.com/Esolang-NET/Piet/compare/v4.1.2...v4.2.0
[4.1.2]: https://github.com/Esolang-NET/Piet/compare/v4.1.1...v4.1.2
[4.1.1]: https://github.com/Esolang-NET/Piet/compare/v4.1.0...v4.1.1
[4.1.0]: https://github.com/Esolang-NET/Piet/compare/v4.0.1...v4.1.0
[4.0.1]: https://github.com/Esolang-NET/Piet/compare/v4.0.0...v4.0.1
[4.0.0]: https://github.com/Esolang-NET/Piet/compare/v3.2.2...v4.0.0
[4.0.0-alpha.2]: https://github.com/Esolang-NET/Piet/compare/v4.0.0-alpha...v4.0.0-alpha.2
[4.0.0-alpha]: https://github.com/Esolang-NET/Piet/compare/v3.2.2...v4.0.0-alpha
[3.2.2]: https://github.com/Esolang-NET/Piet/compare/v3.2.1...v3.2.2
[3.2.1]: https://github.com/Esolang-NET/Piet/compare/v3.2.0...v3.2.1
[3.2.0]: https://github.com/Esolang-NET/Piet/compare/v3.0.0...v3.2.0
[3.0.0]: https://github.com/Esolang-NET/Piet/compare/v2.0.6...v3.0.0
[2.0.6]: https://github.com/Esolang-NET/Piet/compare/v2.0.5...v2.0.6
[2.0.5]: https://github.com/Esolang-NET/Piet/compare/v2.0.4...v2.0.5
[2.0.4]: https://github.com/Esolang-NET/Piet/compare/v2.0.1...v2.0.4
[2.0.1]: https://github.com/Esolang-NET/Piet/compare/v2.0.0...v2.0.1
[2.0.0]: https://github.com/Esolang-NET/Piet/tree/v2.0.0
[1.1.2]: https://github.com/Esolang-NET/Piet/tree/v1.1.2
[1.1.1]: https://github.com/Esolang-NET/Piet/tree/v1.1.1
[1.1.0]: https://github.com/Esolang-NET/Piet/tree/v1.1.0
[1.0.0]: https://github.com/Esolang-NET/Piet/tree/v1.0.0
[0.1.0-preview-1]: https://github.com/Esolang-NET/Piet/tree/v0.1.0-preview-1
