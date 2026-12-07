using System.Text.Json.Serialization;

namespace BlenderBatchRender.Core.Models;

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
    public bool ContinueOnError { get; set; } = true;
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
