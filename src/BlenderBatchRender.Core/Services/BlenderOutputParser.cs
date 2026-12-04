using System.Text.RegularExpressions;
using BlenderBatchRender.Core.Models;

namespace BlenderBatchRender.Core.Services;

public sealed record BlenderProgressUpdate(
    int? CurrentFrame,
    int? CurrentSample,
    int? TotalSamples,
    string? RemainingTime,
    string? MemoryUsage,
    string? LastSavedFile,
    bool IsError,
    string? SummaryText);

public static partial class BlenderOutputParser
{
    [GeneratedRegex(@"Fra:(-?\d+)")]
    private static partial Regex FrameRegex();

    [GeneratedRegex(@"Sample\s+(\d+)/(\d+)")]
    private static partial Regex SampleRegex();

    [GeneratedRegex(@"(?:Path Tracing Tile|Rendered)\s+(\d+)/(\d+)")]
    private static partial Regex TileRegex();

    [GeneratedRegex(@"Remaining:([0-9:.]+)")]
    private static partial Regex RemainingRegex();

    [GeneratedRegex(@"Mem:([0-9.]+[A-Za-z]+)")]
    private static partial Regex MemRegex();

    [GeneratedRegex(@"Saved:\s*'([^']+)'")]
    private static partial Regex SavedRegex();

    public static BlenderProgressUpdate? ParseLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return null;

        int? frame = null;
        int? curSample = null;
        int? totalSamples = null;
        string? remaining = null;
        string? mem = null;
        string? saved = null;

        var frameMatch = FrameRegex().Match(line);
        if (frameMatch.Success && int.TryParse(frameMatch.Groups[1].Value, out var f))
            frame = f;

        var sampleMatch = SampleRegex().Match(line);
        if (sampleMatch.Success &&
            int.TryParse(sampleMatch.Groups[1].Value, out var cs) &&
            int.TryParse(sampleMatch.Groups[2].Value, out var ts))
        {
            curSample = cs;
            totalSamples = ts;
        }
        else
        {
            var tileMatch = TileRegex().Match(line);
            if (tileMatch.Success &&
                int.TryParse(tileMatch.Groups[1].Value, out var ct) &&
                int.TryParse(tileMatch.Groups[2].Value, out var tt))
            {
                curSample = ct;
                totalSamples = tt;
            }
        }

        var remMatch = RemainingRegex().Match(line);
        if (remMatch.Success)
            remaining = remMatch.Groups[1].Value;

        var memMatch = MemRegex().Match(line);
        if (memMatch.Success)
            mem = memMatch.Groups[1].Value;

        var savedMatch = SavedRegex().Match(line);
        if (savedMatch.Success)
            saved = savedMatch.Groups[1].Value;

        var isError = line.Contains("Error:", StringComparison.OrdinalIgnoreCase) ||
                      line.Contains("EXCEPTION_ACCESS_VIOLATION", StringComparison.OrdinalIgnoreCase) ||
                      line.Contains("Failed to read blend file", StringComparison.OrdinalIgnoreCase);

        if (frame is null && curSample is null && saved is null && !isError)
            return null;

        var parts = new List<string>();
        if (frame.HasValue)
            parts.Add($"Fra {frame.Value}");
        if (curSample.HasValue && totalSamples.HasValue && totalSamples.Value > 0)
            parts.Add($"Sample {curSample}/{totalSamples}");
        if (!string.IsNullOrWhiteSpace(remaining))
            parts.Add($"ETA {remaining}");
        if (saved is not null)
            parts.Add($"Saved {Path.GetFileName(saved)}");

        var summary = parts.Count > 0 ? string.Join(" · ", parts) : (isError ? line.Trim() : null);

        return new BlenderProgressUpdate(frame, curSample, totalSamples, remaining, mem, saved, isError, summary);
    }

    /// <summary>
    /// Computes an estimated 0..100 progress percentage for a job given the latest parsed update.
    /// Returns null if the total frame count is unknown (e.g. .blend animation range).
    /// </summary>
    public static double? EstimateJobProgressPercent(RenderJob job, BlenderProgressUpdate update, int completedFramesCount)
    {
        if (job.Mode == RenderMode.FrameRange && job.StartFrame.HasValue && job.EndFrame.HasValue)
        {
            var start = job.StartFrame.Value;
            var end = Math.Max(start, job.EndFrame.Value);
            var step = Math.Max(1, job.FrameStep);
            var totalFrames = Math.Max(1, ((end - start) / step) + 1);

            double frameFraction = 0;
            if (update.CurrentSample.HasValue && update.TotalSamples is > 0)
                frameFraction = Math.Clamp((double)update.CurrentSample.Value / update.TotalSamples.Value, 0, 1);

            double frameIndex = completedFramesCount;
            if (update.CurrentFrame.HasValue && update.CurrentFrame.Value >= start)
            {
                frameIndex = Math.Max(frameIndex, (update.CurrentFrame.Value - start) / (double)step);
            }

            return Math.Clamp(((frameIndex + frameFraction) / totalFrames) * 100.0, 0, 100);
        }

        if (job.Mode == RenderMode.SingleOrCustomFrames)
        {
            var isSingleFrame = int.TryParse(job.FrameSpec?.Trim(), out _);
            if (isSingleFrame && update.CurrentSample.HasValue && update.TotalSamples is > 0)
            {
                return Math.Clamp((double)update.CurrentSample.Value / update.TotalSamples.Value * 100.0, 0, 100);
            }
        }

        return null;
    }
}
