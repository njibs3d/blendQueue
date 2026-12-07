using System.Text.Json;
using BlenderBatchRender.Core.Models;

namespace BlenderBatchRender.Core.Services;

/// <summary>
/// Parses command-line arguments passed to blendQueue.exe (either from Explorer drag-and-drop
/// or auto-launched by the Blender add-on) into a structured BridgeRequest.
/// </summary>
public static class StartupArgumentsParser
{
    public static BridgeRequest Parse(IReadOnlyList<string>? args)
    {
        var request = new BridgeRequest
        {
            Action = "add",
            FocusWindow = true
        };

        if (args is null || args.Count == 0)
        {
            request.Action = "focus";
            return request;
        }

        string? blenderExe = null;
        string? sceneName = null;
        RenderMode? mode = null;
        int? startFrame = null;
        int? endFrame = null;
        int? frameStep = null;
        string? frameSpec = null;
        string? sourceApp = null;
        string? jobJsonPath = null;
        var deleteJobJson = false;
        var positionalPaths = new List<string>();

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (string.IsNullOrWhiteSpace(arg))
                continue;

            switch (arg)
            {
                case "--blender" when i + 1 < args.Count:
                    blenderExe = args[++i].Trim();
                    break;
                case "--scene" when i + 1 < args.Count:
                    sceneName = args[++i].Trim();
                    break;
                case "--mode" when i + 1 < args.Count:
                    mode = ParseRenderMode(args[++i]);
                    break;
                case "--start" when i + 1 < args.Count:
                    if (int.TryParse(args[++i].Trim(), out var s))
                        startFrame = s;
                    break;
                case "--end" when i + 1 < args.Count:
                    if (int.TryParse(args[++i].Trim(), out var e))
                        endFrame = e;
                    break;
                case "--step" when i + 1 < args.Count:
                    if (int.TryParse(args[++i].Trim(), out var step) && step >= 1)
                        frameStep = step;
                    break;
                case "--frames" when i + 1 < args.Count:
                    frameSpec = args[++i].Trim();
                    break;
                case "--source" when i + 1 < args.Count:
                    sourceApp = args[++i].Trim();
                    break;
                case "--job-json" when i + 1 < args.Count:
                    jobJsonPath = args[++i].Trim();
                    break;
                case "--delete-job-json":
                    deleteJobJson = true;
                    break;
                case "--no-focus":
                    request.FocusWindow = false;
                    break;
                case "--focus":
                    request.FocusWindow = true;
                    break;
                default:
                    if (!arg.StartsWith("--", StringComparison.Ordinal))
                        positionalPaths.Add(arg);
                    break;
            }
        }

        if (!string.IsNullOrWhiteSpace(jobJsonPath) && File.Exists(jobJsonPath))
        {
            try
            {
                var json = File.ReadAllText(jobJsonPath);
                TryLoadJobJson(json, request);
            }
            catch
            {
                // Ignore malformed temp payload
            }
            finally
            {
                if (deleteJobJson)
                {
                    try { File.Delete(jobJsonPath); } catch { }
                }
            }
        }

        var hasMetadataOverrides =
            !string.IsNullOrWhiteSpace(blenderExe) ||
            !string.IsNullOrWhiteSpace(sceneName) ||
            mode.HasValue ||
            startFrame.HasValue ||
            endFrame.HasValue ||
            frameStep.HasValue ||
            !string.IsNullOrWhiteSpace(frameSpec) ||
            !string.IsNullOrWhiteSpace(sourceApp);

        foreach (var path in positionalPaths)
        {
            if (hasMetadataOverrides && BlenderLocator.IsBlendFile(path))
            {
                request.Jobs.Add(new BridgeJobPayload
                {
                    FilePath = path,
                    BlenderExecutablePath = blenderExe,
                    SceneName = sceneName,
                    Mode = mode,
                    StartFrame = startFrame,
                    EndFrame = endFrame,
                    FrameStep = frameStep,
                    FrameSpec = frameSpec,
                    SourceApp = sourceApp
                });
            }
            else
            {
                request.RawPaths.Add(path);
            }
        }

        if (!request.HasItems)
            request.Action = "focus";

        return request;
    }

    private static void TryLoadJobJson(string json, BridgeRequest target)
    {
        // Try full BridgeRequest first (if it has jobs/rawPaths), otherwise single BridgeJobPayload
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return;

        if (root.TryGetProperty("jobs", out _) || root.TryGetProperty("Jobs", out _) ||
            root.TryGetProperty("rawPaths", out _) || root.TryGetProperty("RawPaths", out _))
        {
            var loaded = JsonSerializer.Deserialize(json, BridgeWireJsonContext.Default.BridgeRequest);
            if (loaded is not null)
            {
                target.Jobs.AddRange(loaded.Jobs);
                target.RawPaths.AddRange(loaded.RawPaths);
                target.FocusWindow = loaded.FocusWindow;
            }
            return;
        }

        var single = JsonSerializer.Deserialize(json, BridgeWireJsonContext.Default.BridgeJobPayload);
        if (single is not null && !string.IsNullOrWhiteSpace(single.FilePath))
        {
            target.Jobs.Add(single);
        }
    }

    public static RenderMode? ParseRenderMode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return value.Trim().ToLowerInvariant() switch
        {
            "animation" or "full" or "a" => RenderMode.Animation,
            "range" or "framerange" or "frame_range" => RenderMode.FrameRange,
            "frames" or "single" or "current" or "custom" or "singleorcustomframes" => RenderMode.SingleOrCustomFrames,
            _ => null
        };
    }
}
