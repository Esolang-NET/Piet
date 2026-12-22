using Basic.Reference.Assemblies;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using System.Collections.Immutable;
using System.Reflection;
using System.Text;
using TUnit.Assertions.Exceptions;

namespace Esolang.Piet.Generator.Tests;

public class MethodGeneratorTests
{
    // Minimal 1×1 RGB PNG with LightRed (0xFF,0xC0,0xC0). CRC fields are zeroed (not validated by decoder).
    static readonly byte[] MinimalLightRedPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, // PNG signature
        0x00, 0x00, 0x00, 0x0D,                          // IHDR length=13
        0x49, 0x48, 0x44, 0x52,                          // IHDR
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,  // width=1, height=1
        0x08, 0x02, 0x00, 0x00, 0x00,                    // 8-bit RGB
        0x00, 0x00, 0x00, 0x00,                          // CRC (placeholder)
        0x00, 0x00, 0x00, 0x0F,                          // IDAT length=15
        0x49, 0x44, 0x41, 0x54,                          // IDAT
        0x78, 0x01,                                      // zlib header
        0x01, 0x04, 0x00, 0xFB, 0xFF,                    // deflate stored block
        0x00, 0xFF, 0xC0, 0xC0,                          // filter=None, R=0xFF,G=0xC0,B=0xC0
        0x05, 0x41, 0x02, 0x80,                          // Adler-32
        0x00, 0x00, 0x00, 0x00,                          // CRC (placeholder)
        0x00, 0x00, 0x00, 0x00,                          // IEND length=0
        0x49, 0x45, 0x4E, 0x44,                          // IEND
        0x00, 0x00, 0x00, 0x00,                          // CRC (placeholder)
    ];

    // 2×1 RGB PNG: LightRed(0xFF,0xC0,0xC0) → Magenta(0xFF,0x00,0xFF).

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_RuntimeInternalMembers_AreEditorBrowsableNever(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial void RunSync();

                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial System.Threading.Tasks.Task<string> RunAsync();

                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial System.Collections.Generic.IEnumerable<byte> RunEnumerable();

                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial System.Collections.Generic.IAsyncEnumerable<byte> RunAsyncEnumerable(System.Threading.CancellationToken ct = default);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            var runtimeSource = runResult.Results
                .SelectMany(static r => r.GeneratedSources)
                .Single(static s => s.HintName == MethodGenerator.GeneratePietRuntimeFileName)
                .SourceText
                .ToString();

            const string marker = "[EditorBrowsable(EditorBrowsableState.Never)]";
            var occurrenceCount = 0;
            var currentIndex = 0;
            while ((currentIndex = runtimeSource.IndexOf(marker, currentIndex, StringComparison.Ordinal)) >= 0)
            {
                occurrenceCount++;
                currentIndex += marker.Length;
            }

            await Assert
                .That(occurrenceCount)
                .IsEqualTo(5)
                .Because("Expected EditorBrowsable(Never) on runtime class and each internal runtime entrypoint method.");
        }
        catch (Exception e) when (e is AssertionException or InvalidOperationException)
        {
            LogDiagnostics(diagnostics);
            throw;
        }
    }
    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_GeneratedDeclarations_CarryGeneratedCodeAttribute(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial void RunSync();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        try
        {
            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            // The version must track the generator assembly's
            // informational version, not a hardcoded copy.
            var version = typeof(MethodGenerator).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
                .InformationalVersion.Split('+')[0];
            var marker = $"[global::System.CodeDom.Compiler.GeneratedCode(\"{MethodGenerator.GeneratorToolName}\", \"{version}\")]";

            var generatedSources = driver.GetRunResult().Results
                .SelectMany(static r => r.GeneratedSources)
                .Select(static s => s.SourceText.ToString())
                .ToArray();

            // Generated method, Piet runtime, LanguageType enum, and
            // the two attribute classes all carry the attribute, so
            // coverage tools can include or exclude generated code
            // per declaration.
            var occurrenceCount = generatedSources.Sum(
                text => text.Split([marker], StringSplitOptions.None).Length - 1);
            await Assert.That(version).IsNotEmpty();
            await Assert.That(occurrenceCount).IsGreaterThanOrEqualTo(5);
            await Assert.That(generatedSources.Any(
                static text => text.Contains("class GeneratePietMethodAttribute"))).IsTrue();
        }
        catch (Exception e) when (e is AssertionException or InvalidOperationException)
        {
            LogDiagnostics(diagnostics);
            throw;
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_DefiningDeclarationAlreadyHasGeneratedCode_DoesNotDuplicate(CancellationToken CancellationToken)
    {
        // GeneratedCodeAttribute is not AllowMultiple and partial
        // declaration attributes merge, so emitting a second one on
        // the generated implementation would be CS0579.
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [System.CodeDom.Compiler.GeneratedCode("OtherTool", "1.0")]
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial void RunSync();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        try
        {
            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            var generatedSource = driver.GetRunResult().Results
                .SelectMany(static r => r.GeneratedSources)
                .Single(static s => s.HintName == MethodGenerator.GeneratePietRuntimeFileName)
                .SourceText
                .ToString();
            // Exactly one occurrence: the Piet runtime type. The
            // generated method must not add a second attribute next
            // to the consumer's own.
            var marker = $"GeneratedCode(\"{MethodGenerator.GeneratorToolName}\", \"";
            var occurrenceCount = generatedSource.Split([marker], StringSplitOptions.None).Length - 1;
            await Assert.That(occurrenceCount).IsEqualTo(1);
        }
        catch (Exception e) when (e is AssertionException or InvalidOperationException)
        {
            LogDiagnostics(diagnostics);
            throw;
        }
    }

    // Transition produces hDiff=5,lDiff=1 → cmd 16 (out number). Used to test PT0007.
    static readonly byte[] TwoPixelOutputPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, // PNG signature
        0x00, 0x00, 0x00, 0x0D,                          // IHDR length=13
        0x49, 0x48, 0x44, 0x52,                          // IHDR
        0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x01,  // width=2, height=1
        0x08, 0x02, 0x00, 0x00, 0x00,                    // 8-bit RGB
        0x00, 0x00, 0x00, 0x00,                          // CRC (placeholder)
        0x00, 0x00, 0x00, 0x12,                          // IDAT length=18
        0x49, 0x44, 0x41, 0x54,                          // IDAT
        0x78, 0x01,                                      // zlib header
        0x01, 0x07, 0x00, 0xF8, 0xFF,                    // deflate stored block (LEN=7)
        0x00, 0xFF, 0xC0, 0xC0, 0xFF, 0x00, 0xFF,        // filter=None, LightRed, Magenta
        0x00, 0x00, 0x00, 0x00,                          // Adler-32 (not validated)
        0x00, 0x00, 0x00, 0x00,                          // CRC (placeholder)
        0x00, 0x00, 0x00, 0x00,                          // IEND length=0
        0x49, 0x45, 0x4E, 0x44,                          // IEND
        0x00, 0x00, 0x00, 0x00,                          // CRC (placeholder)
    ];

    // 2×1 RGB PNG: LightRed(0xFF,0xC0,0xC0) → DarkBlue(0x00,0x00,0xC0).
    // Transition produces hDiff=4,lDiff=2 → cmd 14 (in number). Used to test PT0008.
    static readonly byte[] TwoPixelInputPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, // PNG signature
        0x00, 0x00, 0x00, 0x0D,                          // IHDR length=13
        0x49, 0x48, 0x44, 0x52,                          // IHDR
        0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x01,  // width=2, height=1
        0x08, 0x02, 0x00, 0x00, 0x00,                    // 8-bit RGB
        0x00, 0x00, 0x00, 0x00,                          // CRC (placeholder)
        0x00, 0x00, 0x00, 0x12,                          // IDAT length=18
        0x49, 0x44, 0x41, 0x54,                          // IDAT
        0x78, 0x01,                                      // zlib header
        0x01, 0x07, 0x00, 0xF8, 0xFF,                    // deflate stored block (LEN=7)
        0x00, 0xFF, 0xC0, 0xC0, 0x00, 0x00, 0xC0,        // filter=None, LightRed, DarkBlue
        0x00, 0x00, 0x00, 0x00,                          // Adler-32 (not validated)
        0x00, 0x00, 0x00, 0x00,                          // CRC (placeholder)
        0x00, 0x00, 0x00, 0x00,                          // IEND length=0
        0x49, 0x45, 0x4E, 0x44,                          // IEND
        0x00, 0x00, 0x00, 0x00,                          // CRC (placeholder)
    ];

    static readonly byte[] MinimalLightRed2x2Png = BuildStoredRgbPng(2, 2, [
        0x00, 0xFF,0xC0,0xC0, 0xFF,0xC0,0xC0,
        0x00, 0xFF,0xC0,0xC0, 0xFF,0xC0,0xC0
    ]);

    static string MakeTransformedText(string logicalPath, byte[] pngBytes, string language = "Piet") =>
        $"// PIET_IMAGE_PATH={logicalPath}\n// PIET_CODEL_SIZE=1\n// PIET_LANGUAGE={language}\n{Convert.ToBase64String(pngBytes)}";

    static byte[] BuildStoredRgbPng(int width, int height, byte[] rawScanlineBytes)
    {
        static void WriteInt32BE(List<byte> list, int value)
        {
            list.Add((byte)((value >> 24) & 0xFF));
            list.Add((byte)((value >> 16) & 0xFF));
            list.Add((byte)((value >> 8) & 0xFF));
            list.Add((byte)(value & 0xFF));
        }

        var png = new List<byte>();
        png.AddRange([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        WriteInt32BE(png, 13);
        png.AddRange([0x49, 0x48, 0x44, 0x52]);
        WriteInt32BE(png, width);
        WriteInt32BE(png, height);
        png.AddRange([0x08, 0x02, 0x00, 0x00, 0x00]);
        png.AddRange([0x00, 0x00, 0x00, 0x00]);

        var idatPayload = new List<byte>
        {
            0x78, 0x01,
            0x01,
            (byte)(rawScanlineBytes.Length & 0xFF),
            (byte)((rawScanlineBytes.Length >> 8) & 0xFF),
            (byte)(~rawScanlineBytes.Length & 0xFF),
            (byte)((~rawScanlineBytes.Length >> 8) & 0xFF),
        };
        idatPayload.AddRange(rawScanlineBytes);
        idatPayload.AddRange([0x00, 0x00, 0x00, 0x00]);

        WriteInt32BE(png, idatPayload.Count);
        png.AddRange([0x49, 0x44, 0x41, 0x54]);
        png.AddRange(idatPayload);
        png.AddRange([0x00, 0x00, 0x00, 0x00]);

        WriteInt32BE(png, 0);
        png.AddRange([0x49, 0x45, 0x4E, 0x44]);
        png.AddRange([0x00, 0x00, 0x00, 0x00]);

        return [.. png];
    }
    void LogWriteLine(string message) => TestContext.OutputWriter.WriteLine(message);

    void LogDiagnostics(ImmutableArray<Diagnostic>? diagnostics)
    {
        if (diagnostics is not { Length: > 0 }) return;
        LogWriteLine(string.Join("\n", Enumerable.Select((IEnumerable<Diagnostic>)diagnostics, static d => d.ToString())));
    }

    void LogDiagnostics(Compilation? compilation, CancellationToken CancellationToken) => LogDiagnostics(compilation?.GetDiagnostics(CancellationToken));

    void LogDiagnostics(ImmutableArray<Diagnostic>? diagnostics, Compilation? compilation, CancellationToken CancellationToken)
    {
        LogDiagnostics(diagnostics);
        LogDiagnostics(compilation, CancellationToken);
        LogSyntaxTrees(compilation, CancellationToken);
    }

    void LogSyntaxTrees(Compilation? compilation, CancellationToken CancellationToken)
    {
        if (compilation is null) return;
        LogWriteLine(string.Join("\n",
            compilation.SyntaxTrees
                .Select(tree => $"// {tree.FilePath}\n{tree.GetText(CancellationToken)}")
            )
        );
    }

    readonly Compilation baseCompilation = default!;

    readonly TestContext TestContext;
    public MethodGeneratorTests()
    {
        this.TestContext = TestContext.Current!;
        IEnumerable<PortableExecutableReference> references =
#if NET11_0_OR_GREATER
            Net110.References.All;
#elif NET10_0_OR_GREATER
            Net100.References.All;
#elif NET472_OR_GREATER
            Net472.References.All;
#else
            throw new InvalidOperationException("Unsupported target framework for generator tests.");
#endif

        var referenceList = references.ToList();
        {
            var hasPipelinesReference = referenceList.Any(static r =>
                string.Equals(Path.GetFileNameWithoutExtension(r.FilePath), "System.IO.Pipelines", StringComparison.OrdinalIgnoreCase));
            if (!hasPipelinesReference)
            {
                var pipelinesAssemblyLocation = typeof(System.IO.Pipelines.PipeReader).Assembly.Location;
                if (!string.IsNullOrWhiteSpace(pipelinesAssemblyLocation))
                {
                    referenceList.Add(MetadataReference.CreateFromFile(pipelinesAssemblyLocation));
                }
            }
        }
        {
            var assemblyLocation = typeof(Microsoft.Extensions.Logging.ILogger).Assembly.Location;
            if (!string.IsNullOrWhiteSpace(assemblyLocation))
            {
                referenceList.Add(MetadataReference.CreateFromFile(assemblyLocation));
            }
        }
#if !NET
        {
            var pipelinesAssemblyLocation = typeof(Memory<>).Assembly.Location;
            if (!string.IsNullOrWhiteSpace(pipelinesAssemblyLocation))
            {
                referenceList.Add(MetadataReference.CreateFromFile(pipelinesAssemblyLocation));
            }
        }
        {
            var asm = typeof(ValueTask).Assembly.Location;
            referenceList.Add(MetadataReference.CreateFromFile(asm));
        }
        {
            var asm = typeof(IAsyncEnumerable<>).Assembly.Location;
            referenceList.Add(MetadataReference.CreateFromFile(asm));
        }
#endif


        baseCompilation = CSharpCompilation.Create(
            "generator-tests",
            references: referenceList,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                allowUnsafe: true,
                specificDiagnosticOptions: [
                    new KeyValuePair<string, ReportDiagnostic>("CS1701", ReportDiagnostic.Suppress)
                ]
            )
        );
    }

    [Test]
    public async Task Generator_Initialization_Succeeds()
    {
        var generator = new MethodGenerator();
        await Assert.That(generator).IsNotNull();
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithValidAttribute_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(runResult.GeneratedTrees)
                .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("public partial void Run()"))
                .Because("Expected generated method implementation was not found.");
        }
        catch (Exception e) when (e is AssertionException or InvalidOperationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }

    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithInvalidImagePath_ReportsDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(source, out _, out _, CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0001")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithMissingImageFile_ReportsDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("missing.png")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(source, out _, out _, CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0005")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithDuplicateImagePathMapping_ReportsWarningDiagnostic(CancellationToken CancellationToken)
    {
        // Two PietImage items whose transformed texts both claim the
        // logical path used by the attribute: resolution used to pick
        // the first silently instead of reporting PT0009.
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial void Run();
            }
            """;

        var transformed = MakeTransformedText("program.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            [
                new TestAdditionalText("obj/a/program.png.piet.txt", transformed),
                new TestAdditionalText("obj/b/program.png.piet.txt", transformed),
            ],
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();
        var duplicates = generatorDiagnostics.Where(static x => x.Id == "PT0009").ToArray();

        await Assert.That(duplicates.Length)
            .IsEqualTo(1)
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
        await Assert.That(duplicates[0].Severity).IsEqualTo(DiagnosticSeverity.Warning);

        // The message names the image path from the attribute and
        // lists every AdditionalFiles path mapped to it, so the
        // conflicting entries can be found from the diagnostic alone.
        var message = duplicates[0].GetMessage();
        await Assert.That(message).Contains("'program.png'");
        await Assert.That(message).Contains("obj/a/program.png.piet.txt");
        await Assert.That(message).Contains("obj/b/program.png.piet.txt");

        // PT0009 is a warning: generation continues with the first
        // matching entry, as it did before the diagnostic existed.
        await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);
        var generatedText = string.Join("\n", runResult.GeneratedTrees
            .Select(tree => tree.GetText(CancellationToken).ToString()));
        await Assert.That(generatedText).Contains("partial void Run()");
        await Assert.That(generatedText).Contains("obj/a/program.png.piet.txt");
        await Assert.That(generatedText).DoesNotContain("obj/b/program.png.piet.txt");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithDuplicateAdditionalFilePaths_ReportsWarningDiagnostic(CancellationToken CancellationToken)
    {
        // The same ambiguity through the physical AdditionalFiles
        // paths alone: both entries end with the attribute's image
        // path, while their transformed logical paths do not match
        // it at all, so only the physical-path matching can produce
        // the duplicate.
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            [
                new TestAdditionalText("samples/program.png",
                    MakeTransformedText("samples/a.png", MinimalLightRedPng)),
                new TestAdditionalText("other/program.png",
                    MakeTransformedText("other/b.png", MinimalLightRedPng)),
            ],
            CancellationToken: CancellationToken);
        var generatorDiagnostics = driver.GetRunResult().Results
            .SelectMany(static r => r.Diagnostics).ToImmutableArray();
        var duplicates = generatorDiagnostics.Where(static x => x.Id == "PT0009").ToArray();

        await Assert.That(duplicates.Length)
            .IsEqualTo(1)
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
        await Assert.That(duplicates[0].Severity).IsEqualTo(DiagnosticSeverity.Warning);
        var message = duplicates[0].GetMessage();
        await Assert.That(message).Contains("'program.png'");
        await Assert.That(message).Contains("samples/program.png");
        await Assert.That(message).Contains("other/program.png");

        // Generation continues with the first matching entry.
        await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);
        var generatedText = string.Join("\n", driver.GetRunResult().GeneratedTrees
            .Select(tree => tree.GetText(CancellationToken).ToString()));
        await Assert.That(generatedText).Contains("samples/program.png");
        await Assert.That(generatedText).DoesNotContain("other/program.png");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithSingleEntryMatchingByPathAndLogicalPath_GeneratesMethod(CancellationToken CancellationToken)
    {
        // One entry matching through both its physical path and its
        // transformed logical path is a single mapping, not a
        // duplicate; an unrelated second entry does not change that.
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            [
                new TestAdditionalText("obj/program.png",
                    MakeTransformedText("program.png", MinimalLightRedPng)),
                new TestAdditionalText("obj/other.png.piet.txt",
                    MakeTransformedText("other.png", MinimalLightRedPng)),
            ],
            CancellationToken: CancellationToken);
        var generatorDiagnostics = driver.GetRunResult().Results
            .SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .DoesNotContain(static x => x.Id == "PT0009")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
        await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithThreeEntriesMatchingByPathAndLogicalPath_ListsAllPaths(CancellationToken CancellationToken)
    {
        // Cross matching: one entry matches by its physical path,
        // one by its transformed logical path, and one by both.
        // All three are listed in the single PT0009 message.
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            [
                new TestAdditionalText("samples/program.png",
                    MakeTransformedText("samples/a.png", MinimalLightRedPng)),
                new TestAdditionalText("obj/b/program.png.piet.txt",
                    MakeTransformedText("program.png", MinimalLightRedPng)),
                new TestAdditionalText("other/program.png",
                    MakeTransformedText("program.png", MinimalLightRedPng)),
            ],
            CancellationToken: CancellationToken);
        var generatorDiagnostics = driver.GetRunResult().Results
            .SelectMany(static r => r.Diagnostics).ToImmutableArray();
        var duplicates = generatorDiagnostics.Where(static x => x.Id == "PT0009").ToArray();

        await Assert.That(duplicates.Length)
            .IsEqualTo(1)
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
        await Assert.That(duplicates[0].Severity).IsEqualTo(DiagnosticSeverity.Warning);
        var message = duplicates[0].GetMessage();
        await Assert.That(message).Contains("'program.png'");
        await Assert.That(message).Contains("samples/program.png");
        await Assert.That(message).Contains("obj/b/program.png.piet.txt");
        await Assert.That(message).Contains("other/program.png");
        await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithInvalidImageFormat_ReportsDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("invalid.png")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("invalid.png", null),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0006")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithTransformedImageText_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial void Run();
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(runResult.GeneratedTrees)
                .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("public partial void Run()"))
                .Because("Expected generated method implementation was not found.");

            await Assert.That(outputCompilation.GetDiagnostics(CancellationToken))
                .DoesNotContain(static x => x.Severity == DiagnosticSeverity.Error)
                .Because("Compilation contains errors after running generator.\n"
                + string.Join("\n", outputCompilation.GetDiagnostics(CancellationToken).Select(static x => x.ToString())));
        }
        catch (Exception e) when (e is AssertionException or InvalidOperationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithStringReturn_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial string Run();
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(runResult.GeneratedTrees)
                .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("return"))
                .Because("Expected generated string return path was not found.");

            await Assert.That(outputCompilation.GetDiagnostics(CancellationToken))
                .DoesNotContain(static x => x.Severity == DiagnosticSeverity.Error)
                .Because("Compilation contains errors after running generator.\n"
                + string.Join("\n", outputCompilation.GetDiagnostics(CancellationToken).Select(static x => x.ToString())));
        }
        catch (Exception e) when (e is AssertionException or InvalidOperationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithTextReaderAndTextWriterParameters_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial void Run(System.IO.TextReader input, System.IO.TextWriter output);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(runResult.GeneratedTrees)
                .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("public partial void Run(global::System.IO.TextReader input, global::System.IO.TextWriter output)"))
                .Because("Expected generated method implementation with TextReader/TextWriter parameters was not found.");

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id is "PT0007" or "PT0008")
                .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));

            await Assert.That(outputCompilation.GetDiagnostics(CancellationToken))
                .DoesNotContain(static x => x.Severity == DiagnosticSeverity.Error)
                .Because("Compilation contains errors after running generator.\n"
                + string.Join("\n", outputCompilation.GetDiagnostics(CancellationToken).Select(static x => x.ToString())));
        }
        catch (Exception e) when (e is AssertionException or InvalidOperationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithUnsupportedParameter_ReportsDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial void Run(int value);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0003")
            .Because(string.Join("\n", string.Join("\n", generatorDiagnostics.Select(static x => x.ToString()))));
    }

    [Test]
    public async Task Generator_WithMultipleInputKinds_ReportsDuplicateParameterDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input.png")]
                public partial void Run(string input, System.IO.TextReader reader);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/input.png.piet.txt",
                MakeTransformedText("input.png", TwoPixelInputPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0003")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    public async Task Generator_WithReturnTypeAndOutputParameter_ReportsReturnOutputConflictDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial string Run(System.IO.TextWriter output);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0011")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    public async Task Generator_WithTaskReturnAndTextWriterParameter_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Threading.Tasks.Task Run(System.IO.TextWriter output);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);


            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id == "PT0011")
                .Because("PT0011 should not be reported for Task return + TextWriter parameter.");
        }
        catch (Exception e) when (e is AssertionException or InvalidOperationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithTaskReturnAndPipeWriterParameter_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Threading.Tasks.Task Run(System.IO.Pipelines.PipeWriter output);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id == "PT0011")
                .Because("PT0011 should not be reported for Task return + PipeWriter parameter.");
        }
        catch (Exception e) when (e is AssertionException or InvalidOperationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }

    }

    [Test]
    public async Task Generator_WithValueTaskReturnAndTextWriterParameter_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Threading.Tasks.ValueTask Run(System.IO.TextWriter output);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id == "PT0011")
                .Because("PT0011 should not be reported for ValueTask return + TextWriter parameter.");
        }
        catch (Exception e) when (e is AssertionException or InvalidOperationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithValueTaskReturnAndPipeWriterParameter_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Threading.Tasks.ValueTask Run(System.IO.Pipelines.PipeWriter output);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id == "PT0011")
                .Because("PT0011 should not be reported for ValueTask return + PipeWriter parameter.");
        }
        catch (Exception e) when (e is AssertionException or InvalidOperationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithInvalidTransformedImageText_ReportsDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial void Run();
            }
            """;

        var transformed = "// PIET_IMAGE_PATH=samples/hello-world.png\ninvalid-base64";
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0006")
            .Because("PT0006 should be reported for invalid transformed image text.");
    }

    [Test]
    public async Task Generator_WithOutputImage_AndNoOutputMechanism_ReportsDiagnostic(CancellationToken CancellationToken)
    {
        // void method with no output parameter/return value → should report PT0007
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("output.png")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/output.png.piet.txt",
                MakeTransformedText("output.png", TwoPixelOutputPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0007")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    public async Task Generator_WithOutputImage_AndStringReturn_DoesNotReportMissingOutputDiagnostic(CancellationToken CancellationToken)
    {
        // string return → explicit output mechanism → no PT0007
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("output.png")]
                public partial string Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/output.png.piet.txt",
                MakeTransformedText("output.png", TwoPixelOutputPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .DoesNotContain(static x => x.Id == "PT0007")
            .Because("PT0007 should not be reported when the method has a string return type.");
    }

    [Test]
    public async Task Generator_WithInputImage_AndNoInputMechanism_ReportsDiagnostic(CancellationToken CancellationToken)
    {
        // void method with no input parameter → should report PT0008
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input.png")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/input.png.piet.txt",
                MakeTransformedText("input.png", TwoPixelInputPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0008")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    public async Task Generator_WithInputImage_AndPipeReaderParameter_DoesNotReportMissingInputDiagnostic(CancellationToken CancellationToken)
    {
        // PipeReader parameter → explicit input mechanism → no PT0008
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input.png")]
                public partial void Run(System.IO.Pipelines.PipeReader input);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/input.png.piet.txt",
                MakeTransformedText("input.png", TwoPixelInputPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .DoesNotContain(static x => x.Id == "PT0008")
            .Because("PT0008 should not be reported when the method has a PipeReader parameter.");
    }

    [Test]
    public async Task Generator_WithInputImage_AndTextReaderParameter_DoesNotReportMissingInputDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input.png")]
                public partial void Run(System.IO.TextReader input);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/input.png.piet.txt",
                MakeTransformedText("input.png", TwoPixelInputPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .DoesNotContain(static x => x.Id == "PT0008")
            .Because("PT0008 should not be reported when the method has a TextReader parameter.");
    }

    [Test]
    public async Task Generator_WithInputImage_AndStringParameter_DoesNotReportMissingInputDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input.png")]
                public partial void Run(string input);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/input.png.piet.txt",
                MakeTransformedText("input.png", TwoPixelInputPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .DoesNotContain(static x => x.Id == "PT0008")
            .Because("PT0008 should not be reported when the method has a string parameter.");
    }

    [Test]
    public async Task Generator_WithStringInputParameter_GeneratesStringReaderInputAdapter(CancellationToken CancellationToken)
    {
        const string source = """
            #nullable enable
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input.png")]
                public partial System.Threading.Tasks.Task<string> Run(string input);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/input.png.piet.txt",
                MakeTransformedText("input.png", TwoPixelInputPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            var generatedText = runResult.GeneratedTrees
                .Select(tree => tree.GetText(CancellationToken).ToString())
                .FirstOrDefault(static t => t.Contains("partial class Sample")) ?? string.Empty;
            await Assert.That(generatedText)
                .Contains("new global::System.IO.StringReader(input)")
                .Because("Expected StringReader adapter was not found in generated code.");
            await Assert.That(generatedText)
                .Contains("global::System.Threading.Tasks.ValueTask<int?> __pietReadNumberAsync")
                .Because("Expected async input delegate for string input was not found.");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }

    }

    [Test]
    public async Task Generator_WithNullableOptionalStringInputParameter_GeneratesNullableStringReaderInputAdapter(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input.png")]
                public partial System.Threading.Tasks.Task<string> Run(string? input = null);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/input.png.piet.txt",
                MakeTransformedText("input.png", TwoPixelInputPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id == "PT0008")
                .Because("PT0008 should not be reported when the method has a nullable string parameter.");

            var generatedText = runResult.GeneratedTrees
                .Select(tree => tree.GetText(CancellationToken).ToString())
                .FirstOrDefault(static t => t.Contains("partial class Sample")) ?? string.Empty;
            await Assert.That(generatedText)
                .Contains("Run(string? input)")
                .Because("Expected generated method signature to preserve nullable string input.");
            await Assert.That(generatedText)
                .Contains("new global::System.IO.StringReader(input ?? string.Empty)")
                .Because("Expected nullable string input to be treated as empty input when null.");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithNullableDisabledStringInputParameter_GeneratesStringReaderFallback(CancellationToken CancellationToken)
    {
        const string source = """
            #nullable disable
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input.png")]
                public partial System.Threading.Tasks.Task<string> Run(string input);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/input.png.piet.txt",
                MakeTransformedText("input.png", TwoPixelInputPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id is "PT0008" or "PT0003")
                .Because("String input should be accepted even when nullable annotations are disabled.");

            var generatedText = runResult.GeneratedTrees
                .Select(tree => tree.GetText(CancellationToken).ToString())
                .FirstOrDefault(static t => t.Contains("partial class Sample")) ?? string.Empty;
            await Assert.That(generatedText)
                .Contains("Run(string input)")
                .Because("Expected generated method signature to preserve the original oblivious string input.");
            await Assert.That(generatedText)
                .Contains("new global::System.IO.StringReader(input ?? string.Empty)")
                .Because("Expected nullable-disabled string input to be treated like unknown nullability and guarded.");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithNullableReaderWriterParameters_NoNullabilityWarnings_NullTreatedAsNullSink(CancellationToken CancellationToken)
    {
        // Nullable reader/writer parameters are accepted; a null
        // argument must behave as TextReader.Null / TextWriter.Null
        // (input reads as EOF, output is discarded) instead of
        // warning CS8602/CS8604 in the generated code or throwing
        // at runtime. The program reads a number and a character,
        // adds them, and outputs the sum as a byte: with input
        // "10\nA" that is 10 + 65 = 75 = 'K', and with EOF input
        // nothing is pushed, so nothing is output.
        const string source = """
            #nullable enable
            using System.Collections.Generic;
            using System.IO;
            using System.IO.Pipelines;
            using System.Threading.Tasks;
            namespace Demo;

            public static partial class Sample
            {
                const string Program = "data:text/ascii-piet;base64,dGFjYWJ2RiAgICBmZkY=";

                [Esolang.Piet.GeneratePietMethod(Program)]
                public static partial void RunText(TextReader? input, TextWriter? output);

                [Esolang.Piet.GeneratePietMethod(Program)]
                public static partial int RunPipe(PipeReader? input, PipeWriter? output);

                [Esolang.Piet.GeneratePietMethod(Program)]
                public static partial Task RunTaskText(TextReader? input, TextWriter? output);

                [Esolang.Piet.GeneratePietMethod(Program)]
                public static partial ValueTask<int> RunValueTaskPipe(PipeReader? input, PipeWriter? output);

                [Esolang.Piet.GeneratePietMethod(Program)]
                public static partial Task<int> RunTaskIntText(TextReader? input, TextWriter? output);

                [Esolang.Piet.GeneratePietMethod(Program)]
                public static partial ValueTask RunValueTaskPipeVoid(PipeReader? input, PipeWriter? output);

                [Esolang.Piet.GeneratePietMethod(Program)]
                public static partial string RunStringPipe(PipeReader? input);

                [Esolang.Piet.GeneratePietMethod(Program)]
                public static partial Task<string> RunTaskStringText(TextReader? input);

                [Esolang.Piet.GeneratePietMethod(Program)]
                public static partial IEnumerable<byte> RunEnumerableText(TextReader? input);

                [Esolang.Piet.GeneratePietMethod(Program)]
                public static partial IEnumerable<byte> RunEnumerablePipe(PipeReader? input);

                [Esolang.Piet.GeneratePietMethod(Program)]
                public static partial IAsyncEnumerable<byte> RunAsyncEnumerableText(TextReader? input);

                [Esolang.Piet.GeneratePietMethod(Program)]
                public static partial IAsyncEnumerable<byte> RunAsyncEnumerablePipe(PipeReader? input);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            CancellationToken: CancellationToken);
        try
        {
            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            var options = (CSharpCompilationOptions)outputCompilation.Options;
            var strict = outputCompilation.WithOptions(options.WithSpecificDiagnosticOptions(
                options.SpecificDiagnosticOptions
                    .SetItem("CS8602", ReportDiagnostic.Error)
                    .SetItem("CS8604", ReportDiagnostic.Error)));

            var nullabilityErrors = strict
                .GetDiagnostics(CancellationToken)
                .Where(static d => d.Severity == DiagnosticSeverity.Error)
                .Where(static d => d.Id is "CS8602" or "CS8604")
                .ToArray();

            if (nullabilityErrors.Length > 0)
            {
                foreach (var d in nullabilityErrors)
                    LogWriteLine(d.ToString());
            }

            await Assert.That(nullabilityErrors).IsEmpty()
                .Because("generated code must not warn CS8602/CS8604 for nullable reader/writer parameters.");

            var nullabilityWarnings = outputCompilation
                .GetDiagnostics(CancellationToken)
                .Where(static d => d.Id.StartsWith("CS86", StringComparison.Ordinal))
                .ToArray();
            await Assert.That(nullabilityWarnings).IsEmpty()
                .Because("generated code must not produce any CS86xx nullability warning for nullable reader/writer parameters.");

            var asm = await Emit(outputCompilation, CancellationToken);
            var t = asm.GetType("Demo.Sample")!;

            async Task<string> ReadPipeOutputAsync(System.IO.Pipelines.Pipe pipe)
            {
                await pipe.Writer.CompleteAsync();
                using var stream = pipe.Reader.AsStream();
                using var memory = new MemoryStream();
                await stream.CopyToAsync(memory, 81920, CancellationToken);
                return Encoding.UTF8.GetString(memory.ToArray());
            }

            async Task<byte[]> CollectAsync(IAsyncEnumerable<byte> asyncSource)
            {
                var bytes = new List<byte>();
                var enumerator = asyncSource.GetAsyncEnumerator(CancellationToken);
                try
                {
                    while (await enumerator.MoveNextAsync())
                        bytes.Add(enumerator.Current);
                }
                finally
                {
                    await enumerator.DisposeAsync();
                }
                return [.. bytes];
            }

            // Null arguments: input reads as EOF (no output) and
            // output is discarded; return values are unaffected.
            t.GetMethod("RunText")!.Invoke(null, [null, null]);
            await Assert.That((int)t.GetMethod("RunPipe")!.Invoke(null, [null, null])!).IsEqualTo(0);
            await (Task)t.GetMethod("RunTaskText")!.Invoke(null, [null, null])!;
            await Assert.That(await (ValueTask<int>)t.GetMethod("RunValueTaskPipe")!.Invoke(null, [null, null])!).IsEqualTo(0);
            await Assert.That(await (Task<int>)t.GetMethod("RunTaskIntText")!.Invoke(null, [null, null])!).IsEqualTo(0);
            await (ValueTask)t.GetMethod("RunValueTaskPipeVoid")!.Invoke(null, [null, null])!;
            await Assert.That((string)t.GetMethod("RunStringPipe")!.Invoke(null, [null])!).IsEqualTo(string.Empty);
            await Assert.That(await (Task<string>)t.GetMethod("RunTaskStringText")!.Invoke(null, [null])!).IsEqualTo(string.Empty);
            await Assert.That(((IEnumerable<byte>)t.GetMethod("RunEnumerableText")!.Invoke(null, [null])!).ToArray()).IsEmpty();
            await Assert.That(((IEnumerable<byte>)t.GetMethod("RunEnumerablePipe")!.Invoke(null, [null])!).ToArray()).IsEmpty();
            await Assert.That(await CollectAsync((IAsyncEnumerable<byte>)t.GetMethod("RunAsyncEnumerableText")!.Invoke(null, [null])!)).IsEmpty();
            await Assert.That(await CollectAsync((IAsyncEnumerable<byte>)t.GetMethod("RunAsyncEnumerablePipe")!.Invoke(null, [null])!)).IsEmpty();

            // Non-null arguments still work through the same
            // generated code.
            using var writer = new StringWriter();
            t.GetMethod("RunText")!.Invoke(null, [new StringReader("10\nA"), writer]);
            await Assert.That(writer.ToString()).IsEqualTo("K");

            var inputPipe = new System.IO.Pipelines.Pipe();
            await inputPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10\nA"), CancellationToken);
            await inputPipe.Writer.CompleteAsync();
            var outputPipe = new System.IO.Pipelines.Pipe();
            await Assert.That((int)t.GetMethod("RunPipe")!.Invoke(null, [inputPipe.Reader, outputPipe.Writer])!).IsEqualTo(0);
            await Assert.That(await ReadPipeOutputAsync(outputPipe)).IsEqualTo("K");

            await Assert.That(Encoding.UTF8.GetString([.. (IEnumerable<byte>)t.GetMethod("RunEnumerableText")!.Invoke(null, [new StringReader("10\nA")])!]))
                .IsEqualTo("K");

            var asyncInputPipe = new System.IO.Pipelines.Pipe();
            await asyncInputPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10\nA"), CancellationToken);
            await asyncInputPipe.Writer.CompleteAsync();
            await Assert.That(Encoding.UTF8.GetString(await CollectAsync((IAsyncEnumerable<byte>)t.GetMethod("RunAsyncEnumerablePipe")!.Invoke(null, [asyncInputPipe.Reader])!)))
                .IsEqualTo("K");

            // Null output with non-null input: the output command
            // actually executes and the byte is discarded. (With
            // null input above, nothing is ever output, so the
            // write path itself would go untested.)
            t.GetMethod("RunText")!.Invoke(null, [new StringReader("10\nA"), null]);

            var discardInputPipe = new System.IO.Pipelines.Pipe();
            await discardInputPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10\nA"), CancellationToken);
            await discardInputPipe.Writer.CompleteAsync();
            await Assert.That((int)t.GetMethod("RunPipe")!.Invoke(null, [discardInputPipe.Reader, null])!).IsEqualTo(0);

            await (Task)t.GetMethod("RunTaskText")!.Invoke(null, [new StringReader("10\nA"), null])!;

            var discardAsyncInputPipe = new System.IO.Pipelines.Pipe();
            await discardAsyncInputPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10\nA"), CancellationToken);
            await discardAsyncInputPipe.Writer.CompleteAsync();
            await Assert.That(await (ValueTask<int>)t.GetMethod("RunValueTaskPipe")!.Invoke(null, [discardAsyncInputPipe.Reader, null])!).IsEqualTo(0);

            // Non-null async text and sync pipe/string paths.
            using var asyncWriter = new StringWriter();
            await (Task)t.GetMethod("RunTaskText")!.Invoke(null, [new StringReader("10\nA"), asyncWriter])!;
            await Assert.That(asyncWriter.ToString()).IsEqualTo("K");

            var stringInputPipe = new System.IO.Pipelines.Pipe();
            await stringInputPipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("10\nA"), CancellationToken);
            await stringInputPipe.Writer.CompleteAsync();
            await Assert.That((string)t.GetMethod("RunStringPipe")!.Invoke(null, [stringInputPipe.Reader])!).IsEqualTo("K");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithTextReaderInputAndTaskReturn_GeneratesAsyncTextReaderPath(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input.png")]
                public partial System.Threading.Tasks.Task<string> Run(System.IO.TextReader input);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/input.png.piet.txt",
                MakeTransformedText("input.png", TwoPixelInputPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            var generatedText = runResult.GeneratedTrees
                .Select(tree => tree.GetText(CancellationToken).ToString())
                .FirstOrDefault(static t => t.Contains("partial class Sample")) ?? string.Empty;

            await Assert.That(generatedText)
                .Contains("ReadLineAsync(__ct)")
                .Because("Expected TextReader.ReadLineAsync path was not found in generated code.");
            await Assert.That(generatedText)
                .Contains("__pietReadNumberAsyncAwaited")
                .Because("Expected async awaited fallback path for TextReader input was not found.");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }

    }

    [Test]
    public async Task Generator_WithPipeReaderInput_GeneratesSyncPipeReaderPath(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input.png")]
                public partial string Run(System.IO.Pipelines.PipeReader input);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/input.png.piet.txt",
                MakeTransformedText("input.png", TwoPixelInputPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            var generatedText = runResult.GeneratedTrees
                .Select(tree => tree.GetText(CancellationToken).ToString())
                .FirstOrDefault(static t => t.Contains("partial class Sample")) ?? string.Empty;

            await Assert.That(generatedText)
                .Contains("ReadAsync(default(global::System.Threading.CancellationToken)).AsTask().GetAwaiter().GetResult();")
                .Because("Expected synchronous PipeReader.ReadAsync bridge path was not found in generated code.");
            await Assert.That(generatedText)
                .Contains("global::System.Buffers.BuffersExtensions.ToArray(__line)")
                .Because("Expected PipeReader number-read conversion path was not found in generated code.");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithPipeReaderInputAndTaskReturn_GeneratesAsyncPipeReaderPath(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input.png")]
                public partial System.Threading.Tasks.Task<string> Run(System.IO.Pipelines.PipeReader input);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/input.png.piet.txt",
                MakeTransformedText("input.png", TwoPixelInputPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            var generatedText = runResult.GeneratedTrees
                .Select(tree => tree.GetText(CancellationToken).ToString())
                .FirstOrDefault(static t => t.Contains("partial class Sample")) ?? string.Empty;

            await Assert.That(generatedText)
                .Contains("async global::System.Threading.Tasks.ValueTask<int?> __pietReadNumberAsync")
                .Because("Expected async PipeReader number-read delegate was not found in generated code.");
            await Assert.That(generatedText)
                .Contains("await __pietPipeReader.ReadAsync(__ct).ConfigureAwait(false);")
                .Because("Expected PipeReader.ReadAsync await path was not found in generated code.");
            await Assert.That(generatedText)
                .Contains("global::System.Buffers.BuffersExtensions.ToArray(__line)")
                .Because("Expected PipeReader buffer conversion path was not found in generated code.");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithOutputImage_AndTextWriterParameter_DoesNotReportMissingOutputDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("output.png")]
                public partial void Run(System.IO.TextWriter output);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/output.png.piet.txt",
                MakeTransformedText("output.png", TwoPixelOutputPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .DoesNotContain(static x => x.Id == "PT0007")
            .Because("PT0007 should not be reported when the method has a TextWriter parameter.");
    }

    [Test]
    public async Task Generator_WithUnusedInputParameter_ReportsHiddenDiagnostic_AndGeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial void Run(System.IO.Pipelines.PipeReader input);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await Assert.That(generatorDiagnostics)
                .Contains(static x => x.Id == "PT0010" && x.Severity == DiagnosticSeverity.Hidden)
                .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));

            await Assert.That(runResult.GeneratedTrees)
                .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("public partial void Run(global::System.IO.Pipelines.PipeReader input)"))
                .Because("Expected generated method implementation was not found.");

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithTaskStringReturn_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Threading.Tasks.Task<string> Run();
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            var generated = runResult.GeneratedTrees
                .Select(tree => tree.GetText(CancellationToken).ToString())
                .Single(static text => text.Contains("partial class Sample"));


            await Assert.That(generated)
                .Contains("public async partial global::System.Threading.Tasks.Task<string> Run(")
                .Because("Expected async Task<string> signature was not found.");

            await Assert.That(generated)
                .Contains("PietRuntime.ExecuteAsync(")
                .Because("Expected async runtime call was not found.");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithIEnumerableByteReturn_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Collections.Generic.IEnumerable<byte> Run();
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(runResult.GeneratedTrees)
                .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("yield return"))
                .Because("Expected yield return byte path was not found.");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithCancellationTokenParameter_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial void Run(System.Threading.CancellationToken ct = default);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(runResult.GeneratedTrees)
                .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("CancellationToken ct"))
                .Because("Expected CancellationToken parameter was not found in generated code.");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }

    }

    [Test]
    public async Task Generator_WithoutGeneratePietMethodAttribute_DoesNotEmitMethodSource(CancellationToken CancellationToken)
    {
        const string source = "public class Sample { public void Run() { } }";

        var driver = RunGeneratorsAndUpdateCompilation(source, out var outputCompilation, out var diagnostics, CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatedHints = runResult.Results.SelectMany(static r => r.GeneratedSources).Select(static s => s.HintName).ToArray();

        await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

        await Assert.That(generatedHints)
            .DoesNotContain(MethodGenerator.GeneratedMethodsFileName, StringComparer.Ordinal)
            .DoesNotContain(MethodGenerator.GeneratePietRuntimeFileName, StringComparer.Ordinal);
    }

    // A ref / ref readonly return is unsupported even when the
    // returned type is supported: the binder binds by return type
    // alone, so without the explicit check the generated body
    // would return a value from a by-reference method.
    [Test]
    [Arguments("public partial double Run();", "'double'")]
    [Arguments("public partial ref int Run();", "'ref int'")]
    [Arguments("public partial ref readonly string Run();", "'ref readonly string'")]
    public async Task Generator_WithInvalidReturnType_ReportsDiagnostic(
        string declaration, string expectedReturnType, CancellationToken CancellationToken)
    {
        var source = $$"""
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                {{declaration}}
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out _,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics.Select(static x => x.Id))
            .IsEquivalentTo(["PT0002"])
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
        await Assert.That(generatorDiagnostics[0].GetMessage())
            .Contains(expectedReturnType);
        await AssertNoErrors([], outputCompilation, CancellationToken);
    }

    [Test]
    public async Task Generator_WithIntReturn_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial int Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(runResult.GeneratedTrees)
                .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("public partial int Run()"))
                .Because("Expected generated int return method implementation was not found.");


        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithIntExitCodePatterns_ReturnsZero(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial int RunInt();

                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial System.Threading.Tasks.Task<int> RunTaskInt();

                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial System.Threading.Tasks.ValueTask<int> RunValueTaskInt();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);


            var generatedText = string.Join("\n", runResult.GeneratedTrees.Select(tree => tree.GetText(CancellationToken).ToString()));

            await Assert.That(generatedText)
                .Contains("RunInt(").Because("Expected RunInt method was not found.");
            await Assert.That(generatedText)
                .Contains("RunTaskInt(").Because("Expected RunTaskInt method was not found.");
            await Assert.That(generatedText)
                .Contains("RunValueTaskInt(").Because("Expected RunValueTaskInt method was not found.");
            await Assert.That(generatedText)
                .Contains("return 0;").Because("Expected exit-code return statement was not found.");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithGenericMethod_GeneratesImplementation(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial void Run<T>();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out _,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();
        var generatedText = string.Join("\n", runResult.GeneratedTrees.Select(tree => tree.GetText(CancellationToken).ToString()));

        await Assert.That(generatorDiagnostics)
            .IsEmpty()
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
        await AssertNoErrors(generatorDiagnostics, outputCompilation, CancellationToken);
        await Assert.That(generatedText).Contains("public partial void Run<T>()");
    }

    // The generated implementation of a generic method must repeat
    // the type parameters and their constraints exactly: omitting
    // the type parameter list gives CS0759/CS8795, omitting only
    // the constraints gives CS0761, and dropping a nullable
    // annotation (class? / Base?) warns CS8667. The same repetition
    // applies to the error stub when the signature is otherwise
    // unsupported (an int or ref parameter still reports PT0003, a
    // type-parameter or ref return still reports PT0002), so the
    // Piet diagnostic stays the only diagnostic either way.
    [Test]
    [Arguments("public partial void Run<T>();", "public partial void Run<T>()", "")]
    [Arguments("public partial void Run<T>() where T : class;", "public partial void Run<T>() where T : class", "")]
    [Arguments("public partial void Run<T>() where T : class?;", "public partial void Run<T>() where T : class?", "")]
    [Arguments("public partial void Run<T>() where T : struct;", "public partial void Run<T>() where T : struct", "")]
    [Arguments("public partial void Run<T>() where T : notnull;", "public partial void Run<T>() where T : notnull", "")]
    [Arguments("public partial void Run<T>() where T : unmanaged;", "public partial void Run<T>() where T : unmanaged", "")]
    [Arguments("public partial void Run<T>() where T : new();", "public partial void Run<T>() where T : new()", "")]
    [Arguments("public partial void Run<T>() where T : Base;", "public partial void Run<T>() where T : global::Demo.Base", "")]
    [Arguments("public partial void Run<T>() where T : Base?;", "public partial void Run<T>() where T : global::Demo.Base?", "")]
    [Arguments("public partial void Run<T>() where T : IFoo;", "public partial void Run<T>() where T : global::Demo.IFoo", "")]
    [Arguments("public partial void Run<T>() where T : class, IFoo, new();", "public partial void Run<T>() where T : class, global::Demo.IFoo, new()", "")]
    [Arguments("public partial void Run<T>() where T : struct, IFoo;", "public partial void Run<T>() where T : struct, global::Demo.IFoo", "")]
    [Arguments("public partial void Run<T>() where T : unmanaged, IFoo;", "public partial void Run<T>() where T : unmanaged, global::Demo.IFoo", "")]
    [Arguments("public partial void Run<T, U>() where T : class where U : struct;", "public partial void Run<T, U>() where T : class where U : struct", "")]
    [Arguments("public partial void Run<T, U>() where U : class;", "public partial void Run<T, U>() where U : class", "")]
    [Arguments("public partial void Run<T, U>() where T : U where U : class;", "public partial void Run<T, U>() where T : U where U : class", "")]
    [Arguments("public partial void Run<T>() where T : System.IEquatable<T>;", "public partial void Run<T>() where T : global::System.IEquatable<T>", "")]
    [Arguments("public partial void Run<T>() where T : System.Collections.Generic.List<string?>?;", "public partial void Run<T>() where T : global::System.Collections.Generic.List<string?>?", "")]
#if NET
    // allows ref struct needs a runtime with by-ref-like generics;
    // on net48 the defining declaration itself is CS9240.
    [Arguments("public partial void Run<T>() where T : allows ref struct;", "public partial void Run<T>() where T : allows ref struct", "")]
    [Arguments("public partial void Run<T>() where T : IFoo, new(), allows ref struct;", "public partial void Run<T>() where T : global::Demo.IFoo, new(), allows ref struct", "")]
#endif
    [Arguments("public static partial void Run<T>() where T : class;", "public static partial void Run<T>() where T : class", "")]
    [Arguments("public partial void Run<@class>() where @class : class;", "public partial void Run<@class>() where @class : class", "")]
    [Arguments("public partial void Run<T>() where T : IFoo?;", "public partial void Run<T>() where T : global::Demo.IFoo?", "")]
    [Arguments("public partial void Run<T>() where T : Base, IFoo, new();", "public partial void Run<T>() where T : global::Demo.Base, global::Demo.IFoo, new()", "")]
    [Arguments("public partial void Run<T>() where T : notnull, IFoo, new();", "public partial void Run<T>() where T : notnull, global::Demo.IFoo, new()", "")]
    [Arguments("public partial void Run<T, U>() where T : U? where U : class;", "public partial void Run<T, U>() where T : U? where U : class", "")]
    [Arguments("public partial void Run<T, @class>() where T : @class where @class : class;", "public partial void Run<T, @class>() where T : @class where @class : class", "")]
    [Arguments("public unsafe partial void Run<T>() where T : class;", "public unsafe partial void Run<T>() where T : class", "")]
    [Arguments("public partial void @class<T>() where T : class;", "public partial void @class<T>() where T : class", "")]
    [Arguments("public partial void record<T>() where T : class;", "public partial void @record<T>() where T : class", "")]
    [Arguments("public partial void Run<T>(int @class) where T : class;", "public partial void Run<T>(int @class) where T : class", "PT0003")]
    [Arguments("public partial T? Run<T>(T? value) where T : class;", "public partial T? Run<T>(T? value) where T : class", "PT0002")]
    [Arguments("public partial ref int Run<T>() where T : class;", "public partial ref int Run<T>() where T : class", "PT0002")]
    [Arguments("public partial ref readonly int Run<T>() where T : class;", "public partial ref readonly int Run<T>() where T : class", "PT0002")]
    [Arguments("public partial void Run<T>(ref readonly int value) where T : class;", "public partial void Run<T>(ref readonly int value) where T : class", "PT0003")]
    [Arguments("public partial void Run<T, @notnull>() where T : @notnull where @notnull : class;", "public partial void Run<T, notnull>() where T : notnull where notnull : class", "")]
    [Arguments("public partial void Run<T, @unmanaged>() where T : @unmanaged where @unmanaged : class;", "public partial void Run<T, @unmanaged>() where T : @unmanaged where @unmanaged : class", "")]
    [Arguments("public partial void Run<T>() where T : System.Enum;", "public partial void Run<T>() where T : global::System.Enum", "")]
    [Arguments("public partial void Run<T>(Microsoft.Extensions.Logging.ILogger<T> logger) where T : class;", "public partial void Run<T>(global::Microsoft.Extensions.Logging.ILogger<T> logger) where T : class", "")]
    [Arguments("public partial void Run<T>(T value) where T : class;", "public partial void Run<T>(T value) where T : class", "PT0003")]
    [Arguments("public partial void Run<T>(T? value) where T : class;", "public partial void Run<T>(T? value) where T : class", "PT0003")]
    [Arguments("public partial System.Threading.Tasks.Task<T> Run<T>() where T : class;", "public partial global::System.Threading.Tasks.Task<T> Run<T>() where T : class", "PT0002")]
    [Arguments("public partial void Run<T>(ref string value) where T : class;", "public partial void Run<T>(ref string value) where T : class", "PT0003")]
    [Arguments("public partial void Run<T, @notnull>(int value) where T : @notnull where @notnull : class;", "public partial void Run<T, notnull>(int value) where T : notnull where notnull : class", "PT0003")]
    public async Task Generator_WithGenericMethod_RepeatsTypeParametersAndConstraints(
        string declaration, string expectedSignature, string expectedDiagnostic, CancellationToken CancellationToken)
    {
        var source = $$"""
            #nullable enable
            namespace Demo;

            public class Base { }
            public interface IFoo { }

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                {{declaration}}
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out _,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)),
            LanguageVersion.CSharp13,
            CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();
        var compilationDiagnostics = outputCompilation.GetDiagnostics(CancellationToken);
        var generatedText = string.Join("\n", runResult.GeneratedTrees.Select(tree => tree.GetText(CancellationToken).ToString()));

        await Assert.That(generatorDiagnostics.Select(static x => x.Id))
            .IsEquivalentTo(expectedDiagnostic.Length == 0
                ? Array.Empty<string>()
                : [expectedDiagnostic])
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
        await Assert.That(compilationDiagnostics.Where(static d => d.Severity >= DiagnosticSeverity.Warning))
            .IsEmpty()
            .Because(string.Join("\n", compilationDiagnostics.Select(static d => d.ToString())));
        await Assert.That(generatedText).Contains(expectedSignature);
    }

    // The same stub matching applies on error paths such as a
    // missing image (PT0005): the stub must still implement the
    // generic partial method.
    [Test]
    public async Task Generator_WithGenericMethodAndMissingImage_ErrorStubRepeatsConstraints(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("missing.png")]
                public partial void Run<T>() where T : class;
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out _,
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();
        var compilationDiagnostics = outputCompilation.GetDiagnostics(CancellationToken);
        var generatedText = string.Join("\n", runResult.GeneratedTrees.Select(tree => tree.GetText(CancellationToken).ToString()));

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0005")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
        await Assert.That(compilationDiagnostics.Where(static d => d.Severity >= DiagnosticSeverity.Warning))
            .IsEmpty()
            .Because(string.Join("\n", compilationDiagnostics.Select(static d => d.ToString())));
        await Assert.That(generatedText).Contains("public partial void Run<T>() where T : class");
    }

    // readonly on a struct method and an omitted accessibility
    // modifier must also match between the defining declaration
    // and the generated implementation (CS8663 / CS8799); neither
    // shape fits the table above, which declares methods in a
    // public class.
    [Test]
    [Arguments(
        "public partial struct Sample { [Esolang.Piet.GeneratePietMethod(\"program.png\")] public readonly partial void Run<T>() where T : class; }",
        "public readonly partial void Run<T>() where T : class")]
    [Arguments(
        "public partial class Sample { [Esolang.Piet.GeneratePietMethod(\"program.png\")] partial void Run<T>() where T : class; }",
        "    partial void Run<T>() where T : class")]
    public async Task Generator_WithGenericMethod_ModifierShapes_GeneratedImplementationMatches(
        string typeDeclaration, string expectedSignature, CancellationToken CancellationToken)
    {
        var source = $$"""
            namespace Demo;

            {{typeDeclaration}}
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out _,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)),
            LanguageVersion.CSharp13,
            CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();
        var compilationDiagnostics = outputCompilation.GetDiagnostics(CancellationToken);
        var generatedText = string.Join("\n", runResult.GeneratedTrees.Select(tree => tree.GetText(CancellationToken).ToString()));

        await Assert.That(generatorDiagnostics)
            .IsEmpty()
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
        await Assert.That(compilationDiagnostics.Where(static d => d.Severity >= DiagnosticSeverity.Warning))
            .IsEmpty()
            .Because(string.Join("\n", compilationDiagnostics.Select(static d => d.ToString())));
        await Assert.That(generatedText).Contains(expectedSignature);
        await Assert.That(generatedText).DoesNotContain("private partial void Run");
    }

    // Generic methods generate implementations like the other
    // Esolang-NET languages: the implementation repeats the type
    // parameter list and every constraint, and the generated code
    // compiles (warnings included: a nullability-only constraint
    // difference warns CS8667) and runs. Program A outputs "AA";
    // program B reads a number and a character and outputs their
    // sum as a byte ("10\nA" -> "K").
    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_GenericMethodConstraints_GenerateCompilableCodeAndRun(CancellationToken CancellationToken)
    {
        const string programA = "data:text/ascii-piet;base64,dHR0dHR0dHRsaXVtbGlzSiAgICAgICAgICAgICBqako=";
        const string programB = "data:text/ascii-piet;base64,dGFjYWJ2RiAgICBmZkY=";
        var source = $$"""
            #nullable enable
            using System;
            using System.Collections.Generic;
            namespace Demo;

            public static partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? Unconstrained<T>();

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? Reference<T>() where T : class;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? NullableReference<T>() where T : class?;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? Value<T>() where T : struct;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? NotNull<T>() where T : notnull;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? NotNullDisposable<T>()
                    where T : notnull, IDisposable;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? Unmanaged<T>() where T : unmanaged;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? Constructible<T>() where T : new();

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? Base<T>() where T : Exception;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? Disposable<T>() where T : IDisposable;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? NullableDisposable<T>()
                    where T : IDisposable?;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? ReferenceDisposableConstructible<T>()
                    where T : class, IDisposable, new();

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? ValueComparable<T>()
                    where T : struct, IComparable<T>;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? NullableSequence<T>()
                    where T : IEnumerable<string?>;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? Multiple<T, U>()
                    where T : class where U : struct;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? TypeParameter<T, U>()
                    where T : U where U : class;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? Keyword<@class>() where @class : class;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? KeywordEvent<@event>() where @event : class;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? EnumConstraint<T>() where T : Enum;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? DelegateConstraint<T>() where T : Delegate;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? NullableBase<T>() where T : Exception?;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? NullableTypeParameter<T, U>()
                    where T : U? where U : class;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? NullableTypeParameterNullable<T, U>()
                    where T : U? where U : class?;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? BaseDisposableConstructible<T>()
                    where T : Exception, IDisposable, new();

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? NullableReferenceDisposableConstructible<T>()
                    where T : class?, IDisposable?, new();

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? UnmanagedComparable<T>()
                    where T : unmanaged, IComparable<T>;

                // A type parameter named like a built-in constraint
                // keyword: notnull is not a SyntaxFacts keyword, so
                // the generated declaration names it bare and it
                // resolves to the in-scope type parameter, as in
                // the defining declaration; unmanaged is a
                // contextual keyword and keeps its @.
                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? NotNullName<T, @notnull>()
                    where T : @notnull where @notnull : class;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? UnmanagedName<T, @unmanaged>()
                    where T : @unmanaged where @unmanaged : class;

                // A type parameter named like a generated local
                // forces the local's suffixed fallback (CS0412).
                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? LocalNameCollision<__pietBytes>();

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial System.Threading.Tasks.Task<string?> AsyncRun<T>()
                    where T : class;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial IAsyncEnumerable<byte> StreamRun<T>(
                    System.Threading.CancellationToken ct = default)
                    where T : class;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial IEnumerable<byte> EnumerableRun<T>()
                    where T : struct;

                // A logger parameter may name the method's type
                // parameter.
                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? WithLogger<T>(
                    Microsoft.Extensions.Logging.ILogger<T> logger)
                    where T : class;

                // A keyword-named supported parameter next to a
                // constraint.
                [Esolang.Piet.GeneratePietMethod("{{programB}}")]
                public static partial string? WithKeywordInput<T>(string @using)
                    where T : class;

                // Classic partial method (no accessibility) with a
                // constraint: the implementation repeats the
                // constraint and still omits accessibility. The
                // program has no I/O, so the void return is fine.
                [Esolang.Piet.GeneratePietMethod("program.png")]
                static partial void Classic<T>() where T : class;

                public static void RunClassic() => Classic<string>();

                // Explicit private is not the classic form: the
                // implementation repeats the accessibility.
                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                private static partial string? PrivateRun<T>() where T : class;

                public static string? RunPrivate() => PrivateRun<string>();

                // unsafe must match between the declarations (CS0764).
                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static unsafe partial string? UnsafeRun<T>() where T : class;

                // Overloads differing only in arity generate side
                // by side in the one aggregated file.
                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? Overload();

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? Overload<T>() where T : class;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? Overload<T, U>()
                    where T : class where U : struct;

                // Piet++ goes through the same signature emission.
                [Esolang.Piet.GeneratePietMethod(
                    "data:text/ascii-piet++;base64,a2tra2tra2tBQjRramtXY3wgICAgICAgICAgICAgY2NjfA==",
                    language: Esolang.Piet.LanguageType.PietPlusPlus)]
                public static partial string? PietPlusPlusRun<T>() where T : class;
            }

            public partial struct ReadonlySample
            {
                // readonly must match between the declarations (CS8663).
                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public readonly partial string? RunReadonly<T>() where T : class;
            }

            // Containing-type constraints stay on the user's partial
            // part only; the generated part repeats just the type
            // parameter list.
            public partial class Constrained<T> where T : class, IDisposable, new()
            {
                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public partial string? Run();

                // A method constraint may name the containing type's
                // type parameter.
                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public partial string? RunGeneric<U>() where U : T;
            }

            // Generic method in a type nested in a generic type,
            // constrained by the outer type parameter.
            public partial class Outer<T>
            {
                public partial class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                    public static partial string? Run<U>() where U : T;
                }
            }

            // An unsafe containing type must not make the generated
            // part unsafe: await/yield in the body would fail with
            // CS4004/CS1629. Supported signatures never name pointer
            // types, so the success path needs no unsafe context.
            public unsafe partial class UnsafeSample
            {
                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial System.Threading.Tasks.Task<string?> RunAsync<T>()
                    where T : class;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial IAsyncEnumerable<byte> RunStream<T>()
                    where T : class;
            }

            // A method in a readonly struct is implicitly readonly,
            // but the defining declaration carries no readonly
            // modifier, so the implementation must not add one.
            public readonly partial struct ReadonlyStructSample
            {
                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public partial string? Run<T>() where T : class;
            }

            // A keyword-named containing type parameter keeps its @
            // in the generated partial part, next to a generic
            // method of its own.
            public partial class KeywordConstrained<@event> where @event : class
            {
                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public partial string? Run<U>() where U : struct;
            }
            """;
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out _,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)),
            LanguageVersion.CSharp13,
            CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results
                .SelectMany(static r => r.Diagnostics).ToImmutableArray();
            // No error or warning diagnostic; the hidden PT0008
            // may appear because the I/O scan over-approximates
            // program A's adjacent codel pairs as input commands.
            await Assert.That(generatorDiagnostics
                    .Where(static d => d.Severity >= DiagnosticSeverity.Warning))
                .IsEmpty()
                .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
            var compilationDiagnostics = outputCompilation.GetDiagnostics(CancellationToken);
            await Assert.That(compilationDiagnostics.Where(static d => d.Severity >= DiagnosticSeverity.Warning))
                .IsEmpty()
                .Because(string.Join("\n", compilationDiagnostics.Select(static d => d.ToString())));
            var generatedText = string.Join("\n", runResult.GeneratedTrees
                .Select(tree => tree.GetText(CancellationToken).ToString()));
            await Assert.That(generatedText).Contains(
                "where T : class, global::System.IDisposable, new()");
            await Assert.That(generatedText).Contains("where @class : class");
            await Assert.That(generatedText).Contains("where T : notnull where notnull : class");
            await Assert.That(generatedText).Contains(
                "[global::System.Runtime.CompilerServices.EnumeratorCancellation] global::System.Threading.CancellationToken ct) where T : class");

            var assembly = await Emit(outputCompilation, CancellationToken);
            var sample = assembly.GetType("Demo.Sample")!;
            await Assert.That(sample.GetMethod("Reference")!
                .MakeGenericMethod(typeof(string)).Invoke(null, null)).IsEqualTo("AA");
            await Assert.That(sample.GetMethod("Multiple")!
                .MakeGenericMethod(typeof(string), typeof(int)).Invoke(null, null))
                .IsEqualTo("AA");
            await Assert.That(sample.GetMethod("Keyword")!
                .MakeGenericMethod(typeof(string)).Invoke(null, null)).IsEqualTo("AA");
            await Assert.That(sample.GetMethod("PietPlusPlusRun")!
                .MakeGenericMethod(typeof(string)).Invoke(null, null)).IsEqualTo("AA");
            var overloads = sample.GetMethods()
                .Where(static m => m.Name == "Overload")
                .OrderBy(static m => m.GetGenericArguments().Length)
                .ToArray();
            await Assert.That(overloads[0].Invoke(null, null)).IsEqualTo("AA");
            await Assert.That(overloads[1]
                .MakeGenericMethod(typeof(string)).Invoke(null, null)).IsEqualTo("AA");
            await Assert.That(overloads[2]
                .MakeGenericMethod(typeof(string), typeof(int)).Invoke(null, null))
                .IsEqualTo("AA");
            await Assert.That(Encoding.UTF8.GetString(
                [.. (IEnumerable<byte>)sample.GetMethod("EnumerableRun")!
                    .MakeGenericMethod(typeof(int)).Invoke(null, null)!]))
                .IsEqualTo("AA");
            await Assert.That(sample.GetMethod("UnmanagedName")!
                .MakeGenericMethod(typeof(string), typeof(string)).Invoke(null, null)).IsEqualTo("AA");
            await Assert.That(sample.GetMethod("NotNullName")!
                .MakeGenericMethod(typeof(string), typeof(string)).Invoke(null, null)).IsEqualTo("AA");
            await Assert.That(sample.GetMethod("LocalNameCollision")!
                .MakeGenericMethod(typeof(int)).Invoke(null, null)).IsEqualTo("AA");
            await Assert.That(sample.GetMethod("WithKeywordInput")!
                .MakeGenericMethod(typeof(string)).Invoke(null, ["10\nA"])).IsEqualTo("K");
            await Assert.That(sample.GetMethod("WithLogger")!
                .MakeGenericMethod(typeof(string))
                .Invoke(null, [Microsoft.Extensions.Logging.Abstractions.NullLogger<string>.Instance]))
                .IsEqualTo("AA");
            await Assert.That(await (System.Threading.Tasks.Task<string?>)sample.GetMethod("AsyncRun")!
                .MakeGenericMethod(typeof(string)).Invoke(null, null)!).IsEqualTo("AA");
            var streamBytes = new List<byte>();
            var stream = (IAsyncEnumerable<byte>)sample.GetMethod("StreamRun")!
                .MakeGenericMethod(typeof(string)).Invoke(null, [default(System.Threading.CancellationToken)])!;
            var enumerator = stream.GetAsyncEnumerator(CancellationToken);
            try
            {
                while (await enumerator.MoveNextAsync())
                    streamBytes.Add(enumerator.Current);
            }
            finally
            {
                await enumerator.DisposeAsync();
            }
            await Assert.That(Encoding.UTF8.GetString([.. streamBytes])).IsEqualTo("AA");

            var constrainedType = assembly.GetType("Demo.Constrained`1")!
                .MakeGenericType(typeof(System.IO.MemoryStream));
            var constrained = Activator.CreateInstance(constrainedType);
            await Assert.That(constrainedType.GetMethod("RunGeneric")!
                .MakeGenericMethod(typeof(System.IO.MemoryStream))
                .Invoke(constrained, null)).IsEqualTo("AA");
            var innerType = assembly.GetType("Demo.Outer`1+Inner")!
                .MakeGenericType(typeof(string));
            await Assert.That(innerType.GetMethod("Run")!
                .MakeGenericMethod(typeof(string)).Invoke(null, null)).IsEqualTo("AA");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(null, outputCompilation, CancellationToken);
            throw;
        }
    }

