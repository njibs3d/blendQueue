using System.Text.Json.Serialization;

namespace BlenderBatchRender.Core.Models;

/// <summary>
/// Persisted discovery metadata written to %APPDATA%\blendQueue\bridge.json so the
/// Blender add-on (and secondary blendQueue launches) can locate the executable and
/// connect to a running instance over localhost IPC.
/// </summary>
public sealed class BridgeInfo
{
    public int ProtocolVersion { get; set; } = 1;
    public string ExecutablePath { get; set; } = string.Empty;
    public int Port { get; set; }
    public string Token { get; set; } = string.Empty;
    public int Pid { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Structured job payload sent from the Blender add-on or CLI into blendQueue.
/// </summary>
public sealed class BridgeJobPayload
{
    public string FilePath { get; set; } = string.Empty;
    public string? BlenderExecutablePath { get; set; }
    public string? SceneName { get; set; }
    public RenderMode? Mode { get; set; }
    public int? StartFrame { get; set; }
    public int? EndFrame { get; set; }
    public int? FrameStep { get; set; }
    public string? FrameSpec { get; set; }
    public string? SourceApp { get; set; }
}

/// <summary>
/// Request sent over loopback TCP from the Blender add-on or a secondary blendQueue instance.
/// </summary>
public sealed class BridgeRequest
{
    public string Token { get; set; } = string.Empty;
    public string Action { get; set; } = "add";
    public bool FocusWindow { get; set; } = true;
    public List<BridgeJobPayload> Jobs { get; set; } = [];
    public List<string> RawPaths { get; set; } = [];

    [JsonIgnore]
    public bool HasItems => Jobs.Count > 0 || RawPaths.Count > 0;
}

/// <summary>
/// Response returned by the running blendQueue bridge server.
/// </summary>
public sealed class BridgeResponse
{
    public bool Ok { get; set; }
    public string Message { get; set; } = string.Empty;
    public int AddedCount { get; set; }
    public int QueueCount { get; set; }
    public string AppVersion { get; set; } = string.Empty;
}
