using ModelContextProtocol.Protocol;
using System.Text.Json;

namespace Esolang.Piet.Interpreter.Mcp.Tests;

public class PietParseMcpTests
{
    static JsonElement Structured(CallToolResult result)
        => result.StructuredContent
            ?? throw new InvalidOperationException("structuredContent missing");

    static string Status(CallToolResult result)
        => Structured(result).GetProperty("status").GetString()!;

    [Test]
    public async Task ParseAsync_TextToImage_ReturnsPngAndTable()
    {
        var result = await PietParseMcpTools.ParseAsync(source: "l_ C");
        await Assert.That(result.IsError).IsNotEqualTo(true);
        var structured = Structured(result);
        await Assert.That(structured.GetProperty("status").GetString()).IsEqualTo("completed");
        await Assert.That(structured.GetProperty("format").GetString()).IsEqualTo("ascii-piet");
        await Assert.That(structured.GetProperty("width").GetInt32()).IsEqualTo(2);
        await Assert.That(structured.GetProperty("height").GetInt32()).IsEqualTo(2);
        await Assert.That(structured.GetProperty("text").GetString()).IsEqualTo("l_ C");
        await Assert.That(structured.GetProperty("imageMimeType").GetString()).IsEqualTo("image/png");
        await Assert.That(structured.GetProperty("imageWidth").GetInt32()).IsEqualTo(20);
        await Assert.That(structured.GetProperty("imageHeight").GetInt32()).IsEqualTo(20);
        await Assert.That(structured.GetProperty("codelSize").GetInt32()).IsEqualTo(10);
        await Assert.That(structured.GetProperty("error").ValueKind).IsEqualTo(JsonValueKind.Null);
        var table = structured.GetProperty("colorTable");
        await Assert.That(table.GetArrayLength()).IsEqualTo(20);
        var red = table.EnumerateArray().Single(e => e.GetProperty("name").GetString() == "red");
        await Assert.That(red.GetProperty("character").GetString()).IsEqualTo("l");
        await Assert.That(red.GetProperty("endOfLineCharacter").GetString()).IsEqualTo("L");
        await Assert.That(red.GetProperty("hex").GetString()).IsEqualTo("#FF0000");
        var image = result.Content.OfType<ImageContentBlock>().Single();
        await Assert.That(image.MimeType).IsEqualTo("image/png");
        await Assert.That(Convert.ToBase64String(image.DecodedData.ToArray()))
            .IsEqualTo(structured.GetProperty("imageBase64").GetString());
        var text = result.Content.OfType<TextContentBlock>().Single();
        await Assert.That(text.Text).IsEqualTo("l_ C");
    }

