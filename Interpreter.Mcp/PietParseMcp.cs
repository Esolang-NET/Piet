using Esolang.Piet.Parser;
using Esolang.Piet.Processor;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Esolang.Piet.Interpreter.Mcp;

/// <summary>
/// One row of the character-to-color table in a
/// <see cref="PietParseResult"/>.
/// </summary>
/// <param name="Index">Color index.</param>
/// <param name="Name">Color name.</param>
/// <param name="Character">Text character for the color.</param>
/// <param name="EndOfLineCharacter">Ascii-piet end-of-line marker character, if any.</param>
/// <param name="Hex">Image color as <c>#RRGGBB</c>.</param>
/// <param name="Red">Red channel.</param>
/// <param name="Green">Green channel.</param>
/// <param name="Blue">Blue channel.</param>
public sealed record PietParseColorEntry(
    [property: JsonPropertyName("index")]
    [property: Description("Color index: the PietColor value for ascii-piet, or 0-63 for ascii-piet++ (red channel level * 16 + green * 4 + blue, each level 0-3).")]
    int Index,
    [property: JsonPropertyName("name")]
    [property: Description("Color name: kebab-case for ascii-piet (black, white, light-red, red, dark-magenta, and so on); for ascii-piet++ black, white, or r<R>g<G>b<B> with each channel level 0-3.")]
    string Name,
    [property: JsonPropertyName("character")]
    [property: Description("The single character representing this color in the text format. A space character is black in both formats.")]
    string Character,
    [property: JsonPropertyName("endOfLineCharacter")]
    [property: Description("Ascii-piet only: the character that represents this color and also ends the row (the uppercase counterpart, @ for black, _ for white). Null for ascii-piet++, whose rows end with | or @ regardless of color.")]
    string? EndOfLineCharacter,
    [property: JsonPropertyName("hex")]
    [property: Description("The exact image color as #RRGGBB. Image pixels must match one of these colors exactly to parse.")]
    string Hex,
    [property: JsonPropertyName("red")]
    [property: Description("Red channel of the image color (0-255).")]
    int Red,
    [property: JsonPropertyName("green")]
    [property: Description("Green channel of the image color (0-255).")]
    int Green,
    [property: JsonPropertyName("blue")]
    [property: Description("Blue channel of the image color (0-255).")]
    int Blue);

/// <summary>
/// Structured result of a single <c>piet_parse</c> MCP tool call.
/// The tool result also carries the converted text as a text
/// content block and, for text-to-image conversion, the PNG as an
/// image content block.
/// </summary>
/// <param name="Status">One of <c>completed</c>, <c>invalid_request</c>, <c>parse_error</c>, or <c>timeout</c>.</param>
/// <param name="Format">Text format of the conversion.</param>
/// <param name="Width">Program width in codels.</param>
/// <param name="Height">Program height in codels.</param>
/// <param name="Text">Canonical ascii-piet / ascii-piet++ text.</param>
/// <param name="ImageBase64">Base64 PNG for text-to-image conversion.</param>
/// <param name="ImageMimeType">MIME type of <paramref name="ImageBase64"/>.</param>
/// <param name="ImageWidth">PNG width in pixels.</param>
/// <param name="ImageHeight">PNG height in pixels.</param>
/// <param name="CodelSize">Codel size used.</param>
/// <param name="ColorTable">Character-to-color table for the format.</param>
/// <param name="Error">Error detail, or <see langword="null"/> on success.</param>
public sealed record PietParseResult(
    [property: JsonPropertyName("status")]
    [property: Description("Outcome of the conversion: completed, invalid_request, parse_error, or timeout. Always check this field: outcomes are reported in this structured result and do not set the MCP result's isError flag.")]
    string Status,
    [property: JsonPropertyName("format")]
    [property: Description("Text format of the conversion: ascii-piet or ascii-piet++.")]
    string Format,
    [property: JsonPropertyName("width")]
    [property: Description("Program width in codels, or null when no program was parsed.")]
    int? Width,
    [property: JsonPropertyName("height")]
    [property: Description("Program height in codels, or null when no program was parsed.")]
    int? Height,
    [property: JsonPropertyName("text")]
    [property: Description("Canonical ascii-piet / ascii-piet++ text of the program (trailing black codels trimmed per row; width/height carry the full dimensions), suitable as piet_run/piet_step source. Null when no program was parsed.")]
    string? Text,
    [property: JsonPropertyName("imageBase64")]
    [property: Description("Base64-encoded PNG image for a text-to-image conversion (also returned as an MCP image content block); null for image-to-text conversion or when no program was parsed.")]
    string? ImageBase64,
    [property: JsonPropertyName("imageMimeType")]
    [property: Description("MIME type of imageBase64 (image/png), or null when imageBase64 is null.")]
    string? ImageMimeType,
    [property: JsonPropertyName("imageWidth")]
    [property: Description("PNG width in pixels (width * codelSize), or null when imageBase64 is null.")]
    int? ImageWidth,
    [property: JsonPropertyName("imageHeight")]
    [property: Description("PNG height in pixels (height * codelSize), or null when imageBase64 is null.")]
    int? ImageHeight,
    [property: JsonPropertyName("codelSize")]
    [property: Description("Effective codel size: pixels per codel sampled from the input image, or pixels per codel in the output PNG.")]
    int CodelSize,
    [property: JsonPropertyName("colorTable")]
    [property: Description("The full character-to-color correspondence for the format, so text can be written and read without guessing: each entry maps a text character (and ascii-piet end-of-line marker) to a color name and exact image RGB color.")]
    PietParseColorEntry[] ColorTable,
    [property: JsonPropertyName("error")]
    [property: Description("Error or limit detail, or null when status is completed.")]
    string? Error);

