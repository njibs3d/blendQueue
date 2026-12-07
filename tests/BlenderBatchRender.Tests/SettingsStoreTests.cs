using BlenderBatchRender.Core.Models;
using BlenderBatchRender.Core.Services;
using Xunit;

namespace BlenderBatchRender.Tests;

public class SettingsStoreTests
{
    [Fact]
    public void SaveAndLoadSettings_RoundTripsEnumsAndPathsViaSourceGeneratedJson()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"bq_settings_{Guid.NewGuid():N}.json");
        try
        {
            var original = new AppSettings
            {
                BlenderExecutablePath = @"C:\Program Files\Blender Foundation\Blender 4.3\blender.exe",
                CustomBlenderPaths = [@"N:\APP\Blender\blender.exe", @"D:\Tools\Blender 3.6\blender.exe"],
                ContinueOnError = false,
                KeepExternalCmdOpen = false,
                PostRenderAction = PostRenderAction.Beep
            };

            SettingsStore.SaveSettings(original, tempFile);
            var loaded = SettingsStore.LoadSettings(tempFile);

            Assert.Equal(original.BlenderExecutablePath, loaded.BlenderExecutablePath);
            Assert.Equal(2, loaded.CustomBlenderPaths.Count);
            Assert.Equal(@"N:\APP\Blender\blender.exe", loaded.CustomBlenderPaths[0]);
            Assert.False(loaded.ContinueOnError);
            Assert.False(loaded.KeepExternalCmdOpen);
            Assert.Equal(PostRenderAction.Beep, loaded.PostRenderAction);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void SaveAndLoadQueue_RoundTripsOpenEndedAndBoundedFrameRanges()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"bq_queue_{Guid.NewGuid():N}.json");
        try
        {
            var doc = new QueueDocument
            {
                BlenderExecutablePath = @"C:\Blender\blender.exe",
                Jobs =
                [
                    new RenderJob
                    {
                        FilePath = @"D:\Shots\shot1.blend",
                        Mode = RenderMode.FrameRange,
                        StartFrame = 50,
                        EndFrame = 150,
                        FrameStep = 2,
                        CyclesDevice = "OPTIX",
                        BlenderExecutablePath = @"N:\APP\Blender\blender.exe",
                        OverrideOutput = true,
                        OutputPath = @"D:\Out",
                        OutputFormat = "MP4_H264",
                        ResolutionX = 1920,
                        ResolutionY = 1080
                    },
                    new RenderJob
                    {
                        FilePath = @"D:\Shots\shot2.blend",
                        Mode = RenderMode.FrameRange,
                        StartFrame = 80,
                        EndFrame = null
                    }
                ]
            };

            SettingsStore.SaveQueue(tempFile, doc);
            var loaded = SettingsStore.LoadQueue(tempFile);

            Assert.Equal(2, loaded.Jobs.Count);
            Assert.Equal(RenderMode.FrameRange, loaded.Jobs[0].Mode);
            Assert.Equal(50, loaded.Jobs[0].StartFrame);
            Assert.Equal(150, loaded.Jobs[0].EndFrame);
            Assert.Equal(2, loaded.Jobs[0].FrameStep);
            Assert.Equal("OPTIX", loaded.Jobs[0].CyclesDevice);
            Assert.Equal(@"N:\APP\Blender\blender.exe", loaded.Jobs[0].BlenderExecutablePath);
            Assert.True(loaded.Jobs[0].OverrideOutput);
            Assert.Equal("MP4_H264", loaded.Jobs[0].OutputFormat);
            Assert.Equal(1920, loaded.Jobs[0].ResolutionX);
            Assert.Equal(80, loaded.Jobs[1].StartFrame);
            Assert.Null(loaded.Jobs[1].EndFrame);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }
}
