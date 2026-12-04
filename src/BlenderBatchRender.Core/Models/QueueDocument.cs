namespace BlenderBatchRender.Core.Models;

public sealed class QueueDocument
{
    public int FormatVersion { get; set; } = 1;
    public DateTime SavedAtUtc { get; set; } = DateTime.UtcNow;
    public string? BlenderExecutablePath { get; set; }
    public List<RenderJob> Jobs { get; set; } = [];
}
