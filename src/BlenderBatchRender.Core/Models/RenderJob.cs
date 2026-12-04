using System.Text.Json.Serialization;

namespace BlenderBatchRender.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter<RenderMode>))]
public enum RenderMode
{
    /// <summary>Render full animation using the frame range saved in the .blend file (-a).</summary>
    Animation,

    /// <summary>Render a specific frame range (-s start -e end [-j step] -a). Start or End may be omitted to use the .blend value.</summary>
    FrameRange,

    /// <summary>Render a single frame or custom frame list (-f 1 or -f 1,5,10 or -f 1..10).</summary>
    SingleOrCustomFrames
}

[JsonConverter(typeof(JsonStringEnumConverter<RenderJobStatus>))]
public enum RenderJobStatus
{
    Queued,
    Rendering,
    Completed,
    Failed,
    Cancelled,
    Skipped
}

public sealed class RenderJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string FilePath { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;

    public RenderMode Mode { get; set; } = RenderMode.Animation;
    public int? StartFrame { get; set; } = 1;
    public int? EndFrame { get; set; } = 250;
    public int FrameStep { get; set; } = 1;
    public string FrameSpec { get; set; } = "1";

    // Output override settings
    public bool OverrideOutput { get; set; }
    public string OutputPath { get; set; } = string.Empty;
    public string OutputFileNamePattern { get; set; } = "{name}_####";
    public bool CreateSubfolderPerFile { get; set; } = true;
    public string OutputFormat { get; set; } = string.Empty;
    public int? ResolutionX { get; set; }
    public int? ResolutionY { get; set; }
    public int? ResolutionPercent { get; set; }
    public int? SamplesOverride { get; set; }
    public bool SkipExistingFrames { get; set; }
    public bool TransparentBackground { get; set; }

    public string RenderEngine { get; set; } = string.Empty;
    public string CyclesDevice { get; set; } = string.Empty;
    public string SceneName { get; set; } = string.Empty;
    public string ExtraArgs { get; set; } = string.Empty;
    public string BlenderExecutablePath { get; set; } = string.Empty;

    [JsonIgnore]
    public RenderJobStatus Status { get; set; } = RenderJobStatus.Queued;

    [JsonIgnore]
    public string FileName
    {
        get
        {
            if (string.IsNullOrWhiteSpace(FilePath)) return string.Empty;
            var idx = FilePath.LastIndexOfAny(['\\', '/']);
            return idx >= 0 ? FilePath[(idx + 1)..] : FilePath;
        }
    }

    [JsonIgnore]
    public string FileStem
    {
        get
        {
            var name = FileName;
            if (string.IsNullOrWhiteSpace(name)) return "render";
            var dot = name.LastIndexOf('.');
            return dot > 0 ? name[..dot] : name;
        }
    }

    [JsonIgnore]
    public string DirectoryPath
    {
        get
        {
            if (string.IsNullOrWhiteSpace(FilePath)) return string.Empty;
            var idx = FilePath.LastIndexOfAny(['\\', '/']);
            return idx > 0 ? FilePath[..idx] : string.Empty;
        }
    }

    public RenderJob Clone() => new()
    {
        Id = Guid.NewGuid(),
        FilePath = FilePath,
        IsEnabled = IsEnabled,
        Mode = Mode,
        StartFrame = StartFrame,
        EndFrame = EndFrame,
        FrameStep = FrameStep,
        FrameSpec = FrameSpec,
        OverrideOutput = OverrideOutput,
        OutputPath = OutputPath,
        OutputFileNamePattern = OutputFileNamePattern,
        CreateSubfolderPerFile = CreateSubfolderPerFile,
        OutputFormat = OutputFormat,
        ResolutionX = ResolutionX,
        ResolutionY = ResolutionY,
        ResolutionPercent = ResolutionPercent,
        SamplesOverride = SamplesOverride,
        SkipExistingFrames = SkipExistingFrames,
        TransparentBackground = TransparentBackground,
        RenderEngine = RenderEngine,
        CyclesDevice = CyclesDevice,
        SceneName = SceneName,
        ExtraArgs = ExtraArgs,
        BlenderExecutablePath = BlenderExecutablePath,
        Status = RenderJobStatus.Queued
    };
}