/// <summary>
/// Source-generated JSON metadata for the <c>piet_parse</c> result
/// (Native AOT safe).
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PietParseResult))]
[JsonSerializable(typeof(PietParseColorEntry))]
[JsonSerializable(typeof(PietParseColorEntry[]))]
sealed partial class PietParseJsonContext : JsonSerializerContext;

/// <summary>
/// The <c>piet_parse</c> MCP tool: bidirectional conversion between
/// Piet images and ascii-piet / ascii-piet++ text.
/// </summary>
[McpServerToolType]
public static class PietParseMcpTools
{
    /// <summary>Maximum accepted image size in bytes.</summary>
    public const int MaxImageBytes = 1_048_576;
    /// <summary>Maximum accepted base64 image length in characters.</summary>
    public const int MaxImageBase64Length = 1_398_104;
    /// <summary>Maximum accepted image size in pixels (input or output).</summary>
    public const int MaxImagePixels = 16_777_216;
    /// <summary>Maximum accepted image dimension in pixels per axis.</summary>
    public const int MaxImageDimension = 1_000_000;
    /// <summary>Server-side cap for the codel size.</summary>
    public const int MaxCodelSize = 10_000;
    /// <summary>Default output codel size for text-to-image conversion.</summary>
    public const int DefaultOutputCodelSize = 10;