#if NET
    // allows ref struct needs C# 13 and a runtime with by-ref-like
    // generics, and a partial method implementation inside an
    // interface is a default interface implementation; both are
    // CS9240/CS8701 on net48, so this runs on the .NET hosts only.
    // The interface case also pins variance copying (out T) with a
    // generic method inside, the containing-type constraint
    // staying on the user's part.
    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_GenericMethodRuntimeGatedConstraints_GenerateCompilableCodeAndRun(CancellationToken CancellationToken)
    {
        const string programA = "data:text/ascii-piet;base64,dHR0dHR0dHRsaXVtbGlzSiAgICAgICAgICAgICBqako=";
        var source = $$"""
            #nullable enable
            using System;
            namespace Demo;

            public static partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? Allows<T>() where T : allows ref struct;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? DisposableAllows<T>()
                    where T : IDisposable, allows ref struct;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? ConstructibleAllows<T>()
                    where T : new(), allows ref struct;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? ValueAllows<T>()
                    where T : struct, allows ref struct;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? NotNullAllows<T>()
                    where T : notnull, allows ref struct;

                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public static partial string? TypeParameterAllows<T, U>()
                    where T : U, allows ref struct where U : allows ref struct;
            }

            public partial interface ISample<out T> where T : class
            {
                [Esolang.Piet.GeneratePietMethod("{{programA}}")]
                public partial string? Run<U>() where U : struct;
            }
            """;
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out _,
            languageVersion: LanguageVersion.CSharp13,
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results
                .SelectMany(static r => r.Diagnostics).ToImmutableArray();
            // No error or warning diagnostic; the hidden PT0008
            // may appear because the I/O scan over-approximates
            // program A's adjacent codel pairs as input commands.
            await Assert.That(generatorDiagnostics
                    .Where(static d => d.Severity >= DiagnosticSeverity.Warning))
                .IsEmpty()
                .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
            var compilationDiagnostics = outputCompilation.GetDiagnostics(CancellationToken);
            await Assert.That(compilationDiagnostics.Where(static d => d.Severity >= DiagnosticSeverity.Warning))
                .IsEmpty()
                .Because(string.Join("\n", compilationDiagnostics.Select(static d => d.ToString())));
            var generatedText = string.Join("\n", runResult.GeneratedTrees
                .Select(tree => tree.GetText(CancellationToken).ToString()));
            await Assert.That(generatedText).Contains(
                "where T : global::System.IDisposable, allows ref struct");
            await Assert.That(generatedText).Contains("partial interface ISample<out T>");

            var assembly = await Emit(outputCompilation, CancellationToken);
            var sample = assembly.GetType("Demo.Sample")!;
            await Assert.That(sample.GetMethod("Allows")!
                .MakeGenericMethod(typeof(int)).Invoke(null, null)).IsEqualTo("AA");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(null, outputCompilation, CancellationToken);
            throw;
        }
    }
