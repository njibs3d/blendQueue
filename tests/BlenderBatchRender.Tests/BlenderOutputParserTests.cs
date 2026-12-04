using BlenderBatchRender.Core.Models;
using BlenderBatchRender.Core.Services;
using Xunit;

namespace BlenderBatchRender.Tests;

public class BlenderOutputParserTests
{
    [Fact]
    public void ParseLine_CyclesSampleProgress_ExtractsFrameSampleEtaAndMemory()
    {
        var line = "Fra:12 Mem:145.32M (Peak 160.12M) | Time:00:05.23 | Remaining:00:12.45 | Mem:22.10M, Peak:22.10M | Scene, ViewLayer | Sample 64/128";
        var update = BlenderOutputParser.ParseLine(line);

        Assert.NotNull(update);
        Assert.Equal(12, update.CurrentFrame);
        Assert.Equal(64, update.CurrentSample);
        Assert.Equal(128, update.TotalSamples);
        Assert.Equal("00:12.45", update.RemainingTime);
        Assert.Equal("145.32M", update.MemoryUsage);
        Assert.False(update.IsError);
        Assert.Contains("Fra 12", update.SummaryText);
        Assert.Contains("Sample 64/128", update.SummaryText);
    }

    [Fact]
    public void ParseLine_SavedFrame_ExtractsFilePath()
    {
        var line = "Saved: 'C:\\Renders\\shot_0012.png'";
        var update = BlenderOutputParser.ParseLine(line);

        Assert.NotNull(update);
        Assert.Equal(@"C:\Renders\shot_0012.png", update.LastSavedFile);
        Assert.False(update.IsError);
    }

    [Fact]
    public void EstimateJobProgressPercent_FrameRangeWithSamples_ComputesAccuratePercentage()
    {
        var job = new RenderJob
        {
            Mode = RenderMode.FrameRange,
            StartFrame = 1,
            EndFrame = 10,
            FrameStep = 1
        };

        // Frame 6 (5 completed frames) at 50% samples => 5.5 / 10 = 55%
        var update = new BlenderProgressUpdate(6, 50, 100, null, null, null, false, null);
        var pct = BlenderOutputParser.EstimateJobProgressPercent(job, update, completedFramesCount: 5);

        Assert.NotNull(pct);
        Assert.Equal(55.0, pct.Value, precision: 2);
    }

    [Fact]
    public void ParseLine_ErrorLine_MarksIsErrorTrue()
    {
        var line = "Error: Failed to read blend file 'missing.blend': No such file or directory";
        var update = BlenderOutputParser.ParseLine(line);

        Assert.NotNull(update);
        Assert.True(update.IsError);
    }
}