    [Test]
    public async Task ParseAsync_ImageToText_RoundTrips()
    {
        var rendered = await PietParseMcpTools.ParseAsync(source: "l_ C", codelSize: 3);
        var base64 = Structured(rendered).GetProperty("imageBase64").GetString();
        var result = await PietParseMcpTools.ParseAsync(imageBase64: base64, codelSize: 3);
        var structured = Structured(result);
        await Assert.That(structured.GetProperty("status").GetString()).IsEqualTo("completed");
        await Assert.That(structured.GetProperty("text").GetString()).IsEqualTo("l_ C");
        await Assert.That(structured.GetProperty("width").GetInt32()).IsEqualTo(2);
        await Assert.That(structured.GetProperty("imageBase64").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(structured.GetProperty("imageMimeType").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(structured.GetProperty("imageWidth").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(structured.GetProperty("imageHeight").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(result.Content.OfType<ImageContentBlock>().Count()).IsEqualTo(0);
    }

    [Test]
    public async Task ParseAsync_PietPlusPlus_RoundTripsWithDataUri()
    {
        var rendered = await PietParseMcpTools.ParseAsync(
            source: "20| c|", format: "ascii-piet++", codelSize: 1);
        var structured = Structured(rendered);
        await Assert.That(structured.GetProperty("status").GetString()).IsEqualTo("completed");
        await Assert.That(structured.GetProperty("colorTable").GetArrayLength()).IsEqualTo(64);
        var base64 = structured.GetProperty("imageBase64").GetString();
        var result = await PietParseMcpTools.ParseAsync(
            imageBase64: $"data:image/png;base64,{base64}",
            format: "ascii-piet++");
        await Assert.That(Status(result)).IsEqualTo("completed");
        await Assert.That(Structured(result).GetProperty("text").GetString())
            .IsEqualTo("20| c|");
    }

    [Test]
    [NotInParallel]
    public async Task ParseAsync_InvalidRequests()
    {
        await Assert.That(Status(await PietParseMcpTools.ParseAsync()))
            .IsEqualTo("invalid_request");
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                source: "_", imageBase64: "AAAA")))
            .IsEqualTo("invalid_request");
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                source: "_", format: "png")))
            .IsEqualTo("invalid_request");
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                source: new string('_', PietMcpTools.MaxSourceLength + 1))))
            .IsEqualTo("invalid_request");
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                imageBase64: new string('A', PietParseMcpTools.MaxImageBase64Length + 40_001))))
            .IsEqualTo("invalid_request");
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                source: "_", codelSize: 0)))
            .IsEqualTo("invalid_request");
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                source: "_", codelSize: PietParseMcpTools.MaxCodelSize + 1)))
            .IsEqualTo("invalid_request");
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                source: "_", timeoutMs: 0)))
            .IsEqualTo("invalid_request");
        // Rectangle expansion over the codel cap.
        var wide = new string('t', 2000) + "T"
            + string.Concat(Enumerable.Repeat("tT", 600));
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(source: wide)))
            .IsEqualTo("invalid_request");
        // Output axis over the cap: 120000x1 codels at default codelSize 10.
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                source: new string('t', 119_999) + "T")))
            .IsEqualTo("invalid_request");
        // Output pixels over the cap: 2000x1 codels at codelSize 10000.
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                source: new string('t', 1999) + "T", codelSize: 10_000)))
            .IsEqualTo("invalid_request");
    }

    [Test]
    public async Task ParseAsync_ParseErrors()
    {
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(source: "x")))
            .IsEqualTo("parse_error");
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                imageBase64: Convert.ToBase64String("not an image"u8.ToArray()))))
            .IsEqualTo("parse_error");
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                imageBase64: "!!!not-base64!!!")))
            .IsEqualTo("invalid_request");
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                imageBase64: "data:image/png,AAAA")))
            .IsEqualTo("invalid_request");
        // Base64 past the length cap inside a data URI.
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                imageBase64: "data:image/png;base64,"
                    + new string('A', PietParseMcpTools.MaxImageBase64Length + 1))))
            .IsEqualTo("invalid_request");
        // Base64 at the length cap decoding past the byte cap.
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                imageBase64: new string('A', PietParseMcpTools.MaxImageBase64Length))))
            .IsEqualTo("invalid_request");
        // Image smaller than one codel.
        var rendered = await PietParseMcpTools.ParseAsync(source: "_", codelSize: 1);
        var base64 = Structured(rendered).GetProperty("imageBase64").GetString();
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                imageBase64: base64, codelSize: 2)))
            .IsEqualTo("parse_error");
        // Piet colors read as Piet++: light red #FFC0C0 is not a Piet++ color.
        var red = await PietParseMcpTools.ParseAsync(source: "T", codelSize: 1);
        var redBase64 = Structured(red).GetProperty("imageBase64").GetString();
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                imageBase64: redBase64, format: "ascii-piet++")))
            .IsEqualTo("parse_error");
    }

    [Test]
    [NotInParallel]
    public async Task ParseAsync_ImageCaps()
    {
        // 5000x4000 white PNG: pixels over the cap, bytes small.
        var big = RenderSolidPng(5000, 4000);
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                imageBase64: Convert.ToBase64String(big))))
            .IsEqualTo("invalid_request");
        // 2000x600 white PNG: pixels under the cap, codels over it.
        var wide = RenderSolidPng(2000, 600);
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                imageBase64: Convert.ToBase64String(wide))))
            .IsEqualTo("invalid_request");
        // Same image with a larger codel size fits.
        await Assert.That(Status(await PietParseMcpTools.ParseAsync(
                imageBase64: Convert.ToBase64String(wide), codelSize: 2)))
            .IsEqualTo("completed");
    }

    [Test]
    public async Task ParseCore_PreCancelledTimeout_ReportsTimeout()
    {
        using var timeout = new CancellationTokenSource();
        await timeout.CancelAsync();
        var result = PietParseMcpTools.ParseCore(
            "_", null, false, 10, 5000, CancellationToken.None, timeout.Token);
        await Assert.That(Status(result)).IsEqualTo("timeout");
    }

    [Test]
    public async Task ParseAsync_PreCancelledToken_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var cancelled = false;
        try
        {
            await PietParseMcpTools.ParseAsync(
                source: "_", cancellationToken: cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        await Assert.That(cancelled).IsTrue();
    }

    static byte[] RenderSolidPng(int width, int height)
    {
        using var bitmap = new SkiaSharp.SKBitmap(width, height);
        using var canvas = new SkiaSharp.SKCanvas(bitmap);
        canvas.Clear(SkiaSharp.SKColors.White);
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