#endif

    // The same modifier matching applies to the generated
    // implementation on the success path: unsafe, readonly (in a
    // struct), and omitted accessibility.
    [Test]
    public async Task Generator_ModifierShapes_GeneratedImplementationMatches(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public unsafe partial void RunUnsafe();

                [Esolang.Piet.GeneratePietMethod("program.png")]
                partial void RunClassic();
            }

            public partial struct StructSample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public readonly partial void RunReadonly();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        var generatedText = string.Join("\n", driver.GetRunResult().GeneratedTrees.Select(tree => tree.GetText(CancellationToken).ToString()));

        await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);
        await Assert.That(generatedText).Contains("public unsafe partial void RunUnsafe()");
        await Assert.That(generatedText).Contains("    partial void RunClassic()");
        await Assert.That(generatedText).Contains("public readonly partial void RunReadonly()");
        await Assert.That(generatedText).DoesNotContain("private partial void RunClassic");
    }

    [Test]
    public async Task Generator_WithRefParameter_ReportsDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial void Run(ref int value);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0003")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    public async Task Generator_WithDuplicateCancellationToken_ReportsDiagnostic()
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial void Run(System.Threading.CancellationToken ct1, System.Threading.CancellationToken ct2);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)));
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0004")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    public async Task Generator_WithStringAndPipeReader_ReportsDuplicateParameterDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input.png")]
                public partial void Run(string input, System.IO.Pipelines.PipeReader reader);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/input.png.piet.txt",
                MakeTransformedText("input.png", TwoPixelInputPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0003")
            .Because("PT0003 should be reported for multiple input kinds.");
    }

    [Test]
    public async Task Generator_WithDuplicatePipeWriter_ReportsDuplicateParameterDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("output.png")]
                public partial void Run(System.IO.Pipelines.PipeWriter output1, System.IO.Pipelines.PipeWriter output2);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/output.png.piet.txt",
                MakeTransformedText("output.png", TwoPixelOutputPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0004")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    public async Task Generator_WithDuplicateTextWriter_ReportsDuplicateParameterDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("output.png")]
                public partial void Run(System.IO.TextWriter output1, System.IO.TextWriter output2);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/output.png.piet.txt",
                MakeTransformedText("output.png", TwoPixelOutputPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0004")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    public async Task Generator_WithGlobalNamespaceAndStaticMethod_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/program.png.piet.txt",
                MakeTransformedText("program.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            var generatedMethod = runResult.GeneratedTrees
                .Select(tree => tree.GetText(CancellationToken).ToString())
                .FirstOrDefault(static t => t.Contains("partial class Sample")) ?? string.Empty;

            await Assert.That(generatedMethod)
                .Contains("public static partial")
                .Because("Expected static modifier was not found.");
            // The runtime is appended after the method code in the combined file; extract only the method section.
            const string runtimeSeparator = "\nnamespace Esolang.Piet.__Generated";
            var methodSection = generatedMethod.Contains(runtimeSeparator)
                ? generatedMethod[..generatedMethod.IndexOf(runtimeSeparator, StringComparison.Ordinal)]
                : generatedMethod;
            await Assert.That(methodSection)
                .DoesNotContain("namespace ")
                .Because("Global namespace method should not emit a namespace declaration.");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }

    }

    [Test]
    public async Task Generator_WithUnreadableTransformedText_ReportsImageNotFoundDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/hello-world.png.piet.txt", null),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0005")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    public async Task Generator_WithTransformedTextWithoutPrefix_ReportsImageNotFoundDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial void Run();
            }
            """;

        var transformed = "// NOT_PIET=hello-world.png\n" + Convert.ToBase64String(MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0005")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    public async Task Generator_WithTransformedTextWithEmptyImagePath_ReportsImageNotFoundDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial void Run();
            }
            """;

        var transformed = "// PIET_IMAGE_PATH=   \n// PIET_CODEL_SIZE=1\n" + Convert.ToBase64String(MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0005")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    public async Task Generator_WithTransformedTextWithoutNewline_ReportsDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial void Run();
            }
            """;

        var transformed = "// PIET_IMAGE_PATH=hello-world.png\n// PIET_CODEL_SIZE=1\n";
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0006")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    public async Task Generator_WithTransformedTextWithEmptyPayload_ReportsDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial void Run();
            }
            """;

        var transformed = "// PIET_IMAGE_PATH=hello-world.png\n// PIET_CODEL_SIZE=1\n   ";
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0006")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    public async Task Generator_WithVerticalOutputTransition_ReportsMissingOutputDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("vertical-output.png")]
                public partial void Run();
            }
            """;

        var verticalOutputPng = BuildStoredRgbPng(1, 2,
        [
            0x00, 0xFF, 0xC0, 0xC0,
            0x00, 0xFF, 0x00, 0xFF,
        ]);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/vertical-output.png.piet.txt",
                MakeTransformedText("vertical-output.png", verticalOutputPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0007")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    public async Task Generator_WithBlackPixelProgram_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("black.png")]
                public partial void Run();
            }
            """;

        var blackPng = BuildStoredRgbPng(1, 1,
        [
            0x00, 0x00, 0x00, 0x00,
        ]);

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/black.png.piet.txt",
                MakeTransformedText("black.png", blackPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(runResult.GeneratedTrees)
                .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("public partial void Run()"))
                .Because("Expected generated method implementation was not found.");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithCSharp12_ParseOptions_CompilesGeneratedCode(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("black.png")]
                public partial void Run();
            }
            """;

        var blackPng = BuildStoredRgbPng(1, 1,
        [
            0x00, 0x00, 0x00, 0x00,
        ]);

        _ = RunGeneratorsAndUpdateCompilationWithLanguageVersion(
            source,
            out var outputCompilation,
            out var diagnostics,
            LanguageVersion.CSharp12,
            [
                new TestAdditionalText("obj/black.png.piet.txt",
                MakeTransformedText("black.png", blackPng))
            ],
            CancellationToken: CancellationToken);
        try
        {
            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            var diagnostics2 = outputCompilation.GetDiagnostics(CancellationToken);
            await Assert.That(diagnostics2)
                .DoesNotContain(static x => x.Severity == DiagnosticSeverity.Error)
                .Because("Compilation contains errors after running generator with C#12 parse options.\r\n"
                + string.Join("\r\n", diagnostics2.Select(v => v.ToString())));
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithLanguageVersionBelowCSharp9_ReportsLanguageVersionWarning(CancellationToken CancellationToken)
    {
        // Generated code assumes C# 9.0 (extended partial methods,
        // `is not` patterns), so C# 8.0 warns as well as older
        // versions; C# 9.0 does not.
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("black.png")]
                public partial void Run();
            }
            """;

        var blackPng = BuildStoredRgbPng(1, 1,
        [
            0x00, 0x00, 0x00, 0x00,
        ]);

        foreach (var languageVersion in new[]
        {
            LanguageVersion.CSharp7_3,
            LanguageVersion.CSharp8,
        })
        {
            var driver = RunGeneratorsAndUpdateCompilationWithLanguageVersion(
                source,
                out _,
                out _,
                languageVersion,
                [
                    new TestAdditionalText("obj/black.png.piet.txt",
                    MakeTransformedText("black.png", blackPng))
                ],
                CancellationToken: CancellationToken);
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            var warning = generatorDiagnostics.Single(static x => x.Id == "PT0012");
            await Assert.That(warning.Severity).IsEqualTo(DiagnosticSeverity.Warning);
            await Assert.That(warning.GetMessage()).Contains("C# 9.0");
        }

        var driver9 = RunGeneratorsAndUpdateCompilationWithLanguageVersion(
            source,
            out _,
            out _,
            LanguageVersion.CSharp9,
            [
                new TestAdditionalText("obj/black.png.piet.txt",
                MakeTransformedText("black.png", blackPng))
            ],
            CancellationToken: CancellationToken);
        var diagnostics9 = driver9.GetRunResult().Results
            .SelectMany(static r => r.Diagnostics).ToImmutableArray();
        await Assert.That(diagnostics9).DoesNotContain(static x => x.Id == "PT0012");
    }

    [Test]
    public async Task Generator_WithValueTaskStringReturn_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Threading.Tasks.ValueTask<string> Run();
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(runResult.GeneratedTrees)
                .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("public async partial global::System.Threading.Tasks.ValueTask<string> Run()"));
            await Assert.That(runResult.GeneratedTrees)
                .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("return string.Empty;"));
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithIAsyncEnumerableByteReturn_GeneratesAsyncMethod(CancellationToken CancellationToken)
    {

        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Collections.Generic.IAsyncEnumerable<byte> Run(System.Threading.CancellationToken ct = default);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            var generatedText = runResult.GeneratedTrees
                .Select(tree => tree.GetText(CancellationToken).ToString())
                .FirstOrDefault(static t => t.Contains("IAsyncEnumerable")) ?? string.Empty;

            await Assert.That(generatedText)
                .Contains("public async partial global::System.Collections.Generic.IAsyncEnumerable<byte> Run([global::System.Runtime.CompilerServices.EnumeratorCancellation] global::System.Threading.CancellationToken ct)")
                .Because("Expected async modifier in generated code.");
            // The single-codel program can never output, so the
            // generated iterator drains the runtime and yields nothing
            // instead of emitting a dead yield return.
            await Assert.That(generatedText)
                .Contains("yield break;")
                .Because("Expected yield break path was not found.");

        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithPipeReaderInput_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input.png")]
                public partial string Run(System.IO.Pipelines.PipeReader input);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/input.png.piet.txt",
                MakeTransformedText("input.png", TwoPixelInputPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            var pipeReaderErrors = outputCompilation.GetDiagnostics(CancellationToken)
                .Where(static x => x.Severity == DiagnosticSeverity.Error)
                .Select(static x => x.ToString())
                .ToArray();

            await Assert.That(pipeReaderErrors)
                .IsEmpty()
                .Because("Compilation contains errors after running generator. " + string.Join(" | ", pipeReaderErrors));
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithPipeWriterOutput_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("output.png")]
                public partial void Run(System.IO.Pipelines.PipeWriter output);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/output.png.piet.txt",
                MakeTransformedText("output.png", TwoPixelOutputPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(runResult.GeneratedTrees)
                .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("global::System.Buffers.BuffersExtensions.Write(__pietWriter, "))
                .Because("Expected PipeWriter.WriteAsync() was not found in generated code.");

            var pipeWriterErrors = outputCompilation.GetDiagnostics(CancellationToken)
                .Where(static x => x.Severity == DiagnosticSeverity.Error)
                .Select(static x => x.ToString())
                .ToArray();

            await Assert.That(pipeWriterErrors)
                .IsEmpty()
                .Because("Compilation contains errors after running generator. " + string.Join(" | ", pipeWriterErrors));
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    [Arguments("hello-world.png", "samples", "Generator.UseConsole", "samples", "hello-world.png", "Piet")]
    [Arguments("ascii-piet-sample.txt", "samples", "Generator.UseConsole", "samples", "ascii-piet-sample.txt", "Piet")]
    [Arguments("ppm-sample.ppm", "samples", "Generator.UseConsole", "samples", "ppm-sample.ppm", "Piet")]
    [Arguments("dot.gif", "samples", "Generator.UseConsole", "samples", "dot.gif", "Piet")]
    [Arguments("dot-codel-11.gif", "samples", "Generator.UseConsole", "samples", "dot-codel-11.gif", "Piet")]
    [Arguments("dot.appp", "samples", "Generator.UseConsole", "samples", "dot.appp", "PietPlusPlus")]
    public async Task Generator_WithSampleConformanceVector_GeneratesWithoutDiagnostics(
        string logicalPath,
        string p1,
        string p2,
        string p3,
        string p4,
        string language,
        CancellationToken CancellationToken)
    {
        var samplePath = FindFileInRepository(p1, p2, p3, p4);
        var transformed = MakeTransformedText(logicalPath,
#pragma warning disable RS1035 // アナライザーに対して禁止された API を使用しない
        File.ReadAllBytes(samplePath)
#pragma warning restore RS1035 // アナライザーに対して禁止された API を使用しない
        , language);
        var source = $$"""
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("{{logicalPath}}")]
                public partial string Run();
            }
            """;

        _ = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText($"obj/{logicalPath}.piet.txt", transformed),
            CancellationToken: CancellationToken);

        await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

    }

    [Test]
    public async Task TryGetLanguageInt_WithPietPlusPlusHeader_Returns1()
    {
        var text = "// PIET_IMAGE_PATH=dot.appp\n// PIET_CODEL_SIZE=1\n// PIET_LANGUAGE=PietPlusPlus\nfnw=";
        var result = MethodGenerator.TryGetLanguageInt(text);
        await Assert.That(result)
            .IsEqualTo(1)
            .Because($"Expected PietPlusPlus (1) but got {result?.ToString() ?? "null"}");
    }

    [Test]
    public async Task TryGetLanguageInt_WithPietHeader_Returns0()
    {
        var text = "// PIET_IMAGE_PATH=hello.png\n// PIET_CODEL_SIZE=1\n// PIET_LANGUAGE=Piet\nabc=";
        var result = MethodGenerator.TryGetLanguageInt(text);
        await Assert.That(result)
            .IsEqualTo(0)
            .Because($"Expected Piet (0) but got {result?.ToString() ?? "null"}");
    }

    [Test]
    public async Task Generator_WithDotApppAndExplicitLanguageAttribute_GeneratesWithoutDiagnostics(CancellationToken CancellationToken)
    {
        var samplePath = FindFileInRepository("samples", "Generator.UseConsole", "samples", "dot.appp");
        var transformed = MakeTransformedText("dot.appp",
#pragma warning disable RS1035 // アナライザーに対して禁止された API を使用しない
            File.ReadAllBytes(samplePath)
#pragma warning restore RS1035 // アナライザーに対して禁止された API を使用しない
            , "PietPlusPlus");
        var source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("dot.appp", language: (Esolang.Piet.LanguageType)1)]
                public static partial void RunDot();
            }
            """;

        _ = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/dot.appp.piet.txt", transformed),
            CancellationToken: CancellationToken);

        await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);
    }

    [Test]
    public async Task Generator_WithDotApppHeaderLanguage_GeneratesWithPietPlusPlusRuntime(CancellationToken CancellationToken)
    {
        var samplePath = FindFileInRepository("samples", "Generator.UseConsole", "samples", "dot.appp");
        var transformed = MakeTransformedText("dot.appp",
#pragma warning disable RS1035 // アナライザーに対して禁止された API を使用しない
                File.ReadAllBytes(samplePath),
#pragma warning restore RS1035 // アナライザーに対して禁止された API を使用しない
                "PietPlusPlus");
        var source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("dot.appp")]
                public static partial void RunDot();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/dot.appp.piet.txt", transformed),
            CancellationToken: CancellationToken);

        var generatedTrees = driver.GetRunResult().GeneratedTrees;
        var generatedSource = generatedTrees.Length > 0 ? string.Concat(generatedTrees.Select(t => t.ToString())) : "(no source generated)";
        var errorCount = 0;
        foreach (var d in diagnostics)
            if (d.Severity == DiagnosticSeverity.Error)
                errorCount++;

        await Assert.That(errorCount)
            .IsEqualTo(0)
            .Because($"Diagnostics: {string.Join(", ", diagnostics.Select(d => $"[{d.Id}: {d.GetMessage()}]"))}\nGenerated:\n{generatedSource}");

        var hasPietPlusPlus = generatedSource.IndexOf("PietPlusPlus", StringComparison.Ordinal) >= 0;
        if (!hasPietPlusPlus) throw new AssertionException($"Expected PietPlusPlusRuntime usage, but got:\n{generatedSource}");
    }

    [Test]
    public async Task Generator_WithInputOutputSampleAndNoInputMechanism_ReportsDiagnostic(CancellationToken CancellationToken)
    {
        const string logicalPath = "input-output.png";
        var samplePath = FindFileInRepository("samples", "Generator.UseConsole", "samples", logicalPath);
        var transformed = MakeTransformedText(logicalPath,
#pragma warning disable RS1035 // アナライザーに対して禁止された API を使用しない
            File.ReadAllBytes(samplePath)
#pragma warning restore RS1035 // アナライザーに対して禁止された API を使用しない
        );
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input-output.png")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/input-output.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0008")
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithLoggerParameter_LogsExecution(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public class FakeLogger : Microsoft.Extensions.Logging.ILogger
            {
                public System.Collections.Generic.List<string> Logs = new System.Collections.Generic.List<string>();
                public System.IDisposable BeginScope<TState>(TState state) => null!;
                public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
                public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, System.Exception exception, System.Func<TState, System.Exception, string> formatter)
                {
                    Logs.Add(formatter(state, exception));
                }
            }

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("data:text/ascii-piet;codel-size=1,nqiaecfbknmeRtakcsqimemerTcnjlvutqiavtFsvubntqcslnqBbjemu   udjiNqifu  r  tlaFvldq rrr vneVujbm  k  nmsRsnadv a vfkqSkdceumbmuqcrVqesqfnbsrvtjUnfcltltdljceMkcltuemnbfnkB")]
                public partial string Run(FakeLogger logger, System.Threading.CancellationToken ct);
            }
            """;

        var transformed = MakeTransformedText("program.png", TwoPixelOutputPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/program.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);


            var runResult = driver.GetRunResult();
            await AssertNoErrors(runResult.Diagnostics, CancellationToken: CancellationToken);

            var asm = await Emit(outputCompilation, CancellationToken);
            var t = asm.GetType("Demo.Sample")!;
            var instance = Activator.CreateInstance(t)!;
            var typelogger = asm.GetType("Demo.FakeLogger");
            Assert.NotNull(typelogger);
            var logger = Activator.CreateInstance(typelogger);
            Assert.NotNull(logger);
            var logs = typelogger.GetField("Logs")?.GetValue(logger) as List<string>;
            Assert.NotNull(logs);

            var m = t.GetMethod("Run");
            Assert.NotNull(m);
            var result = m.Invoke(instance, [logger, CancellationToken]) as string;
            LogWriteLine($"result: {result}");
            await Assert.That(logs)
                .IsNotEmpty()
                .Because("No logs were captured.");
            LogWriteLine($"logs: {string.Join("\n", logs)}");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithLoggerPrimaryConstructor_LogsExecution(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public class FakeLogger : Microsoft.Extensions.Logging.ILogger
            {
                public System.Collections.Generic.List<string> Logs = new System.Collections.Generic.List<string>();
                public System.IDisposable BeginScope<TState>(TState state) => null!;
                public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
                public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, System.Exception exception, System.Func<TState, System.Exception, string> formatter)
                {
                    Logs.Add(formatter(state, exception));
                }
            }

            public partial class Sample(FakeLogger logger)
            {
                [Esolang.Piet.GeneratePietMethod("data:text/ascii-piet;codel-size=1,nqiaecfbknmeRtakcsqimemerTcnjlvutqiavtFsvubntqcslnqBbjemu   udjiNqifu  r  tlaFvldq rrr vneVujbm  k  nmsRsnadv a vfkqSkdceumbmuqcrVqesqfnbsrvtjUnfcltltdljceMkcltuemnbfnkB")]
                public partial string Run(System.Threading.CancellationToken ct);
            }
            """;

        var transformed = MakeTransformedText("program.png", TwoPixelOutputPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/program.png.piet.txt", transformed),
            CancellationToken: CancellationToken);

        try
        {
            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);


            var runResult = driver.GetRunResult();

            await AssertNoErrors(runResult.Diagnostics, CancellationToken: CancellationToken);

            var asm = await Emit(outputCompilation, CancellationToken);
            var t = asm.GetType("Demo.Sample")!;
            var typelogger = asm.GetType("Demo.FakeLogger");
            Assert.NotNull(typelogger);
            var logger = Activator.CreateInstance(typelogger);
            Assert.NotNull(logger);
            var logs = typelogger.GetField("Logs")?.GetValue(logger) as List<string>;
            Assert.NotNull(logs);
            var instance = Activator.CreateInstance(t, [logger]);
            Assert.NotNull(instance);

            var m = t.GetMethod("Run");
            Assert.NotNull(m);
            var reuslt = m.Invoke(instance, [CancellationToken]) as string;
            Assert.NotNull(reuslt);
            LogWriteLine($"result: {reuslt}");
            await Assert.That(logs)
                .IsNotEmpty()
                .Because("No logs were captured.");
            LogWriteLine($"logs: {string.Join("\n", logs)}");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }



    async Task<Assembly> Emit(Compilation compilation, CancellationToken cancellationToken)
    {
        using var ms = new MemoryStream();
        var result = compilation.Emit(ms, cancellationToken: cancellationToken);
        await Assert.That(result.Success)
            .IsTrue()
            .Because("Compilation emit failed");
        ms.Seek(0, SeekOrigin.Begin);

#if NET
        var ctx = new System.Runtime.Loader.AssemblyLoadContext(nameof(MethodGeneratorTests), isCollectible: true);
        return ctx.LoadFromStream(ms);
#else
#pragma warning disable RS1035 // アナライザーに対して禁止された API を使用しない
        return System.Reflection.Assembly.Load(ms.ToArray());
#pragma warning restore RS1035 // アナライザーに対して禁止された API を使用しない
#endif
    }
    GeneratorDriver RunGeneratorsAndUpdateCompilation(
        string source,
        out Compilation outputCompilation,
        out ImmutableArray<Diagnostic> diagnostics,
        AdditionalText additionalTexts,
        LanguageVersion? languageVersion = null,
        CancellationToken CancellationToken = default)
        => RunGeneratorsAndUpdateCompilation(
            source,
            out outputCompilation,
            out diagnostics,
            [additionalTexts],
            languageVersion,
            CancellationToken);
    GeneratorDriver RunGeneratorsAndUpdateCompilation(
        string source,
        out Compilation outputCompilation,
        out ImmutableArray<Diagnostic> diagnostics,
        AdditionalText[]? additionalTexts = null,
        LanguageVersion? languageVersion = null,
        CancellationToken CancellationToken = default)
        => RunGeneratorsAndUpdateCompilationWithLanguageVersion(
            source,
            out outputCompilation,
            out diagnostics,
            languageVersion ?? LanguageVersion.CSharp12,
            additionalTexts ?? [],
            CancellationToken);

    GeneratorDriver RunGeneratorsAndUpdateCompilationWithLanguageVersion(
        string source,
        out Compilation outputCompilation,
        out ImmutableArray<Diagnostic> diagnostics,
        LanguageVersion languageVersion,
        AdditionalText[] additionalTexts,
        CancellationToken CancellationToken)
    {
        var parseOptions = new CSharpParseOptions(languageVersion);
        var syntaxTree = CSharpSyntaxTree.ParseText(source, parseOptions, cancellationToken: CancellationToken);
        var inputCompilation = baseCompilation.AddSyntaxTrees(syntaxTree);

        var sourceGenerator = new MethodGenerator().AsSourceGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create([sourceGenerator], additionalTexts, parseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(inputCompilation, out outputCompilation, out diagnostics, CancellationToken);
        return driver;
    }

    sealed class TestAdditionalText(string path, string? content) : AdditionalText
    {
        readonly SourceText? sourceText = content is null ? null : SourceText.From(content, Encoding.UTF8);

        public override string Path { get; } = path;

        public override SourceText? GetText(CancellationToken cancellationToken = default) => sourceText;
    }

    static string FindFileInRepository(params string[] relativeParts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, Path.Combine(relativeParts));
#pragma warning disable RS1035 // アナライザーに対して禁止された API を使用しない
            if (File.Exists(candidate))
                return candidate;
#pragma warning restore RS1035 // アナライザーに対して禁止された API を使用しない

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not find file in repository: {Path.Combine(relativeParts)}");
    }

    [Test]
    public async Task Generator_WithCodelSizeAttribute_OverridesAdditionalFile(CancellationToken CancellationToken)
    {
        // 追加ファイルはPIET_CODEL_SIZE=1だが、属性で3を指定した場合は3が優先される
        const string source =
"""
namespace Demo;

