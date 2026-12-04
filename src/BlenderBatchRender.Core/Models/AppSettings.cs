using System.Text.Json.Serialization;

namespace BlenderBatchRender.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter<ExecutionMode>))]
public enum ExecutionMode
{
    /// <summary>Run headless Blender inside the built-in live terminal with real-time progress and cancel controls.</summary>
    IntegratedTerminal,

    /// <summary>Generate a .bat script and launch it in a visible Windows Command Prompt (cmd.exe) window.</summary>
    ExternalCmd
}

[JsonConverter(typeof(JsonStringEnumConverter<PostRenderAction>))]
public enum PostRenderAction
{
    None,
    Beep,
    OpenOutputFolder,
    Sleep,
    Shutdown
}

public sealed class AppSettings
{
    public string BlenderExecutablePath { get; set; } = string.Empty;
    public List<string> CustomBlenderPaths { get; set; } = [];
    public ExecutionMode ExecutionMode { get; set; } = ExecutionMode.IntegratedTerminal;
    public bool ContinueOnError { get; set; } = true;
    public bool AutoScrollTerminal { get; set; } = true;
    public bool KeepExternalCmdOpen { get; set; } = true;
    public PostRenderAction PostRenderAction { get; set; } = PostRenderAction.None;

    public RenderMode DefaultRenderMode { get; set; } = RenderMode.Animation;
    public int DefaultStartFrame { get; set; } = 1;
    public int DefaultEndFrame { get; set; } = 250;
    public int DefaultFrameStep { get; set; } = 1;
    public string DefaultFrameSpec { get; set; } = "1";
    public string DefaultOutputPath { get; set; } = string.Empty;
    public string DefaultOutputFormat { get; set; } = string.Empty;
    public string DefaultRenderEngine { get; set; } = string.Empty;
    public string DefaultCyclesDevice { get; set; } = string.Empty;
}
