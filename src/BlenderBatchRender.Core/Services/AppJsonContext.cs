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
internal partial class AppJsonContext : JsonSerializerContext
{
}