public partial class Sample
{
    [Esolang.Piet.GeneratePietMethod("program.png", codelSize: 2)]
    public static partial void Run();
}
""";
        // 追加ファイルにはCodelSize=1を埋め込む
        var transformed = "// PIET_IMAGE_PATH=program.png\n// PIET_CODEL_SIZE=1\n" + Convert.ToBase64String(MinimalLightRed2x2Png);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/program.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            await Assert.That(runResult.Diagnostics)
                .IsEmpty()
                .Because(string.Join("\n", runResult.Diagnostics.Select(static x => x.ToString())));
            // 生成コードにcodelSize=2が反映されているか（例: 配列長やコメント等で判定）
            var generated = runResult.GeneratedTrees.Select(t => t.GetText(CancellationToken).ToString()).FirstOrDefault(x => x.Contains("partial void Run"));
            await Assert.That(generated)
                .IsNotNull()
                .Because("Method not generated");
            await Assert.That(generated)
                .Contains("codelSize: 2")
                .Because("codelSize=2 not reflected in generated code");
            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithCodelSizeFromAdditionalFile_UsedWhenNoAttribute(CancellationToken CancellationToken)
    {
        // 属性でcodelSize指定なし、追加ファイルPIET_CODEL_SIZE=2の場合は2が使われる
        const string source =
"""
namespace Demo;

