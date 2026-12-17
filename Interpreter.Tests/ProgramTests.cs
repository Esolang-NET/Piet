using SkiaSharp;
using System.Text;
using TUnit.Assertions.Exceptions;

namespace Esolang.Piet.Interpreter.Tests;

public class ProgramTests
{
    static void WriteLog(string message) => TestContext.Current!.OutputWriter.WriteLine(message);
    static int Run(string[] args, TextWriter? writer = null)
    {
        WriteLog($"args: {string.Join(", ", args)}");
        TextWriter? originalOutput = null;
        try
        {
            if (writer is not null)
            {
                originalOutput = Console.Out;
#pragma warning disable TUnit0055 // Do not overwrite the Console writer
                Console.SetOut(writer);
#pragma warning restore TUnit0055 // Do not overwrite the Console writer

            }

            var entryPoint = typeof(Program).Assembly.EntryPoint;
            Assert.NotNull(entryPoint);
            object?[] parameters = [args];
            var result = entryPoint.Invoke(null, parameters) as int?;
            Assert.NotNull(result);
            return result.Value;
        }
        finally
        {
            if (originalOutput is not null)
            {
#pragma warning disable TUnit0055 // Do not overwrite the Console writer
                Console.SetOut(originalOutput);
#pragma warning restore TUnit0055 // Do not overwrite the Console writer
            }
        }
    }