    /// <summary>
    /// Converts between a Piet image and ascii-piet / ascii-piet++
    /// text. Exactly one of <paramref name="source"/> (text to
    /// image) and <paramref name="imageBase64"/> (image to text)
    /// must be given.
    /// </summary>
    /// <param name="source">Ascii-piet / ascii-piet++ text to render as a PNG image.</param>
    /// <param name="imageBase64">Base64-encoded Piet image (PNG, GIF, PPM, JPEG, ...) to convert to text.</param>
    /// <param name="format">"ascii-piet" (default) or "ascii-piet++".</param>
    /// <param name="codelSize">Pixels per codel: sampled from the input image (default 1), or rendered into the output PNG (default 10).</param>
    /// <param name="timeoutMs">Conversion timeout in milliseconds (default 5000, capped at 30000).</param>
    /// <param name="cancellationToken">Cancellation token supplied by the MCP host.</param>
    /// <returns>The structured parse result, with text/image content blocks.</returns>
    [McpServerTool(
        Name = "piet_parse",
        Title = "Parse Piet",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(PietParseResult))]
    [Description("Convert between a Piet image and ascii-piet / ascii-piet++ text, in either direction. " +
        "Pass imageBase64 (base64-encoded PNG, GIF, PPM, JPEG, or another common image format; a data: URI is also accepted) to get the canonical ascii-piet text (or ascii-piet++ text with format \"ascii-piet++\", interpreting the image colors as Piet++ colors), suitable as piet_run/piet_step source. " +
        "Pass source (ascii-piet / ascii-piet++ text) instead to render it as a PNG image, returned both as an MCP image content block and as imageBase64 in the structured result, scaled by codelSize pixels per codel (default 10). " +
        "Exactly one of source and imageBase64 must be given. For image input, codelSize (default 1) is the pixels-per-codel sampling stride. " +
        "Image pixels must match the format's exact colors (see colorTable in the result, which always carries the full character-to-color correspondence for the format: character, ascii-piet end-of-line marker, color name, and exact #RRGGBB image color). " +
        "Ascii-piet in brief: space/@ is black, ?/_ is white, and the 18 command colors are a-f (dark), i-n (normal), q-v (light) in blue/green/cyan/red/magenta/yellow order, with the uppercase letter ending the row. " +
        "Ascii-piet++ in brief: space is black (index 0), 0-9/a-z/A-Z are indices 1-62, ~ is white (63), and | or @ ends the row. " +
        "Limits: source at most 1000000 characters and 1000000 expanded codels; image at most 1048576 bytes, 16777216 pixels, and 1000000 codels; output PNG at most 16777216 pixels. " +
        "Check the status field of the result for the outcome (completed, invalid_request, parse_error, timeout).")]
    public static async Task<CallToolResult> ParseAsync(
        [Description("Ascii-piet / ascii-piet++ source text to render as a PNG image, one character per codel. At most 1000000 characters and 1000000 expanded codels. Mutually exclusive with imageBase64.")] string? source = null,
        [Description("Base64-encoded Piet image (PNG, GIF, PPM, JPEG, ...) to convert to ascii-piet / ascii-piet++ text; a data: URI (data:image/png;base64,...) is also accepted. At most 1048576 decoded bytes, 16777216 pixels, and 1000000 codels. Mutually exclusive with source.")] string? imageBase64 = null,
        [Description("Text format: \"ascii-piet\" (default, standard Piet) or \"ascii-piet++\" (Piet++ language; image colors are then interpreted and rendered as Piet++ colors).")] string? format = null,
        [Description("Pixels per codel. For image input, the sampling stride (default 1); for text input, the scale of each codel in the output PNG (default 10). At most 10000, and the output image at most 16777216 pixels.")] int? codelSize = null,
        [Description("Conversion timeout in milliseconds, including image decoding and PNG encoding. Default 5000, capped at 30000.")] int? timeoutMs = null,
        CancellationToken cancellationToken = default)
    {
        var pietPlusPlus = false;
        if (!PietMcpTools.TryNormalizeFormat(format, out var formatPietPlusPlus))
            return Result(Invalid(
                pietPlusPlus, codelSize ?? (source is not null ? DefaultOutputCodelSize : 1),
                $"format must be \"{PietMcpTools.AsciiPietFormat}\" or \"{PietMcpTools.AsciiPietPlusPlusFormat}\"."));
        pietPlusPlus = formatPietPlusPlus ?? false;
        if (source is null == imageBase64 is null)
            return Result(Invalid(
                pietPlusPlus, codelSize ?? 1,
                "Exactly one of source and imageBase64 must be specified."));
        if (source is not null && source.Length > PietMcpTools.MaxSourceLength)
            return Result(Invalid(
                pietPlusPlus, codelSize ?? DefaultOutputCodelSize,
                $"source must be at most {PietMcpTools.MaxSourceLength} characters."));
        if (imageBase64 is not null && imageBase64.Length > MaxImageBase64Length + 40_000)
            return Result(Invalid(
                pietPlusPlus, codelSize ?? 1,
                $"imageBase64 must decode to at most {MaxImageBytes} bytes."));
        if (codelSize is <= 0 or > MaxCodelSize)
            return Result(Invalid(
                pietPlusPlus, codelSize ?? 1,
                $"codelSize must be between 1 and {MaxCodelSize}."));
        if (timeoutMs is <= 0)
            return Result(Invalid(
                pietPlusPlus, codelSize ?? (source is not null ? DefaultOutputCodelSize : 1),
                "timeoutMs must be positive when specified."));

        var effectiveCodelSize = codelSize
            ?? (source is not null ? DefaultOutputCodelSize : 1);
        var effectiveTimeoutMs = Math.Min(
            timeoutMs ?? PietMcpTools.DefaultTimeoutMs,
            PietMcpTools.TimeoutMsCap);
        return await Task.Run(
            () => ParseCore(
                source, imageBase64, pietPlusPlus, effectiveCodelSize,
                effectiveTimeoutMs, cancellationToken),
            CancellationToken.None).ConfigureAwait(false);
    }