public partial class Sample
{
    [Esolang.Piet.GeneratePietMethod("program.png")]
    public static partial void Run();
}
""";
        var transformed = "// PIET_IMAGE_PATH=program.png\n// PIET_CODEL_SIZE=2\n" + Convert.ToBase64String(MinimalLightRed2x2Png);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/program.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            await Assert.That(runResult.Diagnostics)
                .IsEmpty()
                .Because(string.Join("\n", runResult.Diagnostics.Select(static x => x.ToString())));
            var generated = runResult.GeneratedTrees.Select(t => t.GetText(CancellationToken).ToString()).FirstOrDefault(x => x.Contains("partial void Run"));
            await Assert.That(generated)
                .IsNotNull()
                .Because("Method not generated");
            await Assert.That(generated)
                .Contains("codelSize: 2")
                .Because("codelSize=2 not reflected in generated code");
            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithInlineAsciiPiet_UsedAttribute(CancellationToken CancellationToken)
    {
        // 属性でcodelSize指定なし、追加ファイルPIET_CODEL_SIZE=2の場合は2が使われる
        const string source =
"""
namespace Demo;

public partial class Sample
{
    [Esolang.Piet.GeneratePietMethod("data:text/ascii-piet;codel-size=1,l_ C")]
    public static partial void Run();
}
""";
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            await Assert.That(runResult.Diagnostics)
                .IsEmpty()
                .Because(string.Join("\n", runResult.Diagnostics.Select(static x => x.ToString())));
            var generated = runResult.GeneratedTrees.Select(t => t.GetText(CancellationToken).ToString()).FirstOrDefault(x => x.Contains("partial void Run"));
            await Assert.That(generated)
                .IsNotNull()
                .Because("Method not generated");
            await Assert.That(generated)
                .Contains("codelSize: 1")
                .Because("codelSize=1 not reflected in generated code");
            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithInlineAsciiPietBase64DataUri_UsedAttribute(CancellationToken CancellationToken)
    {
        const string source =
"""
namespace Demo;

public partial class Sample
{
    [Esolang.Piet.GeneratePietMethod("data:text/ascii-piet;codel-size=1;base64,bF8gQw==")]
    public static partial void Run();
}
""";

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            await Assert.That(runResult.Diagnostics)
                .IsEmpty()
                .Because(string.Join("\n", runResult.Diagnostics.Select(static x => x.ToString())));

            var generated = runResult.GeneratedTrees.Select(t => t.GetText(CancellationToken).ToString()).FirstOrDefault(x => x.Contains("partial void Run"));
            await Assert.That(generated)
                .IsNotNull()
                .Because("Method not generated");
            await Assert.That(generated)
                .Contains("codelSize: 1")
                .Because("codelSize=1 not reflected in generated code");
            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithInlineAsciiPietInvalidCodelSize_FallsBackToDefault(CancellationToken CancellationToken)
    {
        const string source =
"""
namespace Demo;

public partial class Sample
{
    [Esolang.Piet.GeneratePietMethod("data:text/ascii-piet;codel-size=abc,l_ C")]
    public static partial void Run();
}
""";

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            // The invalid value still falls back to the default, but
            // it is no longer silent: PT0015 warns about it, and it
            // is the only diagnostic.
            var warning = runResult.Diagnostics.Single();
            await Assert.That(warning.Id).IsEqualTo("PT0015");
            await Assert.That(warning.Severity).IsEqualTo(DiagnosticSeverity.Warning);

            var generated = runResult.GeneratedTrees.Select(t => t.GetText(CancellationToken).ToString()).FirstOrDefault(x => x.Contains("partial void Run"));
            await Assert.That(generated)
                .IsNotNull()
                .Because("Method not generated");
            await Assert.That(generated)
                .Contains("codelSize: 1")
                .Because("codelSize fallback to default(1) was not reflected in generated code");
            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithInlineDataUriMissingPayloadSeparator_ReportsInvalidDataUrl(CancellationToken CancellationToken)
    {
        const string source =
"""
namespace Demo;