    static async Task<int> RunAsync(string[] args, TextWriter? writer = null, TextReader? reader = null, CancellationToken cancellationToken = default)
    {
        WriteLog($"args: {string.Join(", ", args.Select(a => $"\"{a}\""))}");
        return await Program.RunAsync(args, writer: writer, reader: reader, cancellationToken: cancellationToken);
    }

    [Test]
    public async Task Run_Default_ReturnOne() => await Assert.That(Run([])).IsEqualTo(1);

    [Test]
    [Arguments("_")]
    [Arguments("??")]
    public async Task Run_AsciiPietTextWithoutPath_ReturnsZero(string asciiPietText) => await Assert.That(Run(["--ascii-piet-text", asciiPietText])).IsEqualTo(0);

    [Test]
    [Arguments("_", "_")]
    [NotInParallel]
    public async Task Run_AsciiPietTextWithoutPath_WithAsciiPietOption_WritesText(string asciiPietText, string expectedAsciiPiet)
    {
        using var writer = new StringWriter(new StringBuilder());
        try
        {
            await Assert.That(Run(["--ascii-piet-text", asciiPietText, "--ascii-piet"], writer)).IsEqualTo(0);
            await Assert.That(writer.ToString()).IsEqualTo(expectedAsciiPiet);
        }
        catch (AssertionException)
        {
            WriteLog($"// output start:\r\n{writer}\r\n// output end");
            throw;
        }
    }

    [Test]
    [NotInParallel]
    public async Task Run_WithoutPathAndWithoutAsciiPietText_ReturnsNonZero() => await Assert.That(Run([])).IsNotEqualTo(0);

    [Test]
    public async Task Run_WithPathAndAsciiPietText_ReturnsNonZero()
    {
        var path = FindFileInRepository("samples", "Generator.UseConsole", "samples", "no-op.png");
        await Assert.That(Run([path, "--ascii-piet-text", "_"])).IsNotEqualTo(0);
    }

    [Test]
    [Arguments("hello-world.png")]
    [Arguments("ascii-piet-sample.txt")]
    [Arguments("ppm-sample.ppm")]
    [Arguments("dot.gif")]
    [NotInParallel]
    public async Task Run_SamplePrograms_ReturnZero(string sampleFileName)
    {
        var path = FindFileInRepository("samples", "Generator.UseConsole", "samples", sampleFileName);
        await Assert.That(Run([path])).IsEqualTo(0);
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_SamplePrograms_ProduceExpectedOutput(CancellationToken CancellationToken)
    {
        const string sampleFileName = "hello-world.png";
        const string expectedOutput = "Hello, world!";
        var path = FindFileInRepository("samples", "Generator.UseConsole", "samples", sampleFileName);
        using var writer = new StringWriter(new StringBuilder());
        try
        {
            await Assert.That(RunAsync([path], writer: writer, cancellationToken: CancellationToken)).IsEqualTo(0);
            await Assert.That(writer.ToString().TrimEnd('\r', '\n')).IsEqualTo(expectedOutput);
        }
        catch (AssertionException)
        {
            WriteLog($"// output start:\r\n{writer}\r\n// output end");
            throw;
        }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_InlineAsciiPiet_ProduceExpectedExecutionOutput(CancellationToken CancellationToken)
    {
        using var writer = new StringWriter(new StringBuilder());
        try
        {
            await Assert
                .That(RunAsync(["--piet-plus-plus", "--ascii-piet-text", "~"], writer: writer, cancellationToken: CancellationToken))
                .IsEqualTo(0);
            await Assert
                .That(writer.ToString().TrimEnd('\r', '\n'))
                .IsEqualTo(string.Empty);
        }
        catch (AssertionException)
        {
            WriteLog($"// output start\r\n{writer}\r\n// output end");
            throw;
        }

    }

    [Test]
    [NotInParallel]
    public async Task Run_HelpOption_ReturnsZero() => await Assert.That(Run(["--help"])).IsEqualTo(0);

    [Test]
    [NotInParallel]
    public async Task Run_ColorsCommand_ReturnsZero() => await Assert.That(Run(["colors"])).IsEqualTo(0);

    [Test]
    [NotInParallel]
    public async Task Run_ColorsCommand_PietPlusPlus_ReturnsZero() => await Assert.That(Run(["colors", "--piet-plus-plus"])).IsEqualTo(0);

    [Test]
    [NotInParallel]
    public async Task RunAsync_ColorsCommand_WritesAsciiPietTable(CancellationToken CancellationToken)
    {
        using var writer = new StringWriter(new StringBuilder());
        try
        {
            await Assert.That(RunAsync(["colors"], writer, cancellationToken: CancellationToken)).IsEqualTo(0);
            await Assert.That(writer.ToString())
                .Contains("ascii-piet")
                .And.Contains("Black")
                .And.Contains("'l'")
                .And.Contains("'_'");
        }
        catch (AssertionException)
        {
            WriteLog($"// output start\r\n{writer}\r\n// output end");
            throw;
        }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_ColorsCommand_PietPlusPlus_WritesAsciiPietPlusPlusTable(CancellationToken CancellationToken)
    {
        using var writer = new StringWriter(new StringBuilder());
        try
        {
            await Assert.That(RunAsync(["colors", "--piet-plus-plus"], writer: writer, cancellationToken: CancellationToken)).IsEqualTo(0);
            await Assert.That(writer.ToString())
                .Contains("ascii-piet++")
                .And.Contains("(Black)")
                .And.Contains("(White)")
                .And.Contains("'~'")
                .And.Contains("'|' / '@'");
        }
        catch (AssertionException)
        {
            WriteLog($"// output start:\r\n{writer}\r\n// output end");
            throw;
        }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_WhitePixelImage_ReturnsZero(CancellationToken CancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        try
        {
            WritePng(path, 1, 1, bitmap => bitmap.SetPixel(0, 0, new SKColor(255, 255, 255)));
            await Assert.That(RunAsync([path], cancellationToken: CancellationToken)).IsEqualTo(0);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_AsciiPietOption_WritesTextWithoutTrailingNewline(CancellationToken CancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        using var writer = new StringWriter(new StringBuilder());
        try
        {
            WritePng(path, 2, 2, bitmap =>
            {
                bitmap.SetPixel(0, 0, new SKColor(255, 0, 0));
                bitmap.SetPixel(1, 0, new SKColor(255, 255, 255));
                bitmap.SetPixel(0, 1, new SKColor(0, 0, 0));
                bitmap.SetPixel(1, 1, new SKColor(0, 192, 192));
            });
            await Assert.That(RunAsync([path, "--ascii-piet"], writer, cancellationToken: CancellationToken)).IsEqualTo(0);
            await Assert.That(writer.ToString()).IsEqualTo("l_ C");
        }
        catch (AssertionException)
        {
            WriteLog($"// output start:\r\n{writer}\r\n// output end");
            throw;
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_ParseCommand_WritesTextWithoutTrailingNewline(CancellationToken CancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        using var writer = new StringWriter(new StringBuilder());
        try
        {
            WritePng(path, 2, 2, bitmap =>
            {
                bitmap.SetPixel(0, 0, new SKColor(255, 0, 0));
                bitmap.SetPixel(1, 0, new SKColor(255, 255, 255));
                bitmap.SetPixel(0, 1, new SKColor(0, 0, 0));
                bitmap.SetPixel(1, 1, new SKColor(0, 192, 192));
            });
            await Assert.That(RunAsync(["parse", path], writer, cancellationToken: CancellationToken)).IsEqualTo(0);
            await Assert.That(writer.ToString()).IsEqualTo("l_ C");
        }
        catch (AssertionException)
        {
            WriteLog($"// output start:\r\n{writer}\r\n// output end");
            throw;
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_ParseCommand_PietPlusPlus_WritesAsciiPietPlusPlusText(CancellationToken CancellationToken)
    {
        // Piet++ colors: index 3 (0,0,255) = '2', white 63 = '~',
        // black 0 = ' ', index 13 (0,255,85) = 'c'.
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        var writer = new StringWriter(new StringBuilder());
        try
        {
            WritePng(path, 2, 2, bitmap =>
            {
                bitmap.SetPixel(0, 0, new SKColor(0, 0, 255));
                bitmap.SetPixel(1, 0, new SKColor(255, 255, 255));
                bitmap.SetPixel(0, 1, new SKColor(0, 0, 0));
                bitmap.SetPixel(1, 1, new SKColor(0, 255, 85));
            });
            await Assert.That(RunAsync(["parse", path, "--piet-plus-plus"], writer: writer, cancellationToken: CancellationToken)).IsEqualTo(0);
            await Assert.That(writer.ToString()).IsEqualTo("2~| c|");
        }
        catch (AssertionException)
        {
            WriteLog($"// output start:\r\n{writer}\r\n// output end");
            throw;
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_AsciiPietPlusPlusTextOption_Executes(CancellationToken CancellationToken)
    {
        // '~' = White (index 63) = noop, '|' = EOL → single-row, single-White-codel program
        using var writer = new StringWriter(new StringBuilder());
        await Assert.That(RunAsync(["--ascii-piet-text", "~|", "--piet-plus-plus"], writer: writer, cancellationToken: CancellationToken)).IsEqualTo(0);

    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_AsciiPietPlusPlusTextOption_ExtendedColor_ExecutesAsPietPlusPlus(CancellationToken CancellationToken)
    {
        // Piet++: push 65 (block of color 1), then out-char via color 17 -> 55.
        // Color 55 is a Piet++ extended color, so executing this program in
        // Piet mode would index outside the Piet hue table.
        var source = new string('0', 65) + "gS|" + new string(' ', 64) + "SSS|";
        using var writer = new StringWriter(new StringBuilder());
        await Assert.That(RunAsync(["--ascii-piet-text", source, "--piet-plus-plus"], writer: writer, cancellationToken: CancellationToken)).IsEqualTo(0);
        await Assert.That(writer.ToString()).IsEqualTo("A");
    }

    [Test]
    [NotInParallel]
    [Arguments(".appp")]
    [Arguments(".txt2")]
    [Arguments(".APPP")]
    public async Task RunAsync_AsciiPietPlusPlusFile_ExtendedColor_ExecutesAsPietPlusPlus(string extension, CancellationToken CancellationToken)
    {
        // Same extended-color program as the inline-text test, via an
        // .appp/.txt2 file (which the parser treats as ascii-piet++).
        var source = new string('0', 65) + "gS|" + new string(' ', 64) + "SSS|";
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}{extension}");
        using var writer = new StringWriter(new StringBuilder());
        try
        {
            await File.WriteAllTextAsync(path, source, CancellationToken);
            await Assert.That(RunAsync([path], writer: writer, cancellationToken: CancellationToken)).IsEqualTo(0);
            await Assert.That(writer.ToString()).IsEqualTo("A");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_ImageWithPietPlusPlusOption_ExecutesAsPiet(CancellationToken CancellationToken)
    {
        // For image sources --piet-plus-plus only selects the ascii-piet++
        // output format; the image is parsed and executed as Piet.
        var path = FindFileInRepository("samples", "Generator.UseConsole", "samples", "hello-world.png");
        using var writer = new StringWriter(new StringBuilder());
        await Assert.That(RunAsync([path, "--piet-plus-plus"], writer: writer, cancellationToken: CancellationToken)).IsEqualTo(0);
        await Assert.That(writer.ToString().TrimEnd('\r', '\n')).IsEqualTo("Hello, world!");
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_AsciiPietPlusPlusTextOption_WithAlternateEolMarker_Executes(CancellationToken CancellationToken)
    {
        using var writer = new StringWriter(new StringBuilder());
        await Assert.That(RunAsync(["--ascii-piet-text", "~@", "--piet-plus-plus"], writer: writer, cancellationToken: CancellationToken)).IsEqualTo(0);
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_AsciiPietPlusPlusTextWithAsciiPietOption_WritesAsciiPietPlusPlusText(CancellationToken CancellationToken)
    {
        // '~' = White (index 63), '|' = EOL
        using var writer = new StringWriter(new StringBuilder());

        await Assert.That(RunAsync(["--ascii-piet-text", "~|", "--piet-plus-plus", "--ascii-piet"], writer: writer, cancellationToken: CancellationToken)).IsEqualTo(0);
        await Assert.That(writer.ToString())
            .EndsWith("|");
    }


    [Test]
    [NotInParallel]
    public async Task RunAsync_ParseInlineText_OutputImagePng_RoundTrips(CancellationToken CancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        try
        {
            await Assert.That(RunAsync(
                ["parse", "--ascii-piet-text", "l_ C", "--output-image", path, "--image-codel-size", "3"],
                cancellationToken: CancellationToken)).IsEqualTo(0);
            await Assert.That(File.Exists(path)).IsTrue();
            using var writer = new StringWriter(new StringBuilder());
            await Assert.That(RunAsync(
                ["parse", path, "--codel-size", "3"], writer, cancellationToken: CancellationToken)).IsEqualTo(0);
            await Assert.That(writer.ToString()).IsEqualTo("l_ C");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_ParseInlineText_OutputImagePpm(CancellationToken CancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.ppm");
        try
        {
            await Assert.That(RunAsync(
                ["parse", "--ascii-piet-text", "_", "--output-image", path],
                cancellationToken: CancellationToken)).IsEqualTo(0);
            await Assert.That(await File.ReadAllTextAsync(path, CancellationToken))
                .StartsWith("P3\n10 10\n255\n");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_RootOutputImage_FromInlineText(CancellationToken CancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        try
        {
            await Assert.That(RunAsync(
                ["--ascii-piet-text", "~|", "--piet-plus-plus", "--output-image", path],
                cancellationToken: CancellationToken)).IsEqualTo(0);
            using var writer = new StringWriter(new StringBuilder());
            await Assert.That(RunAsync(
                ["parse", path, "--piet-plus-plus", "--codel-size", "10"],
                writer, cancellationToken: CancellationToken)).IsEqualTo(0);
            await Assert.That(writer.ToString()).IsEqualTo("~|");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_ParsePietPlusPlusTextFile_OutputImage(CancellationToken CancellationToken)
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.txt");
        var imagePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        try
        {
            await File.WriteAllTextAsync(sourcePath, "20| c|", CancellationToken);
            await Assert.That(RunAsync(
                ["parse", sourcePath, "--piet-plus-plus", "--output-image", imagePath, "--image-codel-size", "1"],
                cancellationToken: CancellationToken)).IsEqualTo(0);
            using var writer = new StringWriter(new StringBuilder());
            await Assert.That(RunAsync(
                ["parse", imagePath, "--piet-plus-plus"], writer, cancellationToken: CancellationToken)).IsEqualTo(0);
            await Assert.That(writer.ToString()).IsEqualTo("20| c|");
        }
        finally
        {
            if (File.Exists(sourcePath)) File.Delete(sourcePath);
            if (File.Exists(imagePath)) File.Delete(imagePath);
        }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_ParseAsciiPietPlusPlusFile_OutputImage(CancellationToken CancellationToken)
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.appp");
        var imagePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        try
        {
            await File.WriteAllTextAsync(sourcePath, "~|", CancellationToken);
            await Assert.That(RunAsync(
                ["parse", sourcePath, "--output-image", imagePath, "--image-codel-size", "1"],
                cancellationToken: CancellationToken)).IsEqualTo(0);
            await Assert.That(File.Exists(imagePath)).IsTrue();
        }
        finally
        {
            if (File.Exists(sourcePath)) File.Delete(sourcePath);
            if (File.Exists(imagePath)) File.Delete(imagePath);
        }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_ParseImageAsPietPlusPlus_OutputImage_RejectsPietColors(CancellationToken CancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        var imagePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        try
        {
            WritePng(path, 1, 1, bitmap => bitmap.SetPixel(0, 0, new SKColor(255, 192, 192)));
            var threw = false;
            try
            {
                var exitCode = await RunAsync(
                    ["parse", path, "--piet-plus-plus", "--output-image", imagePath],
                    cancellationToken: CancellationToken);
                threw = exitCode != 0;
            }
            catch (InvalidDataException)
            {
                threw = true;
            }
            await Assert.That(threw).IsTrue();
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(imagePath)) File.Delete(imagePath);
        }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_ParseOutputImage_UnsupportedExtension_Throws(CancellationToken CancellationToken)
    {
        var threw = false;
        try
        {
            var exitCode = await RunAsync(
                ["parse", "--ascii-piet-text", "_", "--output-image", "out.bmp"],
                cancellationToken: CancellationToken);
            threw = exitCode != 0;
        }
        catch (ArgumentException)
        {
            threw = true;
        }
        await Assert.That(threw).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task Run_ParseWithoutPathOrText_ReturnsNonZero()
        => await Assert.That(Run(["parse"])).IsNotEqualTo(0);

    [Test]
    [NotInParallel]
    public async Task Run_ParseWithPathAndText_ReturnsNonZero()
    {
        var path = FindFileInRepository("samples", "Generator.UseConsole", "samples", "no-op.png");
        await Assert.That(Run(["parse", path, "--ascii-piet-text", "_"])).IsNotEqualTo(0);
    }

    [Test]
    [NotInParallel]
    public async Task Run_RootAsciiPietAndOutputImage_ReturnsNonZero()
        => await Assert.That(Run(
            ["--ascii-piet-text", "_", "--ascii-piet", "--output-image", "out.png"]))
            .IsNotEqualTo(0);

    [Test]
    [NotInParallel]
    // The PNG bytes go to the real standard output stream.
    public async Task RunAsync_ParseOutputImageDash_WritesPngToStdout(CancellationToken CancellationToken)
        => await Assert.That(RunAsync(
            ["parse", "--ascii-piet-text", "_", "--output-image", "-", "--image-codel-size", "1"],
            cancellationToken: CancellationToken)).IsEqualTo(0);

    [Test]
    [NotInParallel]
    public async Task RunAsync_ParseWhitespaceOnlyText_OutputImage(CancellationToken CancellationToken)
    {
        // A single space is a valid black codel.
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        try
        {
            await Assert.That(RunAsync(
                ["parse", "--ascii-piet-text", " ", "--output-image", path, "--image-codel-size", "1"],
                cancellationToken: CancellationToken)).IsEqualTo(0);
            await Assert.That(File.Exists(path)).IsTrue();
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_ParseAsciiPietPlusPlusFileWithoutFlag_WritesAsciiPietPlusPlus(CancellationToken CancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.appp");
        try
        {
            await File.WriteAllTextAsync(path, "~|", CancellationToken);
            using var writer = new StringWriter(new StringBuilder());
            await Assert.That(RunAsync(["parse", path], writer, cancellationToken: CancellationToken)).IsEqualTo(0);
            await Assert.That(writer.ToString()).IsEqualTo("~|");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Test]
    [NotInParallel]
    public async Task RunAsync_NonAsciiInlineText_ReturnsNonZero(CancellationToken CancellationToken)
        => await Assert.That(RunAsync(
            ["parse", "--ascii-piet-text", "\u3000"], cancellationToken: CancellationToken))
            .IsNotEqualTo(0);

    static string FindFileInRepository(params string[] relativeParts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, Path.Combine(relativeParts));
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }
        throw new FileNotFoundException($"Could not find file: {Path.Combine(relativeParts)}");
    }

    static void WritePng(string path, int width, int height, Action<SKBitmap> configureBitmap)
    {
        using var bitmap = new SKBitmap(width, height);
        configureBitmap(bitmap);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("Failed to encode test PNG image.");
        File.WriteAllBytes(path, data.ToArray());
    }
}