    // Internal so tests can pass a pre-cancelled timeout token, as
    // with piet_run/piet_step cores.
    internal static CallToolResult ParseCore(
        string? source,
        string? imageBase64,
        bool pietPlusPlus,
        int codelSize,
        int timeoutMs,
        CancellationToken cancellationToken,
        CancellationToken? timeoutTokenOverride = null)
    {
        using var timeoutSource = timeoutTokenOverride is null
            ? new CancellationTokenSource(timeoutMs)
            : null;
        var timeoutToken = timeoutTokenOverride ?? timeoutSource!.Token;
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, timeoutToken);
        var token = linkedSource.Token;
        var language = pietPlusPlus
            ? LanguageType.PietPlusPlus
            : LanguageType.Piet;
        try
        {
            token.ThrowIfCancellationRequested();
            return source is not null
                ? TextToImage(source, pietPlusPlus, language, codelSize, token, timeoutToken, cancellationToken, timeoutMs)
                : ImageToText(imageBase64!, pietPlusPlus, language, codelSize, token);
        }
        catch (OperationCanceledException)
            when (timeoutToken.IsCancellationRequested
                && !cancellationToken.IsCancellationRequested)
        {
            return Result(new PietParseResult(
                "timeout", FormatName(pietPlusPlus), null, null, null,
                null, null, null, null, codelSize,
                ColorTable(pietPlusPlus),
                $"Conversion timed out after {timeoutMs} ms."));
        }
    }

    static CallToolResult TextToImage(
        string source,
        bool pietPlusPlus,
        LanguageType language,
        int codelSize,
        CancellationToken token,
        CancellationToken timeoutToken,
        CancellationToken cancellationToken,
        int timeoutMs)
    {
        if (!PietMcpTools.HasAcceptableDimensions(source, pietPlusPlus))
            return Result(Invalid(
                pietPlusPlus, codelSize,
                $"source expands to more than {PietMcpTools.MaxCodels} codels (width x height after row padding)."));
        var (program, parseStatus, parseError) = PietMcpTools.TryParseProgram(
            source, pietPlusPlus, token, timeoutToken, cancellationToken, timeoutMs);
        if (program is null)
        {
            return Result(new PietParseResult(
                parseStatus!, FormatName(pietPlusPlus), null, null, null,
                null, null, null, null, codelSize,
                ColorTable(pietPlusPlus), parseError));
        }
        var imageWidth = (long)program.Width * codelSize;
        var imageHeight = (long)program.Height * codelSize;
        if (imageWidth > MaxImageDimension || imageHeight > MaxImageDimension
            || imageWidth * imageHeight > MaxImagePixels)
            return Result(Invalid(
                pietPlusPlus, codelSize,
                $"output image would exceed {MaxImagePixels} pixels or {MaxImageDimension} pixels per axis; use a smaller codelSize."));
        var png = PietImageEncoder.EncodePng(program, language, codelSize, token);
        var text = PietStateToken.FormatSource(program, language);
        return Result(
            new PietParseResult(
                "completed", FormatName(pietPlusPlus),
                program.Width, program.Height, text,
                Convert.ToBase64String(png), "image/png",
                (int)imageWidth, (int)imageHeight, codelSize,
                ColorTable(pietPlusPlus), null),
            png);
    }

    static CallToolResult ImageToText(
        string imageBase64,
        bool pietPlusPlus,
        LanguageType language,
        int codelSize,
        CancellationToken token)
    {
        var base64 = StripDataUri(imageBase64);
        if (base64 is null)
            return Result(Invalid(
                pietPlusPlus, codelSize,
                $"imageBase64 must be base64 (or a data: URI) decoding to at most {MaxImageBytes} bytes."));
        // Line-wrapped base64 is accepted; whitespace does not
        // count against the length cap.
        base64 = string.Concat(base64.Where(static c => !char.IsWhiteSpace(c)));
        if (base64.Length > MaxImageBase64Length)
            return Result(Invalid(
                pietPlusPlus, codelSize,
                $"imageBase64 must decode to at most {MaxImageBytes} bytes."));
        var bytes = new byte[Math.Min(MaxImageBytes + 3, base64.Length / 4 * 3 + 3)];
        if (!Convert.TryFromBase64String(base64, bytes, out var byteCount))
            return Result(Invalid(
                pietPlusPlus, codelSize,
                "imageBase64 is not valid base64."));
        if (byteCount > MaxImageBytes)
            return Result(Invalid(
                pietPlusPlus, codelSize,
                $"imageBase64 must decode to at most {MaxImageBytes} bytes."));
        bytes = bytes[..byteCount];
        if (!PietParser.TryGetImageDimensions(bytes, out var width, out var height))
            return Result(ParseError(
                pietPlusPlus, codelSize,
                "imageBase64 does not contain a recognizable image (PNG, GIF, PPM, JPEG, ...)."));
        if (width > MaxImageDimension || height > MaxImageDimension
            || (long)width * height > MaxImagePixels)
            return Result(Invalid(
                pietPlusPlus, codelSize,
                $"image exceeds {MaxImagePixels} pixels or {MaxImageDimension} pixels per axis."));
        var codelWidth = width / codelSize;
        var codelHeight = height / codelSize;
        if (codelWidth < 1 || codelHeight < 1)
            return Result(ParseError(
                pietPlusPlus, codelSize,
                "image is smaller than one codel at the given codelSize."));
        if ((long)codelWidth * codelHeight > PietMcpTools.MaxCodels)
            return Result(Invalid(
                pietPlusPlus, codelSize,
                $"image expands to more than {PietMcpTools.MaxCodels} codels; use a larger codelSize."));
        token.ThrowIfCancellationRequested();
        if (!PietParser.TryParse(bytes, string.Empty, codelSize, language, out var program, token)
            || program.Width != codelWidth
            || program.Height != codelHeight)
            return Result(ParseError(
                pietPlusPlus, codelSize,
                $"image pixels do not match the {FormatName(pietPlusPlus)} colors (see colorTable)."));
        var text = PietStateToken.FormatSource(program, language);
        return Result(new PietParseResult(
            "completed", FormatName(pietPlusPlus),
            program.Width, program.Height, text,
            null, null, null, null, codelSize,
            ColorTable(pietPlusPlus), null));
    }

    static string? StripDataUri(string imageBase64)
    {
        var trimmed = imageBase64.Trim();
        if (!trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return trimmed;
        var comma = trimmed.IndexOf(',');
        if (comma < 0
            || !trimmed[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
            return null;
        return trimmed[(comma + 1)..];
    }

    static string FormatName(bool pietPlusPlus) => pietPlusPlus
        ? PietMcpTools.AsciiPietPlusPlusFormat
        : PietMcpTools.AsciiPietFormat;

    static PietParseColorEntry[] ColorTable(bool pietPlusPlus)
        => [.. PietColorTable.Entries(
                pietPlusPlus ? LanguageType.PietPlusPlus : LanguageType.Piet)
            .Select(entry => new PietParseColorEntry(
                entry.Index,
                entry.Name,
                entry.Character.ToString(),
                entry.EndOfLineCharacter?.ToString(),
                entry.Hex,
                entry.Red,
                entry.Green,
                entry.Blue))];

    static PietParseResult Invalid(bool pietPlusPlus, int codelSize, string error)
        => new(
            "invalid_request", FormatName(pietPlusPlus), null, null, null,
            null, null, null, null, codelSize, ColorTable(pietPlusPlus), error);

    static PietParseResult ParseError(bool pietPlusPlus, int codelSize, string error)
        => new(
            "parse_error", FormatName(pietPlusPlus), null, null, null,
            null, null, null, null, codelSize, ColorTable(pietPlusPlus), error);

    // Builds the MCP result: structured content always, a text
    // block carrying the converted text (or the error), and an
    // image block when a PNG was rendered. isError stays unset for
    // every outcome, matching piet_run/piet_step.
    static CallToolResult Result(PietParseResult result, byte[]? png = null)
    {
        var content = new List<ContentBlock>
        {
            new TextContentBlock
            {
                Text = result.Text ?? result.Error ?? result.Status,
            },
        };
        if (png is not null)
            content.Add(ImageContentBlock.FromBytes(png, "image/png"));
        return new CallToolResult
        {
            Content = content,
            StructuredContent = JsonSerializer.SerializeToElement(
                result, PietParseJsonContext.Default.PietParseResult),
            IsError = false,
        };
    }
}
