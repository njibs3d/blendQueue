using System.Text.Json.Serialization;
using BlenderBatchRender.Core.Models;

namespace BlenderBatchRender.Core.Services;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(QueueDocument))]
[JsonSerializable(typeof(RenderJob))]
[JsonSerializable(typeof(List<RenderJob>))]
[JsonSerializable(typeof(BridgeInfo))]
[JsonSerializable(typeof(BridgeJobPayload))]
[JsonSerializable(typeof(List<BridgeJobPayload>))]
[JsonSerializable(typeof(BridgeRequest))]
[JsonSerializable(typeof(BridgeResponse))]
internal partial class AppJsonContext : JsonSerializerContext
{
}

[JsonSourceGenerationOptions(
    WriteIndented = false,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(BridgeInfo))]
[JsonSerializable(typeof(BridgeJobPayload))]
[JsonSerializable(typeof(List<BridgeJobPayload>))]
[JsonSerializable(typeof(BridgeRequest))]
[JsonSerializable(typeof(BridgeResponse))]
internal partial class BridgeWireJsonContext : JsonSerializerContext
{
}