public partial class Sample
{
    [Esolang.Piet.GeneratePietMethod("data:text/ascii-piet;codel-size=1")]
    public static partial void Run();
}
""";

        var driver = RunGeneratorsAndUpdateCompilation(source, out _, out _, CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(r => r.Diagnostics).ToImmutableArray();

        // A data URL without the ',' separator is malformed, not a
        // missing file: PT0014 (Error), and no misleading PT0005.
        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0014" && x.Severity == DiagnosticSeverity.Error)
            .Because(string.Join("\n", generatorDiagnostics.Select(static x => x.ToString())));
        await Assert.That(generatorDiagnostics).DoesNotContain(static x => x.Id == "PT0005");
        await Assert.That(runResult.GeneratedTrees)
            .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("throw new global::System.NotImplementedException(\"PT0014"))
            .Because("Expected throw for PT0014 was not generated.");
    }

    [Test]
    public async Task Generator_WithInvalidImagePath_GeneratesThrowingMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(source, out _, out _, CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();

        // PT0001 が出る
        var generatorDiagnostics = runResult.Results.SelectMany(r => r.Diagnostics).ToImmutableArray();
        await Assert.That(generatorDiagnostics).Contains(x => x.Id == "PT0001");

        // 生成コードに throw が含まれる
        await Assert.That(runResult.GeneratedTrees)
            .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("throw new global::System.NotImplementedException(\"PT0001"))
            .Because("Expected throw for PT0001 was not generated.");
    }

    [Test]
    public async Task Generator_WithMissingImageFile_GeneratesThrowingMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("missing.png")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(source, out _, out _, CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();

        var generatorDiagnostics = runResult.Results.SelectMany(r => r.Diagnostics).ToImmutableArray();
        await Assert.That(generatorDiagnostics).Contains(static x => x.Id == "PT0005");

        await Assert.That(runResult.GeneratedTrees)
            .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("throw new global::System.NotImplementedException(\"PT0005"))
            .Because("Expected throw for PT0005 was not generated.");
    }

    [Test]
    public async Task Generator_WithInvalidImageFormat_GeneratesThrowingMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("invalid.png")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("invalid.png", null),
            CancellationToken: CancellationToken);

        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics).Contains(static x => x.Id == "PT0006");

        await Assert.That(runResult.GeneratedTrees)
            .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("throw new global::System.NotImplementedException(\"PT0006"))
            .Because("Expected throw for PT0006 was not generated.");
    }

    [Test]
    public async Task Generator_WithOutputImage_AndNoOutputMechanism_GeneratesThrowingMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("output.png")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/output.png.piet.txt",
                MakeTransformedText("output.png", TwoPixelOutputPng)),
            CancellationToken: CancellationToken);

        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics).Contains(static x => x.Id == "PT0007");

        await Assert.That(runResult.GeneratedTrees)
            .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("ThrowRequiredOutput"))
            .Because("Expected throw for PT0007 was not generated.");
    }

    [Test]
    public async Task Generator_WithInputImage_AndNoInputMechanism_GeneratesThrowingMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input.png")]
                public partial void Run();
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/input.png.piet.txt",
                MakeTransformedText("input.png", TwoPixelInputPng)),
            CancellationToken: CancellationToken);

        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics).Contains(static x => x.Id == "PT0008");

        await Assert.That(runResult.GeneratedTrees)
            .Contains(tree => tree.GetText(CancellationToken).ToString().Contains("ThrowRequiredInput"))
            .Because("Expected throw for PT0008 was not generated.");
    }

    [Test]
    public async Task Generator_WithTaskReturnAndTextWriterParameter_GeneratesCorrectMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Threading.Tasks.Task Run(System.IO.TextWriter output);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt",
                MakeTransformedText("samples/hello-world.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id == "PT0011")
                .Because("PT0011 should not be reported for Task return + TextWriter parameter.");


        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithTaskReturnAndPipeWriterParameter_GeneratesCorrectMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Threading.Tasks.Task Run(System.IO.Pipelines.PipeWriter output);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt",
                MakeTransformedText("samples/hello-world.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id == "PT0011")
                .Because("PT0011 should not be reported for Task return + PipeWriter parameter.");


        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithValueTaskReturnAndTextWriterParameter_GeneratesCorrectMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Threading.Tasks.ValueTask Run(System.IO.TextWriter output);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt",
                MakeTransformedText("samples/hello-world.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id == "PT0011")
                .Because("PT0011 should not be reported for ValueTask return + TextWriter parameter.");


        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithValueTaskReturnAndPipeWriterParameter_GeneratesCorrectMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Threading.Tasks.ValueTask Run(System.IO.Pipelines.PipeWriter output);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt",
                MakeTransformedText("samples/hello-world.png", MinimalLightRedPng)),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id == "PT0011")
                .Because("PT0011 should not be reported for ValueTask return + PipeWriter parameter.");


        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    static async Task AssertNoErrors(ImmutableArray<Diagnostic> diagnostics, Compilation? compilation = null, CancellationToken CancellationToken = default)
    {
        var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        var errorDetails = string.Join("; ", errors.Select(e => $"{e.Id}: {e.GetMessage()}"));
        await Assert.That(errors).IsEmpty().Because($"{errors.Length} error(s) in generator output: [{errorDetails}]");
        var errors2 = compilation?.GetDiagnostics(CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        await Assert.That(errors2 ?? []).IsEmpty().Because($"{errors2?.Length ?? 0} error(s) in compilation");
    }

    // -----------------------------------------------------------------------
    // int / Task<int> / ValueTask<int> + TextWriter / PipeWriter の組み合わせ
    // -----------------------------------------------------------------------

    [Test]
    public async Task Generator_WithIntReturnAndTextWriterParameter_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial int Run(System.IO.TextWriter output);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);

        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id == "PT0011")
                .Because("PT0011 should not be reported for int return + TextWriter parameter.");


        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithIntReturnAndPipeWriterParameter_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial int Run(System.IO.Pipelines.PipeWriter output);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id == "PT0011")
                .Because("PT0011 should not be reported for int return + PipeWriter parameter.");


        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithTaskIntReturnAndTextWriterParameter_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Threading.Tasks.Task<int> Run(System.IO.TextWriter output);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id == "PT0011")
                .Because("PT0011 should not be reported for Task<int> return + TextWriter parameter.");

        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithTaskIntReturnAndPipeWriterParameter_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Threading.Tasks.Task<int> Run(System.IO.Pipelines.PipeWriter output);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id == "PT0011")
                .Because("PT0011 should not be reported for Task<int> return + PipeWriter parameter.");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithValueTaskIntReturnAndTextWriterParameter_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Threading.Tasks.ValueTask<int> Run(System.IO.TextWriter output);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id == "PT0011")
                .Because("PT0011 should not be reported for ValueTask<int> return + TextWriter parameter.");


        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithValueTaskIntReturnAndPipeWriterParameter_GeneratesMethod(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Threading.Tasks.ValueTask<int> Run(System.IO.Pipelines.PipeWriter output);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        try
        {
            var runResult = driver.GetRunResult();
            var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);

            await Assert.That(generatorDiagnostics)
                .DoesNotContain(static x => x.Id == "PT0011")
                .Because("PT0011 should not be reported for ValueTask<int> return + PipeWriter parameter.");
        }
        catch (Exception e) when (e is AssertionException or TargetInvocationException)
        {
            LogDiagnostics(diagnostics, outputCompilation, CancellationToken);
            throw;
        }
    }

    [Test]
    public async Task Generator_WithStringReturnAndPipeWriterParameter_ReportsReturnOutputConflictDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial string Run(System.IO.Pipelines.PipeWriter output);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0011")
            .Because("PT0011 should be reported for string return + PipeWriter parameter.");
    }

    [Test]
    public async Task Generator_WithIEnumerableByteReturnAndTextWriterParameter_ReportsReturnOutputConflictDiagnostic(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("hello-world.png")]
                public partial System.Collections.Generic.IEnumerable<byte> Run(System.IO.TextWriter output);
            }
            """;

        var transformed = MakeTransformedText("samples/hello-world.png", MinimalLightRedPng);
        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out _,
            out _,
            new TestAdditionalText("obj/hello-world.png.piet.txt", transformed),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatorDiagnostics = runResult.Results.SelectMany(static r => r.Diagnostics).ToImmutableArray();

        await Assert.That(generatorDiagnostics)
            .Contains(static x => x.Id == "PT0011")
            .Because("PT0011 should be reported for IEnumerable<byte> return + TextWriter parameter.");
    }

    // -----------------------------------------------------------------------
    // Coverage: Piet++ runtime templates, diagnostics, path resolution,
    // data URLs, and header parsing edge cases.
    // -----------------------------------------------------------------------

    (ImmutableArray<Diagnostic> Diagnostics, string Generated, Compilation Output) RunCoverage(
        string source, CancellationToken CancellationToken, params AdditionalText[] additionalTexts)
    {
        var driver = RunGeneratorsAndUpdateCompilation(
            source, out var outputCompilation, out _, additionalTexts,
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var diagnostics = runResult.Results
            .SelectMany(static r => r.Diagnostics).ToImmutableArray();
        // Normalize line endings: the generator appends with
        // AppendLine, so generated text is CRLF on Windows and LF
        // elsewhere; fragment assertions should not care.
        var generated = string.Concat(
            runResult.GeneratedTrees.Select(static t => t.ToString()))
            .Replace("\r\n", "\n");
        return (diagnostics, generated, outputCompilation);
    }

    static string SampleSource(string methodDeclaration, string imagePath = "program.png") => $$"""
        namespace Demo;

        public partial class Sample
        {
            [Esolang.Piet.GeneratePietMethod("{{imagePath}}")]
            {{methodDeclaration}}
        }
        """;

    TestAdditionalText ProgramPngText() => new(
        "obj/program.png.piet.txt",
        MakeTransformedText("program.png", MinimalLightRedPng));

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_PietPlusPlus_AllReturnKinds_GeneratesRuntimes(CancellationToken CancellationToken)
    {
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("dot.appp")]
                public partial void RunSync();

                [Esolang.Piet.GeneratePietMethod("dot.appp")]
                public partial System.Threading.Tasks.Task<string> RunAsync();

                [Esolang.Piet.GeneratePietMethod("dot.appp")]
                public partial System.Collections.Generic.IEnumerable<byte> RunEnumerable();

                [Esolang.Piet.GeneratePietMethod("dot.appp")]
                public partial System.Collections.Generic.IAsyncEnumerable<byte> RunAsyncEnumerable(System.Threading.CancellationToken ct = default);
            }
            """;
        var transformed = MakeTransformedText(
            "dot.appp", Encoding.ASCII.GetBytes("~|"), "PietPlusPlus");

        var (diagnostics, generated, output) = RunCoverage(
            source, CancellationToken,
            new TestAdditionalText("obj/dot.appp.piet.txt", transformed));

        await AssertNoErrors(diagnostics, output, CancellationToken);
        await Assert.That(generated).Contains("PietPlusPlusRuntime");
        await Assert.That(generated).Contains("ExecuteEnumerable");
        await Assert.That(generated).Contains("ExecuteAsyncEnumerable");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_AsyncNoInput_InputProgram_ReportsRequiredInput(CancellationToken CancellationToken)
    {
        var source = SampleSource(
            "public partial System.Threading.Tasks.Task<string> Run();", "input.png");
        var transformed = MakeTransformedText("input.png", TwoPixelInputPng);

        var (diagnostics, generated, _) = RunCoverage(
            source, CancellationToken,
            new TestAdditionalText("obj/input.png.piet.txt", transformed));

        await Assert.That(diagnostics).Contains(static x => x.Id == "PT0008");
        await Assert.That(generated).Contains("PT0008");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_ContainingTypeKinds_GenerateMatchingKeyword(CancellationToken CancellationToken)
    {
        (string TypeDeclaration, string Expected)[] cases =
        [
            ("public partial struct Sample", "partial struct Sample"),
            ("public partial record struct Sample", "partial record struct Sample"),
            ("public partial interface Sample", "partial interface Sample"),
            // readonly / ref are part of the type kind: a generated
            // partial declaration that omits them does not merge with
            // the user's declaration (kind mismatch), so they must be
            // copied like record is. (ref record struct is not legal
            // C#, so there is no such combination to copy.)
            ("public readonly partial struct Sample", "readonly partial struct Sample"),
            ("public ref partial struct Sample", "ref partial struct Sample"),
            ("public readonly ref partial struct Sample", "readonly ref partial struct Sample"),
            ("public readonly partial record struct Sample", "readonly partial record struct Sample"),
        ];
        foreach (var (typeDeclaration, expected) in cases)
        {
            var source = $$"""
                namespace Demo;

                {{typeDeclaration}}
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public partial string Run();
                }
                """;
            var (diagnostics, generated, output) = RunCoverage(
                source, CancellationToken, ProgramPngText());

            await Assert.That(diagnostics
                    .Where(static d => d.Severity == DiagnosticSeverity.Error))
                .IsEmpty()
                .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
            await Assert.That(generated).Contains(expected);
            // The generated partial declaration must merge with the
            // user's, i.e. the whole compilation must be error-free.
            // The interface case is exempt: its generated method is a
            // default interface implementation, which the net472
            // reference assemblies used for the net48 target reject (CS8701)
            // regardless of the declaration kind.
            if (!expected.Contains("interface"))
            {
                await AssertNoErrors([], output, CancellationToken);
            }
        }

        // The error stub (here: image file not found, PT0005) is also
        // a partial declaration of the containing type, so it must
        // copy readonly / ref too or it will not merge either.
        foreach (var (typeDeclaration, expected) in cases)
        {
            var source = $$"""
                namespace Demo;

                {{typeDeclaration}}
                {
                    [Esolang.Piet.GeneratePietMethod("missing.png")]
                    public partial string Run();
                }
                """;
            var (diagnostics, generated, output) = RunCoverage(
                source, CancellationToken);

            await Assert.That(diagnostics).Contains(static x => x.Id == "PT0005")
                .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
            await Assert.That(generated).Contains(expected);
            if (!expected.Contains("interface"))
            {
                await AssertNoErrors([], output, CancellationToken);
            }
        }
    }

    // A generic or nested containing type must be repeated in full
    // (type parameter list, variance, and every outer type) in the
    // generated partial declaration, or the generated part declares
    // a different type and the partial method has no implementation
    // (CS8795/CS0759) with no Piet diagnostic at all. Constraints
    // are not repeated: unlike partial methods, a partial type
    // carries its constraints on one part only, so the generated
    // part merges without them.
    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_GenericAndNestedContainingTypes_GeneratedPartMerges(CancellationToken CancellationToken)
    {
        (string Source, string[] Expected)[] cases =
        [
            // Generic containing type, with constraints.
            ("""
            namespace Demo;

            public partial class Sample<T> where T : class, new()
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """, ["partial class Sample<T>\n"]),
            // Keyword type parameter name, constrained by another
            // type parameter.
            ("""
            namespace Demo;

            public partial class Sample<T, @class> where T : @class where @class : class
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """, ["partial class Sample<T, @class>\n"]),
            // Keyword containing type name.
            ("""
            namespace Demo;

            public partial class @class<T>
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """, ["partial class @class<T>\n"]),
            // Nested type.
            ("""
            namespace Demo;

            public partial class Outer
            {
                public partial class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial string Run();
                }
            }
            """, ["partial class Outer\n", "partial class Inner\n"]),
            // A non-generic type nested in a generic type declares
            // no type parameters of its own (arity 0), so the inner
            // part must not get an empty "<>" list.
            ("""
            namespace Demo;

            public partial class Outer<T> where T : class
            {
                public partial class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial string Run();
                }
            }
            """, ["partial class Outer<T>\n", "partial class Inner\n"]),
            // Generic inner type in a generic outer type, with a
            // constraint on the inner type parameter.
            ("""
            namespace Demo;

            public partial class Outer<T>
            {
                public partial class Inner<U> where U : struct
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial string Run();
                }
            }
            """, ["partial class Outer<T>\n", "partial class Inner<U>\n"]),
            // Three levels, generic in the middle.
            ("""
            namespace Demo;

            public partial class Outer
            {
                public partial class Middle<T>
                {
                    public partial class Inner
                    {
                        [Esolang.Piet.GeneratePietMethod("program.png")]
                        public static partial string Run();
                    }
                }
            }
            """, ["partial class Outer\n", "partial class Middle<T>\n", "partial class Inner\n"]),
            // Generic record struct without a primary constructor.
            ("""
            namespace Demo;

            public partial record struct Sample<T> where T : struct
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """, ["partial record struct Sample<T>\n"]),
#if NET
            // Generic record struct with a primary constructor: the
            // generated part repeats neither the parameter list nor
            // the constraint. NET only: a primary-constructor
            // record needs IsExternalInit, which the net472
            // reference assemblies lack (CS0518).
            ("""
            namespace Demo;

            public partial record struct Sample<T>(T Value) where T : struct
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """, ["partial record struct Sample<T>\n"]),
#endif
            // Generic readonly ref struct.
            ("""
            namespace Demo;

            public readonly ref partial struct Sample<T> where T : unmanaged
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """, ["readonly ref partial struct Sample<T>\n"]),
            // Global namespace, generic and nested.
            ("""
            public partial class Outer<T>
            {
                public partial class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial string Run();
                }
            }
            """, ["partial class Outer<T>\n", "partial class Inner\n"]),
            // Keyword namespace segment.
            ("""
            namespace Demo.@class;

            public partial class Outer<T>
            {
                public partial class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial string Run();
                }
            }
            """, ["namespace Demo.@class {", "partial class Outer<T>\n", "partial class Inner\n"]),
            // static is not copied either; the generated part
            // merges without it.
            ("""
            namespace Demo;

            public static partial class Sample<T>
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """, ["partial class Sample<T>\n"]),
            // abstract / sealed are not copied; the generated part
            // merges without them.
            ("""
            namespace Demo;

            public abstract partial class Outer<T>
            {
                public sealed partial class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial string Run();
                }
            }
            """, ["partial class Outer<T>\n", "partial class Inner\n"]),
            // unsafe is not copied on the success path: the
            // generated async body would fail with CS4004 inside an
            // unsafe type, and supported signatures never name
            // pointer types.
            ("""
            namespace Demo;

            public unsafe partial class Sample<T>
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial System.Threading.Tasks.Task<string> Run();
            }
            """, ["partial class Sample<T>\n"]),
            // Generic containing type with a base list: the base
            // list is not repeated either.
            ("""
            namespace Demo;

            public partial class Sample<T> : System.Collections.Generic.List<T>
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """, ["partial class Sample<T>\n"]),
            // Struct nested in a generic type.
            ("""
            namespace Demo;

            public partial class Outer<T>
            {
                public partial struct Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial string Run();
                }
            }
            """, ["partial class Outer<T>\n", "partial struct Inner\n"]),
            // Generic record class without a primary constructor;
            // the generated part is the short "partial record" form
            // and merges with "partial record class" too.
            ("""
            namespace Demo;

            public partial record class Sample<T>
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """, ["partial record Sample<T>\n"]),
#if NET
            // Generic record class with a primary constructor
            // (NET only, IsExternalInit as above).
            ("""
            namespace Demo;

            public partial record class Sample<T>(T Value)
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """, ["partial record Sample<T>\n"]),
            // Generic readonly record struct.
            ("""
            namespace Demo;

            public readonly partial record struct Sample<T>(T Value)
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """, ["readonly partial record struct Sample<T>\n"]),
#endif
            // Generic ref struct (not readonly).
            ("""
            namespace Demo;

            public ref partial struct Sample<T>
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """, ["ref partial struct Sample<T>\n"]),
            // Contextual-keyword containing type name.
            ("""
            namespace Demo;

            public partial class @file<T>
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """, ["partial class @file<T>\n"]),
            // Nested namespace declaration form.
            ("""
            namespace Demo
            {
                namespace Inner
                {
                    public partial class Sample<T>
                    {
                        [Esolang.Piet.GeneratePietMethod("program.png")]
                        public static partial string Run();
                    }
                }
            }
            """, ["namespace Demo.Inner {", "partial class Sample<T>\n"]),
            // Class nested in a generic interface. (A variant
            // interface cannot contain type declarations at all,
            // CS8427, so variance only applies to the innermost
            // type, covered by the interface case below.)
            ("""
            namespace Demo;

            public partial interface Outer<T>
            {
                public partial class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial string Run();
                }
            }
            """, ["partial interface Outer<T>\n", "partial class Inner\n"]),
            // Same-named nested types under different outers, and
            // same-named types differing only in arity, coexisting
            // in one compilation.
            ("""
            namespace Demo;

            public partial class Outer1
            {
                public partial class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial string Run();
                }
            }

            public partial class Outer2<T>
            {
                public partial class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial string Run();
                }
            }

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }

            public partial class Sample<T>
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """, ["partial class Outer1\n", "partial class Outer2<T>\n", "partial class Sample\n", "partial class Sample<T>\n"]),
        ];
        foreach (var (source, expected) in cases)
        {
            var (diagnostics, generated, output) = RunCoverage(
                source, CancellationToken, ProgramPngText());

            await Assert.That(diagnostics
                    .Where(static d => d.Severity == DiagnosticSeverity.Error))
                .IsEmpty()
                .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
            foreach (var fragment in expected)
            {
                await Assert.That(generated).Contains(fragment);
            }
            // The generated partial declaration must merge with the
            // user's, i.e. the whole compilation must be error-free
            // (no CS8795/CS0759 from a mismatched containing type).
            await AssertNoErrors([], output, CancellationToken);
        }

        // Variance modifiers are part of an interface declaration
        // and must agree across partial parts (CS1067), so they are
        // copied. The generated method is a default interface
        // implementation, which the net472 reference assemblies
        // used for the net48 target reject (CS8701) regardless, so
        // only the containing-type errors are asserted absent here.
        const string interfaceSource = """
            namespace Demo;

            public partial interface Sample<out T, in U>
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """;
        var (interfaceDiagnostics, interfaceGenerated, interfaceOutput) = RunCoverage(
            interfaceSource, CancellationToken, ProgramPngText());
        await Assert.That(interfaceDiagnostics
                .Where(static d => d.Severity == DiagnosticSeverity.Error))
            .IsEmpty()
            .Because(string.Join("\n", interfaceDiagnostics.Select(static d => d.ToString())));
        await Assert.That(interfaceGenerated).Contains("partial interface Sample<out T, in U>\n");
        await Assert.That(interfaceOutput.GetDiagnostics(CancellationToken)
                .Where(static d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS8701"))
            .IsEmpty()
            .Because(string.Join("\n", interfaceOutput.GetDiagnostics(CancellationToken)
                .Select(static d => d.ToString())));
    }

    // The error stub is also a partial declaration of the containing
    // type, so it must repeat the generic/nested containing chain
    // too, or the stub lands in a different type and the compiler
    // adds CS8795/CS0759 on top of the Piet diagnostic. A generic
    // method inside a generic containing type generates its
    // implementation in the same repeated chain.
    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_GenericAndNestedContainingTypes_ErrorStubAndGenericMethodMerge(CancellationToken CancellationToken)
    {
        // Missing image (PT0005) in a generic containing type.
        const string missingImageSource = """
            namespace Demo;

            public partial class Sample<T> where T : class
            {
                [Esolang.Piet.GeneratePietMethod("missing.png")]
                public static partial string Run();
            }
            """;
        var (diagnostics, generated, output) = RunCoverage(
            missingImageSource, CancellationToken);
        await Assert.That(diagnostics).Contains(static x => x.Id == "PT0005")
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(generated).Contains("partial class Sample<T>\n");
        await AssertNoErrors([], output, CancellationToken);

        // Generic method nested in a generic outer type: the
        // implementation must land in the nested type and repeat
        // both the containing chain and the method's own type
        // parameters and constraints.
        const string genericMethodSource = """
            namespace Demo;

            public partial class Outer<T>
            {
                public partial class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial void Run<U>() where U : class;
                }
            }
            """;
        (diagnostics, generated, output) = RunCoverage(
            genericMethodSource, CancellationToken, ProgramPngText());
        await Assert.That(diagnostics)
            .IsEmpty()
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(generated).Contains("partial class Outer<T>\n");
        await Assert.That(generated).Contains("partial class Inner\n");
        await Assert.That(generated).Contains("public static partial void Run<U>() where U : class");
        await AssertNoErrors([], output, CancellationToken);

        // Unsupported pointer parameter (PT0003) in an unsafe
        // generic containing type: the stub signature names the
        // pointer type, so the stub's containing declaration must
        // copy unsafe or it fails with CS0214.
        const string unsafeSource = """
            namespace Demo;

            public unsafe partial class Sample<T>
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial void Run(int* value);
            }
            """;
        (diagnostics, generated, output) = RunCoverage(
            unsafeSource, CancellationToken, ProgramPngText());
        await Assert.That(diagnostics.Select(static x => x.Id))
            .IsEquivalentTo(["PT0003"])
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(generated).Contains("unsafe partial class Sample<T>\n");
        await AssertNoErrors([], output, CancellationToken);

        // The unsafe context may come from an outer type: the stub
        // chain copies unsafe on the outer declaration.
        const string unsafeOuterSource = """
            namespace Demo;

            public unsafe partial class Outer<T>
            {
                public partial class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial void Run(int* value);
                }
            }
            """;
        (diagnostics, generated, output) = RunCoverage(
            unsafeOuterSource, CancellationToken, ProgramPngText());
        await Assert.That(diagnostics.Select(static x => x.Id))
            .IsEquivalentTo(["PT0003"])
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(generated).Contains("unsafe partial class Outer<T>\n");
        await Assert.That(generated).Contains("partial class Inner\n");
        await AssertNoErrors([], output, CancellationToken);

        // A generic method whose constraint references the outer
        // type's type parameter: the implementation must be inside
        // the chain for the constraint to resolve.
        const string outerConstraintSource = """
            namespace Demo;

            public partial class Outer<T>
            {
                public partial class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial void Run<U>() where U : T;
                }
            }
            """;
        (diagnostics, generated, output) = RunCoverage(
            outerConstraintSource, CancellationToken, ProgramPngText());
        await Assert.That(diagnostics)
            .IsEmpty()
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(generated).Contains("public static partial void Run<U>() where U : T");
        await AssertNoErrors([], output, CancellationToken);

        // Missing image in a generic interface: the stub repeats
        // the variance. Only CS8701 (the net48 DIM limitation) may
        // appear besides PT0005.
        const string interfaceStubSource = """
            namespace Demo;

            public partial interface Sample<out T, in U>
            {
                [Esolang.Piet.GeneratePietMethod("missing.png")]
                public static partial string Run();
            }
            """;
        (diagnostics, generated, output) = RunCoverage(
            interfaceStubSource, CancellationToken);
        await Assert.That(diagnostics.Select(static x => x.Id))
            .IsEquivalentTo(["PT0005"])
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(generated).Contains("partial interface Sample<out T, in U>\n");
        await Assert.That(output.GetDiagnostics(CancellationToken)
                .Where(static d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS8701"))
            .IsEmpty()
            .Because(string.Join("\n", output.GetDiagnostics(CancellationToken)
                .Select(static d => d.ToString())));
    }

    // A containing type that is not partial, or is file-local,
    // cannot be merged with at all: the generated part would
    // conflict with it (CS0260) or declare a different type from
    // the generated file (CS8795/CS0759). Such a method reports
    // PT0018 and nothing is generated for it, instead of broken
    // code with no Piet diagnostic.
    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_NonPartialOrFileContainingType_ReportsPT0018(CancellationToken CancellationToken)
    {
        string[] sources =
        [
            // Non-partial outer type.
            """
            namespace Demo;

            public class Outer
            {
                public partial class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial string Run();
                }
            }
            """,
            // Non-partial innermost containing type.
            """
            namespace Demo;

            public partial class Outer<T>
            {
                public class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial string Run();
                }
            }
            """,
            // File-local generic containing type.
            """
            namespace Demo;

            file partial class Sample<T>
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public static partial string Run();
            }
            """,
            // File-local outer type with a nested partial type.
            """
            namespace Demo;

            file partial class Outer
            {
                public partial class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    public static partial string Run();
                }
            }
            """,
        ];
        foreach (var source in sources)
        {
            var (diagnostics, generated, output) = RunCoverage(
                source, CancellationToken, ProgramPngText());
            await Assert.That(diagnostics.Select(static x => x.Id))
                .IsEquivalentTo(["PT0018"])
                .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
            await Assert.That(generated).DoesNotContain("partial string Run()");
            // The only compiler errors left are CS8795 (the
            // partial method has no implementation part) and, for
            // a non-partial innermost type, CS0751 (a partial
            // member must be declared within a partial type),
            // which PT0018 explains; no CS0260/CS0759 from a
            // mismatched generated declaration.
            await Assert.That(output.GetDiagnostics(CancellationToken)
                    .Where(static d => d.Severity == DiagnosticSeverity.Error && d.Id is not ("CS8795" or "CS0751")))
                .IsEmpty()
                .Because(string.Join("\n", output.GetDiagnostics(CancellationToken)
                    .Select(static d => d.ToString())));
        }

        // A classic partial method (no accessibility modifier)
        // needs no implementation part, so PT0018 is the only
        // diagnostic of any kind.
        const string classicSource = """
            namespace Demo;

            public class Outer
            {
                public partial class Inner
                {
                    [Esolang.Piet.GeneratePietMethod("program.png")]
                    static partial void Run();
                }
            }
            """;
        var (classicDiagnostics, _, classicOutput) = RunCoverage(
            classicSource, CancellationToken, ProgramPngText());
        await Assert.That(classicDiagnostics.Select(static x => x.Id))
            .IsEquivalentTo(["PT0018"])
            .Because(string.Join("\n", classicDiagnostics.Select(static d => d.ToString())));
        await AssertNoErrors([], classicOutput, CancellationToken);
    }

    // Keyword names and generated-local collisions: the generated
    // declaration already escaped keyword method/parameter/containing
    // type names, but the generated body used the binder's raw names
    // as expressions (string input @using emitted a bare `using`),
    // and a user parameter or logger field named like a generated
    // local (__pietBytes and friends) collided with or was shadowed
    // by that local. Every shape below must compile with no error
    // beyond the expected Piet diagnostic on the error-stub paths.
    // The program reads a number and a character and outputs a byte,
    // so the input/output delegates and locals are all emitted.
    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_KeywordNames_Compile(CancellationToken CancellationToken)
    {
        const string ioProgram =
            "data:text/ascii-piet;base64,dGFjYWJ2RiAgICBmZkY=";
        (string Source, string? ExpectedDiagnostic)[] cases =
        [
            // Keyword namespace segment, containing type, method,
            // input, output, logger, and cancellation token names.
            ($$"""
            namespace Demo.@class;

            public partial class @event
            {
                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial void @namespace(
                    string @using,
                    System.IO.TextWriter @public,
                    Microsoft.Extensions.Logging.ILogger @private,
                    System.Threading.CancellationToken @protected);
            }
            """, null),
            // Nullable string input with a keyword name (the
            // Piet-side nullable-string normalization path).
            ($$"""
            #nullable enable
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial string Run(string? @event);

                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial string RunNonNullable(string @class);
            }
            """, null),
            // Keyword logger field.
            ($$"""
            namespace Demo;

            public partial class Sample
            {
                readonly Microsoft.Extensions.Logging.ILogger @class = null!;

                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial string Run(string input);
            }
            """, null),
            // Keyword logger primary constructor parameter.
            ($$"""
            namespace Demo;

            public partial class Sample(
                Microsoft.Extensions.Logging.ILogger @class)
            {
                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial string Run(string input);
            }
            """, null),
            // Contextual-keyword names, keyword reader/writer
            // parameters, and a keyword cancellation token on the
            // async-enumerable shape (EnumeratorCancellation).
            ($$"""
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial void @record(
                    System.IO.TextReader @in,
                    System.IO.Pipelines.PipeWriter @out);

                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial void RunPipeSync(
                    System.IO.Pipelines.PipeReader @class,
                    System.IO.TextWriter @event,
                    System.Threading.CancellationToken @namespace);

                // `await` is a contextual keyword: valid unescaped
                // in the defining declaration, but a keyword in
                // expression position inside the async generated
                // body, so it must be escaped there.
                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial System.Threading.Tasks.Task<string>
                    RunAwait(string await);

                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial System.Collections.Generic.IAsyncEnumerable<byte>
                    RunAsyncEnumerable(
                        System.IO.Pipelines.PipeReader @event,
                        System.Threading.CancellationToken @class);
            }
            """, null),
        ];
        await AssertKeywordCollisionCases(cases, CancellationToken);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_GeneratedLocalCollisions_Compile(CancellationToken CancellationToken)
    {
        const string ioProgram =
            "data:text/ascii-piet;base64,dGFjYWJ2RiAgICBmZkY=";
        (string Source, string? ExpectedDiagnostic)[] cases =
        [
            // Logger field named like the generated output local:
            // the local must not shadow the field the logger
            // expression refers to.
            ($$"""
            namespace Demo;

            public partial class Sample
            {
                readonly Microsoft.Extensions.Logging.ILogger __pietBytes = null!;

                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial string Run(string input);
            }
            """, null),
            // Parameters named like generated locals and local
            // functions, across the sync/async/enumerable shapes.
            ($$"""
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial string RunString(string __pietStringReader);

                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial void RunText(
                    string __line,
                    System.IO.TextWriter __pietTextWriter);

                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial void RunPipe(
                    System.IO.Pipelines.PipeReader __pietPipeReader,
                    System.IO.Pipelines.PipeWriter __pietPipeWriter);

                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial System.Collections.Generic.IEnumerable<byte>
                    RunEnumerable(
                        string __pietByte,
                        System.Threading.CancellationToken __pietReadNumber);

                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial System.Threading.Tasks.Task<string>
                    RunAsync(
                        string __pietReadNumberAsync,
                        System.Threading.CancellationToken __ct);

                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial void RunLoggerCollision(
                    string input,
                    System.IO.TextWriter output,
                    Microsoft.Extensions.Logging.ILogger __pietWriteByte);

                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial void RunWriteByteParameterCollision(
                    string input,
                    System.IO.Pipelines.PipeWriter output,
                    System.Threading.CancellationToken b);

                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial System.Threading.Tasks.Task<string>
                    RunAsyncInnerCollisions(
                        System.IO.TextReader __lineTask,
                        Microsoft.Extensions.Logging.ILogger __pietWriter,
                        System.Threading.CancellationToken ___ct);
            }
            """, null),
            // A containing type parameter named like a generated
            // local, and a user type shadowing the Esolang name the
            // generated info attribute used to be resolved through.
            ($$"""
            namespace Demo;

            public class Esolang
            {
            }

            public partial class Sample<__pietBytes>
            {
                [global::Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial string Run(string input);
            }
            """, null),
            // Logger field inherited from a base class, named like
            // a generated local; and a primary constructor logger
            // with the same collision.
            ($$"""
            namespace Demo;

            public class Base
            {
                protected readonly Microsoft.Extensions.Logging.ILogger __pietBytes = null!;
            }

            public partial class Sample : Base
            {
                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial string Run(string input);
            }

            public partial class Primary(
                Microsoft.Extensions.Logging.ILogger __pietBytes)
            {
                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial string Run(string input);
            }
            """, null),
            // Both the generated local's name and its first
            // underscore-suffixed fallback are taken by parameters.
            ($$"""
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial string Run(
                    string __pietBytes,
                    System.Threading.CancellationToken __pietBytes_);
            }
            """, null),
        ];
        await AssertKeywordCollisionCases(cases, CancellationToken);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_KeywordNames_ErrorStubsCompile(CancellationToken CancellationToken)
    {
        const string ioProgram =
            "data:text/ascii-piet;base64,dGFjYWJ2RiAgICBmZkY=";
        (string Source, string? ExpectedDiagnostic)[] cases =
        [
            // Generic method with keyword names everywhere: the
            // implementation repeats them escaped. (The program
            // needs output the void method cannot provide, so only
            // the hidden PT0007 may appear, no error.)
            ($$"""
            namespace Demo.@class;

            public partial class @event
            {
                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial void @namespace<@using>(string @public)
                    where @using : class;
            }
            """, null),
            // Error stub: missing image with keyword names.
            ("""
            namespace Demo.@class;

            public partial class @event
            {
                [Esolang.Piet.GeneratePietMethod("missing.png")]
                public partial string @namespace(string @using);
            }
            """, "PT0005"),
            // Error stub: unsupported keyword-named return type.
            ($$"""
            namespace Demo;

            public class @event
            {
            }

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial @event Run();
            }
            """, "PT0002"),
            // Error stub: generic method with an unsupported
            // parameter and a constraint naming a keyword-named
            // type (PT0003 for the int parameter).
            ($$"""
            namespace Demo;

            public class @event
            {
            }

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial void Run<T>(int value) where T : @event;
            }
            """, "PT0003"),
        ];
        await AssertKeywordCollisionCases(cases, CancellationToken);
        // PT0018 with keyword names: nothing is generated, and the
        // only compiler errors are the partial-method ones PT0018
        // explains.
        var (pt0018Diagnostics, pt0018Generated, pt0018Output) = RunCoverage(
            $$"""
            namespace Demo.@class;

            public class @event
            {
                [Esolang.Piet.GeneratePietMethod("{{ioProgram}}")]
                public partial string @namespace(string @using);
            }
            """,
            CancellationToken);
        await Assert.That(pt0018Diagnostics.Select(static x => x.Id))
            .IsEquivalentTo(["PT0018"])
            .Because(string.Join(
                "\n", pt0018Diagnostics.Select(static d => d.ToString())));
        await Assert.That(pt0018Generated).DoesNotContain("@namespace");
        await Assert.That(pt0018Output.GetDiagnostics(CancellationToken)
                .Where(static d => d.Severity == DiagnosticSeverity.Error
                    && d.Id is not ("CS8795" or "CS0751")))
            .IsEmpty()
            .Because(string.Join(
                "\n",
                pt0018Output.GetDiagnostics(CancellationToken)
                    .Select(static d => d.ToString())));
    }

    async Task AssertKeywordCollisionCases(
        (string Source, string? ExpectedDiagnostic)[] cases,
        CancellationToken CancellationToken)
    {
        foreach (var (source, expectedDiagnostic) in cases)
        {
            var (diagnostics, generated, output) = RunCoverage(
                source, CancellationToken);
            if (expectedDiagnostic is null)
            {
                await Assert.That(diagnostics
                        .Where(static d => d.Severity == DiagnosticSeverity.Error))
                    .IsEmpty()
                    .Because(string.Join(
                        "\n", diagnostics.Select(static d => d.ToString())));
            }
            else
            {
                await Assert.That(diagnostics.Select(static x => x.Id))
                    .IsEquivalentTo([expectedDiagnostic])
                    .Because(string.Join(
                        "\n", diagnostics.Select(static d => d.ToString())));
            }
            // The real compilation, generated code included, must
            // have no compiler error on top of the Piet diagnostic.
            await AssertNoErrors([], output, CancellationToken);
            // A dropped [EnumeratorCancellation] (CS8425) or a
            // dropped nullable-string fallback (CS8604) would only
            // warn, so assert those warnings away explicitly.
            await Assert.That(output.GetDiagnostics(CancellationToken)
                    .Where(static d => d.Id is "CS8425" or "CS8604"))
                .IsEmpty()
                .Because(generated);
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_DuplicateInputKinds_ReportDuplicateParameter(CancellationToken CancellationToken)
    {
        string[] declarations =
        [
            "public partial string Run(System.IO.TextReader first, System.IO.TextReader second);",
            "public partial string Run(System.IO.Pipelines.PipeReader first, System.IO.Pipelines.PipeReader second);",
        ];
        foreach (var declaration in declarations)
        {
            var (diagnostics, _, _) = RunCoverage(
                SampleSource(declaration), CancellationToken, ProgramPngText());

            await Assert.That(diagnostics).Contains(static x => x.Id == "PT0004")
                .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_MixedDuplicateOutputKinds_ReportInvalidParameter(CancellationToken CancellationToken)
    {
        var (diagnostics, _, _) = RunCoverage(
            SampleSource(
                "public partial void Run(System.IO.TextWriter first, System.IO.Pipelines.PipeWriter second);"),
            CancellationToken, ProgramPngText());

        await Assert.That(diagnostics).Contains(static x => x.Id == "PT0003")
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_ZeroSizeProgramAfterCodelScaling_ReportsInvalidImageFormat(CancellationToken CancellationToken)
    {
        // A 1x1 image with codelSize 2 scales down to a 0x0 program.
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png", codelSize: 2)]
                public partial string Run();
            }
            """;

        var (diagnostics, _, _) = RunCoverage(
            source, CancellationToken, ProgramPngText());

        await Assert.That(diagnostics).Contains(static x => x.Id == "PT0006")
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_UnreadableTransformedText_ReportsInvalidImageFormat(CancellationToken CancellationToken)
    {
        // Matched by exact path but carries no PIET_IMAGE_PATH header, so
        // there is no transformed original path to extract bytes from.
        var (diagnostics, _, _) = RunCoverage(
            SampleSource("public partial string Run();"), CancellationToken,
            new TestAdditionalText("program.png", "hello"));

        await Assert.That(diagnostics).Contains(static x => x.Id == "PT0006")
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));

        // Valid headers but a payload that is not Base64.
        var invalidBase64 = "// PIET_IMAGE_PATH=program.png\n// PIET_CODEL_SIZE=1\n// PIET_LANGUAGE=Piet\n!!!not-base64!!!";
        (diagnostics, _, _) = RunCoverage(
            SampleSource("public partial string Run();"), CancellationToken,
            new TestAdditionalText("obj/program.png.piet.txt", invalidBase64));

        await Assert.That(diagnostics).Contains(static x => x.Id == "PT0006")
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
    }

    sealed class TestAnalyzerConfigOptions(
        IReadOnlyDictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
            => values.TryGetValue(key, out value!);
    }

    sealed class TestAnalyzerConfigOptionsProvider(
        string projectDirectory) : AnalyzerConfigOptionsProvider
    {
        static readonly AnalyzerConfigOptions Empty =
            new TestAnalyzerConfigOptions(new Dictionary<string, string>());

        public override AnalyzerConfigOptions GlobalOptions { get; } =
            new TestAnalyzerConfigOptions(new Dictionary<string, string>
            {
                ["build_property.MSBuildProjectDirectory"] = projectDirectory,
            });

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => Empty;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => Empty;
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_ProjectDirectory_MakesGeneratedInfoPathRelative(CancellationToken CancellationToken)
    {
        var projectDirectory = AppContext.BaseDirectory.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var additionalPath = Path.Combine(
            projectDirectory, "obj", "program.png.piet.txt");
        var source = SampleSource("public partial string Run();");

        // With and without a trailing directory separator.
        foreach (var directory in new[]
            { projectDirectory, projectDirectory + Path.DirectorySeparatorChar })
        {
            var parseOptions = new CSharpParseOptions(LanguageVersion.CSharp12);
            var syntaxTree = CSharpSyntaxTree.ParseText(
                source, parseOptions, cancellationToken: CancellationToken);
            var inputCompilation = baseCompilation.AddSyntaxTrees(syntaxTree);
            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                [new MethodGenerator().AsSourceGenerator()],
                [new TestAdditionalText(additionalPath,
                    MakeTransformedText("program.png", MinimalLightRedPng))],
                parseOptions,
                new TestAnalyzerConfigOptionsProvider(directory));
            driver = driver.RunGeneratorsAndUpdateCompilation(
                inputCompilation, out var outputCompilation, out var diagnostics,
                CancellationToken);

            await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);
            var generated = string.Concat(
                driver.GetRunResult().GeneratedTrees.Select(static t => t.ToString()));
            await Assert.That(generated)
                .Contains("path: \"obj/program.png.piet.txt\"")
                .Because(generated);
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_AccessibilityVariants_GenerateMatchingModifier(CancellationToken CancellationToken)
    {
        string[] modifiers =
            ["internal", "private", "protected", "private protected", "protected internal"];
        foreach (var modifier in modifiers)
        {
            var (diagnostics, generated, _) = RunCoverage(
                SampleSource($"{modifier} partial string Run();"),
                CancellationToken, ProgramPngText());

            await Assert.That(diagnostics
                    .Where(static d => d.Severity == DiagnosticSeverity.Error))
                .IsEmpty()
                .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
            await Assert.That(generated).Contains($"{modifier} partial");
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_NullableStringDuplicates_ReportDuplicateParameter(CancellationToken CancellationToken)
    {
        string[] declarations =
        [
            // Explicit input already bound, plus a nullable string.
            "public partial string Run(string input, string? extra);",
            // Two nullable strings and no explicit input.
            "public partial string Run(string? first, string? second);",
        ];
        foreach (var declaration in declarations)
        {
            var (diagnostics, _, _) = RunCoverage(
                SampleSource(declaration), CancellationToken, ProgramPngText());

            await Assert.That(diagnostics).Contains(static x => x.Id == "PT0004")
                .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_RefKindParameters_ReportInvalidParameter(CancellationToken CancellationToken)
    {
        (string Declaration, string Expected)[] cases =
        [
            ("public partial string Run(in string input);", "in string input"),
            ("public partial string Run(out string output);", "out string output"),
            ("public partial string Run(ref string value);", "ref string value"),
        ];
        foreach (var (declaration, expected) in cases)
        {
            var (diagnostics, generated, _) = RunCoverage(
                SampleSource(declaration), CancellationToken, ProgramPngText());

            await Assert.That(diagnostics).Contains(static x => x.Id == "PT0003")
                .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
            await Assert.That(generated).Contains(expected);
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_DataUrlVariants_GenerateMethods(CancellationToken CancellationToken)
    {
        var ppm = Convert.ToBase64String(
            Encoding.ASCII.GetBytes("P3\n1 1\n255\n255 192 192\n"));
        string[] imagePaths =
        [
            "data:text/plain,l_ C",
            "data:text/ascii-piet++,~|",
            $"data:image/x-portable-pixmap;base64,{ppm}",
            // Unknown header parameters are skipped.
            "data:text/ascii-piet;charset=utf-8,l_ C",
        ];
        foreach (var imagePath in imagePaths)
        {
            var (diagnostics, generated, _) = RunCoverage(
                SampleSource("public partial string Run();", imagePath),
                CancellationToken);

            await Assert.That(diagnostics
                    .Where(static d => d.Severity == DiagnosticSeverity.Error))
                .IsEmpty()
                .Because($"{imagePath}: " +
                    string.Join("\n", diagnostics.Select(static d => d.ToString())));
            await Assert.That(generated).Contains("partial string Run");
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_DataUrlUnsupportedMimeType_ReportsInvalidDataUrlAndGeneratesOtherMethods(CancellationToken CancellationToken)
    {
        // An unsupported media type used to throw inside the
        // generator (CS8785), taking every other Piet method in the
        // compilation down with it. It is now a per-method PT0014
        // error and the sibling method still generates.
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("data:image/png,abc")]
                public partial string Bad();

                [Esolang.Piet.GeneratePietMethod("data:text/ascii-piet,l_ C")]
                public partial string Good();
            }
            """;
        var (diagnostics, generated, _) = RunCoverage(source, CancellationToken);

        await Assert.That(diagnostics)
            .Contains(static x => x.Id == "PT0014" && x.Severity == DiagnosticSeverity.Error)
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(diagnostics).DoesNotContain(static x => x.Id == "CS8785");
        await Assert.That(generated).Contains("partial string Bad");
        await Assert.That(generated).Contains("PT0014");
        await Assert.That(generated).Contains("partial string Good");
        await Assert.That(generated).Contains("PietRuntime");

        // An empty media type is unsupported too (no RFC defaulting).
        (diagnostics, _, _) = RunCoverage(
            SampleSource("public partial string Run();", "data:,l_ C"),
            CancellationToken);
        await Assert.That(diagnostics)
            .Contains(static x => x.Id == "PT0014" && x.Severity == DiagnosticSeverity.Error)
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));

        // A very long media type is abbreviated in the message.
        var longMime = "data:" + new string('x', 200) + ",abc";
        (diagnostics, _, _) = RunCoverage(
            SampleSource("public partial string Run();", longMime),
            CancellationToken);
        var invalid = diagnostics.Single(static x => x.Id == "PT0014");
        await Assert.That(invalid.GetMessage()).Contains("...");
        await Assert.That(invalid.GetMessage().Length).IsLessThan(200);
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_AdditionalFileEndsWithPathMatch_GeneratesMethod(CancellationToken CancellationToken)
    {
        var (diagnostics, generated, output) = RunCoverage(
            SampleSource("public partial string Run();", "samples/program.png"),
            CancellationToken,
            new TestAdditionalText(
                "obj/samples/program.png",
                MakeTransformedText("program.png", MinimalLightRedPng)));

        await AssertNoErrors(diagnostics, output, CancellationToken);
        await Assert.That(generated).Contains("partial string Run");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_HeaderEdgeCases(CancellationToken CancellationToken)
    {
        var payload = Convert.ToBase64String(MinimalLightRedPng);

        // Unparsable codel-size header: falls back to the default,
        // with a PT0015 warning instead of silence.
        var (diagnostics, generated, _) = RunCoverage(
            SampleSource("public partial string Run();"), CancellationToken,
            new TestAdditionalText(
                "obj/program.png.piet.txt",
                $"// PIET_IMAGE_PATH=program.png\n// PIET_CODEL_SIZE=abc\n// PIET_LANGUAGE=Piet\n{payload}"));
        await Assert.That(diagnostics
                .Where(static d => d.Severity == DiagnosticSeverity.Error))
            .IsEmpty()
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(diagnostics)
            .Contains(static x => x.Id == "PT0015" && x.Severity == DiagnosticSeverity.Warning)
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(generated).Contains("partial string Run");
        await Assert.That(generated).Contains("codelSize: 1");

        // Unknown language header: the header line is still consumed
        // (it no longer leaks into the payload and fails Base64
        // extraction as PT0006); generation falls back to Piet with
        // a PT0016 warning.
        (diagnostics, generated, _) = RunCoverage(
            SampleSource("public partial string Run();"), CancellationToken,
            new TestAdditionalText(
                "obj/program.png.piet.txt",
                $"// PIET_IMAGE_PATH=program.png\n// PIET_CODEL_SIZE=1\n// PIET_LANGUAGE=Foo\n{payload}"));
        await Assert.That(diagnostics)
            .Contains(static x => x.Id == "PT0016" && x.Severity == DiagnosticSeverity.Warning)
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(diagnostics).DoesNotContain(static x => x.Id == "PT0006");
        await Assert.That(diagnostics
                .Where(static d => d.Severity == DiagnosticSeverity.Error))
            .IsEmpty()
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(generated).Contains("partial string Run");

        // Whitespace-only additional text matched by exact path.
        (diagnostics, _, _) = RunCoverage(
            SampleSource("public partial string Run();"), CancellationToken,
            new TestAdditionalText("program.png", "   "));
        await Assert.That(diagnostics).Contains(static x => x.Id == "PT0006")
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));

        // Single-line header with no payload.
        (diagnostics, _, _) = RunCoverage(
            SampleSource("public partial string Run();"), CancellationToken,
            new TestAdditionalText(
                "obj/program.png.piet.txt", "// PIET_IMAGE_PATH=program.png"));
        await Assert.That(diagnostics).Contains(static x => x.Id == "PT0006")
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));

        // Transformed original path without an extension.
        (diagnostics, generated, _) = RunCoverage(
            SampleSource("public partial string Run();", "program"), CancellationToken,
            new TestAdditionalText(
                "obj/program.piet.txt",
                MakeTransformedText("program", MinimalLightRedPng)));
        await Assert.That(generated).Contains("partial string Run");
    }

    // LoggerUtilities carries each language's Trace log method only
    // when a method of that language is generated: a Piet++-only
    // compilation gets LogExecutingPlusPlus (distinct message/event
    // id, since Piet++ op numbering differs from Piet's) and no
    // Piet log method, and vice versa.
    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_LoggerUtilities_OnlyForGeneratedLanguage(CancellationToken CancellationToken)
    {
        const string pietPlusPlusSource = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod(
                    "data:text/ascii-piet++,~|",
                    language: Esolang.Piet.LanguageType.PietPlusPlus)]
                public partial string Run(
                    Microsoft.Extensions.Logging.ILogger logger);
            }
            """;
        var (diagnostics, generated, output) = RunCoverage(
            pietPlusPlusSource, CancellationToken);
        await AssertNoErrors(diagnostics, output, CancellationToken);
        await Assert.That(generated).Contains("LogExecutingPlusPlus");
        await Assert.That(generated).Contains("Executing Piet++ command");
        await Assert.That(generated).DoesNotContain("Executing Piet command");

        var (pietDiagnostics, pietGenerated, pietOutput) = RunCoverage(
            SampleSource(
                "public partial string Run(Microsoft.Extensions.Logging.ILogger logger);"),
            CancellationToken, ProgramPngText());
        await AssertNoErrors(pietDiagnostics, pietOutput, CancellationToken);
        await Assert.That(pietGenerated).Contains("Executing Piet command");
        await Assert.That(pietGenerated).DoesNotContain("Piet++ command");

        // Both languages in one compilation: both log methods.
        const string mixedSource = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial string RunPiet(
                    Microsoft.Extensions.Logging.ILogger logger);

                [Esolang.Piet.GeneratePietMethod(
                    "data:text/ascii-piet++,~|",
                    language: Esolang.Piet.LanguageType.PietPlusPlus)]
                public partial string RunPietPlusPlus(
                    Microsoft.Extensions.Logging.ILogger logger);
            }
            """;
        var (mixedDiagnostics, mixedGenerated, mixedOutput) = RunCoverage(
            mixedSource, CancellationToken, ProgramPngText());
        await AssertNoErrors(mixedDiagnostics, mixedOutput, CancellationToken);
        await Assert.That(mixedGenerated).Contains("Executing Piet command");
        await Assert.That(mixedGenerated).Contains("Executing Piet++ command");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_PietPlusPlusIoProgram_NoRequiredInterfaceDiagnostics(CancellationToken CancellationToken)
    {
        // Adjacent colors encode OutInt (1 -> 23) and InChar (1 -> 7),
        // with same-color and white neighbors that the scan skips.
        var transformed = MakeTransformedText(
            "io.appp", Encoding.ASCII.GetBytes("0m0|06~|"), "PietPlusPlus");

        var (diagnostics, generated, output) = RunCoverage(
            SampleSource("public partial string Run(string input);", "io.appp"),
            CancellationToken,
            new TestAdditionalText("obj/io.appp.piet.txt", transformed));

        await AssertNoErrors(diagnostics, output, CancellationToken);
        await Assert.That(diagnostics)
            .DoesNotContain(static x => x.Id is "PT0007" or "PT0008");
        await Assert.That(generated).Contains("PietPlusPlusRuntime");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_InCharOnlyProgram_OmitsReadNumberDelegates(CancellationToken CancellationToken)
    {
        // LightRed -> LightMagenta is cmd 15 (in char) only, so every
        // input shape must emit its char reader and omit the number
        // reader entirely (dead generated code).
        var inCharPng = BuildStoredRgbPng(2, 1, [0x00, 0xFF, 0xC0, 0xC0, 0xFF, 0xC0, 0xFF]);
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("in-char.png")]
                public partial System.Threading.Tasks.Task<string> RunStringAsync(string input);

                [Esolang.Piet.GeneratePietMethod("in-char.png")]
                public partial void RunTextReader(System.IO.TextReader input);

                [Esolang.Piet.GeneratePietMethod("in-char.png")]
                public partial System.Threading.Tasks.Task RunTextReaderAsync(System.IO.TextReader input);

                [Esolang.Piet.GeneratePietMethod("in-char.png")]
                public partial void RunPipeReader(System.IO.Pipelines.PipeReader input);

                [Esolang.Piet.GeneratePietMethod("in-char.png")]
                public partial System.Threading.Tasks.Task RunPipeReaderAsync(System.IO.Pipelines.PipeReader input);
            }
            """;

        var driver = RunGeneratorsAndUpdateCompilation(
            source,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/in-char.png.piet.txt",
                MakeTransformedText("in-char.png", inCharPng)),
            CancellationToken: CancellationToken);
        var runResult = driver.GetRunResult();
        var generatedText = string.Join("\n", runResult.GeneratedTrees
            .Select(tree => tree.GetText(CancellationToken).ToString()));

        await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);
        await Assert.That(generatedText).Contains("__pietReadChar()");
        await Assert.That(generatedText).Contains("__pietReadCharAsync(");
        await Assert.That(generatedText).DoesNotContain("__pietReadNumber");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_InNumberOnlyAndLeftwardInChar_OmitUnusedDelegates(CancellationToken CancellationToken)
    {
        // TwoPixelInputPng is in-number only: the char reader is omitted.
        const string inNumberSource = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("input.png")]
                public partial void Run(string input);
            }
            """;
        var driver = RunGeneratorsAndUpdateCompilation(
            inNumberSource,
            out var outputCompilation,
            out var diagnostics,
            new TestAdditionalText("obj/input.png.piet.txt",
                MakeTransformedText("input.png", TwoPixelInputPng)),
            CancellationToken: CancellationToken);
        var generatedText = string.Join("\n", driver.GetRunResult().GeneratedTrees
            .Select(tree => tree.GetText(CancellationToken).ToString()));
        await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);
        await Assert.That(generatedText).Contains("__pietReadNumber()");
        await Assert.That(generatedText).DoesNotContain("__pietReadChar");

        // LightMagenta -> LightRed encodes in-char only in the
        // leftward direction (LightRed -> LightMagenta); the scan
        // must still see it, and the number reader is omitted.
        var leftwardInCharPng = BuildStoredRgbPng(2, 1, [0x00, 0xFF, 0xC0, 0xFF, 0xFF, 0xC0, 0xC0]);
        const string leftwardSource = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("leftward.png")]
                public partial void Run(string input);
            }
            """;
        driver = RunGeneratorsAndUpdateCompilation(
            leftwardSource,
            out outputCompilation,
            out diagnostics,
            new TestAdditionalText("obj/leftward.png.piet.txt",
                MakeTransformedText("leftward.png", leftwardInCharPng)),
            CancellationToken: CancellationToken);
        generatedText = string.Join("\n", driver.GetRunResult().GeneratedTrees
            .Select(tree => tree.GetText(CancellationToken).ToString()));
        await AssertNoErrors(diagnostics, outputCompilation, CancellationToken);
        await Assert.That(generatedText).Contains("__pietReadChar()");
        await Assert.That(generatedText).DoesNotContain("__pietReadNumber");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_AttributeInvalidCodelSize_WarnsAndFallsBack(CancellationToken CancellationToken)
    {
        // codelSize: -3 used to fall back silently to the PietImage
        // value. The fallback stays; PT0015 now warns. codelSize: 0
        // is the unspecified sentinel and does not warn.
        var transformed = "// PIET_IMAGE_PATH=program.png\n// PIET_CODEL_SIZE=2\n// PIET_LANGUAGE=Piet\n"
            + Convert.ToBase64String(MinimalLightRed2x2Png);
        foreach (var (attribute, expectWarning) in new[]
        {
            ("[Esolang.Piet.GeneratePietMethod(\"program.png\", codelSize: -3)]", true),
            ("[Esolang.Piet.GeneratePietMethod(\"program.png\", codelSize: 0)]", false),
        })
        {
            var source = $$"""
                namespace Demo;

                public partial class Sample
                {
                    {{attribute}}
                    public partial string Run();
                }
                """;
            var (diagnostics, generated, output) = RunCoverage(
                source, CancellationToken,
                new TestAdditionalText("obj/program.png.piet.txt", transformed));

            await AssertNoErrors(diagnostics, output, CancellationToken);
            await Assert.That(generated).Contains("codelSize: 2");
            if (expectWarning)
            {
                await Assert.That(diagnostics)
                    .Contains(static x => x.Id == "PT0015" && x.Severity == DiagnosticSeverity.Warning)
                    .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
            }
            else
            {
                await Assert.That(diagnostics).DoesNotContain(static x => x.Id == "PT0015");
            }
        }
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_AttributeInvalidLanguage_WarnsAndFallsBack(CancellationToken CancellationToken)
    {
        // (LanguageType)999 used to be cast through and silently
        // treated as Piet, ignoring the PietImage language. The
        // invalid value is now ignored (the header language wins)
        // with a PT0016 warning.
        var transformed = MakeTransformedText(
            "dot.appp", Encoding.ASCII.GetBytes("~|"), "PietPlusPlus");
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("dot.appp", language: (Esolang.Piet.LanguageType)999)]
                public partial string Run();
            }
            """;
        var (diagnostics, generated, output) = RunCoverage(
            source, CancellationToken,
            new TestAdditionalText("obj/dot.appp.piet.txt", transformed));

        await AssertNoErrors(diagnostics, output, CancellationToken);
        await Assert.That(diagnostics)
            .Contains(static x => x.Id == "PT0016" && x.Severity == DiagnosticSeverity.Warning)
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(generated).Contains("PietPlusPlusRuntime");

        // A negative value with a Piet header falls back to Piet.
        const string negativeSource = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png", language: (Esolang.Piet.LanguageType)(-1))]
                public partial string Run();
            }
            """;
        (diagnostics, generated, output) = RunCoverage(
            negativeSource, CancellationToken, ProgramPngText());
        await AssertNoErrors(diagnostics, output, CancellationToken);
        await Assert.That(diagnostics)
            .Contains(static x => x.Id == "PT0016" && x.Severity == DiagnosticSeverity.Warning)
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(generated).Contains("partial string Run");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_MetadataInvalidCodelSize_WarnsAndFallsBack(CancellationToken CancellationToken)
    {
        // CodelSize metadata that is not a positive integer ("abc"
        // is covered in Generator_HeaderEdgeCases; "0" and "-3"
        // used to reach the parser and surface as PT0006) now warns
        // PT0015 and falls back to the default 1. The warning is
        // reported even when the attribute overrides the value.
        var payload = Convert.ToBase64String(MinimalLightRed2x2Png);
        foreach (var value in new[] { "0", "-3", "" })
        {
            var (diagnostics, generated, output) = RunCoverage(
                SampleSource("public partial string Run();"), CancellationToken,
                new TestAdditionalText(
                    "obj/program.png.piet.txt",
                    $"// PIET_IMAGE_PATH=program.png\n// PIET_CODEL_SIZE={value}\n// PIET_LANGUAGE=Piet\n{payload}"));

            await AssertNoErrors(diagnostics, output, CancellationToken);
            await Assert.That(diagnostics)
                .Contains(static x => x.Id == "PT0015" && x.Severity == DiagnosticSeverity.Warning)
                .Because($"CodelSize={value}: " +
                    string.Join("\n", diagnostics.Select(static d => d.ToString())));
            await Assert.That(generated).Contains("codelSize: 1");
        }

        const string overrideSource = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png", codelSize: 2)]
                public partial string Run();
            }
            """;
        var (overrideDiagnostics, overrideGenerated, overrideOutput) = RunCoverage(
            overrideSource, CancellationToken,
            new TestAdditionalText(
                "obj/program.png.piet.txt",
                $"// PIET_IMAGE_PATH=program.png\n// PIET_CODEL_SIZE=abc\n// PIET_LANGUAGE=Piet\n{payload}"));
        await AssertNoErrors(overrideDiagnostics, overrideOutput, CancellationToken);
        await Assert.That(overrideDiagnostics)
            .Contains(static x => x.Id == "PT0015" && x.Severity == DiagnosticSeverity.Warning)
            .Because(string.Join("\n", overrideDiagnostics.Select(static d => d.ToString())));
        await Assert.That(overrideGenerated).Contains("codelSize: 2");

        // A very long invalid value is abbreviated without splitting
        // a surrogate pair at the cut point.
        var longValue = new string('x', 60) + "\U0001F600" + "yyyy";
        var (longDiagnostics, _, _) = RunCoverage(
            SampleSource("public partial string Run();"), CancellationToken,
            new TestAdditionalText(
                "obj/program.png.piet.txt",
                $"// PIET_IMAGE_PATH=program.png\n// PIET_CODEL_SIZE={longValue}\n// PIET_LANGUAGE=Piet\n{payload}"));
        var longWarning = longDiagnostics.Single(static x => x.Id == "PT0015");
        await Assert.That(longWarning.GetMessage()).Contains("...");
        await Assert.That(longWarning.GetMessage()).DoesNotContain("\uD83D");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_MetadataInvalidLanguage_WarnsAndFallsBack(CancellationToken CancellationToken)
    {
        // Language="999" used to parse as an undefined enum value
        // and silently run as Piet. It now warns PT0016 and falls
        // back to Piet. A defined numeric value ("1") keeps working
        // as PietPlusPlus without a warning.
        var payload = Convert.ToBase64String(MinimalLightRedPng);
        var (diagnostics, generated, output) = RunCoverage(
            SampleSource("public partial string Run();"), CancellationToken,
            new TestAdditionalText(
                "obj/program.png.piet.txt",
                $"// PIET_IMAGE_PATH=program.png\n// PIET_CODEL_SIZE=1\n// PIET_LANGUAGE=999\n{payload}"));
        await AssertNoErrors(diagnostics, output, CancellationToken);
        await Assert.That(diagnostics)
            .Contains(static x => x.Id == "PT0016" && x.Severity == DiagnosticSeverity.Warning)
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(generated).Contains("partial string Run");

        // A comma-separated combination is not a supported value,
        // even though Enum.TryParse would accept it.
        (diagnostics, generated, output) = RunCoverage(
            SampleSource("public partial string Run();"), CancellationToken,
            new TestAdditionalText(
                "obj/program.png.piet.txt",
                $"// PIET_IMAGE_PATH=program.png\n// PIET_CODEL_SIZE=1\n// PIET_LANGUAGE=Piet, PietPlusPlus\n{payload}"));
        await AssertNoErrors(diagnostics, output, CancellationToken);
        await Assert.That(diagnostics)
            .Contains(static x => x.Id == "PT0016" && x.Severity == DiagnosticSeverity.Warning)
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(generated).Contains("partial string Run");

        // Empty metadata value, and a warning even when the
        // attribute argument overrides the invalid metadata.
        var apppBytes = Convert.ToBase64String(Encoding.ASCII.GetBytes("~|"));
        foreach (var (source, imagePath, languageValue, imagePayload) in new[]
        {
            (SampleSource("public partial string Run();"), "program.png", "", payload),
            ("""
                namespace Demo;

                public partial class Sample
                {
                    [Esolang.Piet.GeneratePietMethod("dot.appp", language: Esolang.Piet.LanguageType.PietPlusPlus)]
                    public partial string Run();
                }
                """, "dot.appp", "Foo", apppBytes),
        })
        {
            (diagnostics, generated, output) = RunCoverage(
                source, CancellationToken,
                new TestAdditionalText(
                    $"obj/{imagePath}.piet.txt",
                    $"// PIET_IMAGE_PATH={imagePath}\n// PIET_CODEL_SIZE=1\n// PIET_LANGUAGE={languageValue}\n{imagePayload}"));
            await AssertNoErrors(diagnostics, output, CancellationToken);
            await Assert.That(diagnostics)
                .Contains(static x => x.Id == "PT0016" && x.Severity == DiagnosticSeverity.Warning)
                .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
            await Assert.That(generated).Contains("partial string Run");
        }

        var apppPayload = Convert.ToBase64String(Encoding.ASCII.GetBytes("~|"));
        (diagnostics, generated, output) = RunCoverage(
            SampleSource("public partial string Run();", "dot.appp"), CancellationToken,
            new TestAdditionalText(
                "obj/dot.appp.piet.txt",
                $"// PIET_IMAGE_PATH=dot.appp\n// PIET_CODEL_SIZE=1\n// PIET_LANGUAGE=1\n{apppPayload}"));
        await AssertNoErrors(diagnostics, output, CancellationToken);
        await Assert.That(diagnostics).DoesNotContain(static x => x.Id == "PT0016");
        await Assert.That(generated).Contains("PietPlusPlusRuntime");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_DataUrlInvalidOrDuplicateCodelSize_WarnsAndFallsBack(CancellationToken CancellationToken)
    {
        // Non-positive codel-size values warn PT0015 and are ignored
        // (default 1), like unparsable ones.
        foreach (var imagePath in new[]
        {
            "data:text/ascii-piet;codel-size=0,l_ C",
            "data:text/ascii-piet;codel-size=-3,l_ C",
            "data:text/ascii-piet;codel-size,l_ C",
            "data:text/ascii-piet;codel-size=,l_ C",
        })
        {
            var (diagnostics, generated, output) = RunCoverage(
                SampleSource("public partial string Run();", imagePath),
                CancellationToken);
            await AssertNoErrors(diagnostics, output, CancellationToken);
            await Assert.That(diagnostics)
                .Contains(static x => x.Id == "PT0015" && x.Severity == DiagnosticSeverity.Warning)
                .Because($"{imagePath}: " +
                    string.Join("\n", diagnostics.Select(static d => d.ToString())));
            await Assert.That(generated).Contains("codelSize: 1");
        }

        // A duplicate codel-size keeps the later value (as before)
        // but warns instead of silently winning. The payload is two
        // rows ("l_ C\nl_ C", Base64) so codelSize 2 is valid and
        // distinguishable from the default 1.
        var (duplicateDiagnostics, duplicateGenerated, duplicateOutput) = RunCoverage(
            SampleSource(
                "public partial string Run();",
                "data:text/ascii-piet;codel-size=1;codel-size=2;base64,bF8gQwpsXyBD"),
            CancellationToken);
        await AssertNoErrors(duplicateDiagnostics, duplicateOutput, CancellationToken);
        await Assert.That(duplicateDiagnostics)
            .Contains(static x => x.Id == "PT0015" && x.Severity == DiagnosticSeverity.Warning)
            .Because(string.Join("\n", duplicateDiagnostics.Select(static d => d.ToString())));
        await Assert.That(duplicateGenerated).Contains("codelSize: 2");

        // A later invalid value does not overwrite the earlier one;
        // one PT0015 warning names both the duplication and the
        // invalid value.
        (duplicateDiagnostics, duplicateGenerated, duplicateOutput) = RunCoverage(
            SampleSource(
                "public partial string Run();",
                "data:text/ascii-piet;codel-size=2;codel-size=abc;base64,bF8gQwpsXyBD"),
            CancellationToken);
        await AssertNoErrors(duplicateDiagnostics, duplicateOutput, CancellationToken);
        var combined = duplicateDiagnostics.Single(static x => x.Id == "PT0015");
        await Assert.That(combined.Severity).IsEqualTo(DiagnosticSeverity.Warning);
        await Assert.That(combined.GetMessage()).Contains("duplicate");
        await Assert.That(combined.GetMessage()).Contains("abc");
        await Assert.That(duplicateGenerated).Contains("codelSize: 2");
    }

    [Test]
    [Timeout(Constant.Timeout)]
    public async Task Generator_WithUnusedOutputParameter_ReportsHiddenDiagnostic(CancellationToken CancellationToken)
    {
        // PT0017 is the output counterpart of PT0010: a TextWriter /
        // PipeWriter parameter on a program with no output command.
        // Hidden by default; generation still succeeds. A string
        // return is not an unused output parameter and does not
        // report it, and neither does a program that can output.
        const string source = """
            namespace Demo;

            public partial class Sample
            {
                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial void RunText(System.IO.TextWriter output);

                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial void RunPipe(System.IO.Pipelines.PipeWriter output);

                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial string RunString();

                [Esolang.Piet.GeneratePietMethod("program.png")]
                public partial System.Collections.Generic.IEnumerable<byte> RunBytes();
            }
            """;
        var (diagnostics, generated, output) = RunCoverage(
            source, CancellationToken, ProgramPngText());

        await AssertNoErrors(diagnostics, output, CancellationToken);
        await Assert.That(diagnostics.Count(
                static x => x.Id == "PT0017" && x.Severity == DiagnosticSeverity.Hidden))
            .IsEqualTo(2)
            .Because(string.Join("\n", diagnostics.Select(static d => d.ToString())));
        await Assert.That(generated).Contains("partial void RunText");
        await Assert.That(generated).Contains("partial void RunPipe");

        foreach (var declaration in new[]
        {
            "public partial void Run(System.IO.TextWriter output);",
            "public partial void Run(System.IO.Pipelines.PipeWriter output);",
        })
        {
            var (outputDiagnostics, _, _) = RunCoverage(
                SampleSource(declaration, "output.png"),
                CancellationToken,
                new TestAdditionalText("obj/output.png.piet.txt",
                    MakeTransformedText("output.png", TwoPixelOutputPng)));
            await Assert.That(outputDiagnostics).DoesNotContain(static x => x.Id == "PT0017");
        }
    }
}
