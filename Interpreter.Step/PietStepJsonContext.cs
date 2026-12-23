using System.Text.Json;
using System.Text.Json.Serialization;

namespace Esolang.Piet.Interpreter.Step;

/// <summary>
/// Source-generated JSON metadata for the shared step/run/state result
/// records (Native AOT safe), used by the <c>dotnet-piet</c> CLI's
/// <c>--json</c> output. The MCP server registers the same records in
/// its own context alongside the <c>piet_parse</c> types.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PietRunResult))]
[JsonSerializable(typeof(PietStepResult))]
[JsonSerializable(typeof(PietStepState))]
[JsonSerializable(typeof(PietStepPosition))]
[JsonSerializable(typeof(PietStepLastStep))]
[JsonSerializable(typeof(PietStepWaitingForInput))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(PietStateJson))]
[JsonSerializable(typeof(PietStateJsonState))]
[JsonSerializable(typeof(PietStateResult))]
[JsonSerializable(typeof(PietStateJsonValue))]
sealed partial class PietStepJsonContext : JsonSerializerContext;
