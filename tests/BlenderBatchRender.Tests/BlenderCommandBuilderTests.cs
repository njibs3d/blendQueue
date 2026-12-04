using BlenderBatchRender.Core.Models;
using BlenderBatchRender.Core.Services;
using Xunit;

namespace BlenderBatchRender.Tests;

public class BlenderCommandBuilderTests
{
    [Fact]
    public void BuildArguments_DefaultAnimation_EmitsBackgroundFileThenA()
    {
        var job = new RenderJob
        {
            FilePath = @"C:\Projects\My Scene\shot_01.blend",
            Mode = RenderMode.Animation
        };

        var args = BlenderCommandBuilder.BuildArguments(job);

        Assert.Equal(["-b", @"C:\Projects\My Scene\shot_01.blend", "-a"], args);
    }

    [Fact]
    public void BuildArguments_FullOverrides_RespectsBlenderLeftToRightOrder()
    {
        var job = new RenderJob
        {
            FilePath = @"C:\Scenes\hero.blend",
            SceneName = "MainScene",
            RenderEngine = "CYCLES",
            OutputPath = @"D:\Renders\hero_",
            OutputFormat = "OPEN_EXR",
            Mode = RenderMode.FrameRange,
            StartFrame = 10,
            EndFrame = 120,
            FrameStep = 2,
            CyclesDevice = "OPTIX",
            ExtraArgs = "-t 8 --python \"C:\\Scripts\\prep scene.py\" -- --custom-flag"
        };

        var args = BlenderCommandBuilder.BuildArguments(job);

        Assert.Equal(
            [
                "-b", @"C:\Scenes\hero.blend",
                "-S", "MainScene",
                "-E", "CYCLES",
                "-o", @"D:\Renders\hero_",
                "-F", "OPEN_EXR",
                "-t", "8",
                "--python", @"C:\Scripts\prep scene.py",
                "-s", "10",
                "-e", "120",
                "-j", "2",
                "-a",
                "--",
                "--cycles-device", "OPTIX",
                "--custom-flag"
            ],
            args);
    }

    [Fact]
    public void BuildArguments_SingleOrCustomFrames_UsesDashF()
    {
        var job = new RenderJob
        {
            FilePath = @"C:\a.blend",
            Mode = RenderMode.SingleOrCustomFrames,
            FrameSpec = "1,15,30..35"
        };

        var args = BlenderCommandBuilder.BuildArguments(job);

        Assert.Equal(["-b", @"C:\a.blend", "-f", "1,15,30..35"], args);
    }

    [Fact]
    public void BuildArguments_OpenEndedFrameRange_EmitsStartOnlyOrEndOnlyWithDashA()
    {
        var startOnly = new RenderJob
        {
            FilePath = @"C:\a.blend",
            Mode = RenderMode.FrameRange,
            StartFrame = 50,
            EndFrame = null
        };
        Assert.Equal(["-b", @"C:\a.blend", "-s", "50", "-a"], BlenderCommandBuilder.BuildArguments(startOnly));

        var endOnly = new RenderJob
        {
            FilePath = @"C:\a.blend",
            Mode = RenderMode.FrameRange,
            StartFrame = null,
            EndFrame = 120
        };
        Assert.Equal(["-b", @"C:\a.blend", "-e", "120", "-a"], BlenderCommandBuilder.BuildArguments(endOnly));
    }

    [Fact]
    public void FormatWindowsCommandLine_EscapesSpacesAndTrailingBackslashSafely()
    {
        var job = new RenderJob
        {
            FilePath = @"C:\My Renders\scene 01.blend",
            OutputPath = @"D:\Final Renders\",
            Mode = RenderMode.Animation
        };

        var cmd = BlenderCommandBuilder.FormatWindowsCommandLine(
            @"C:\Program Files\Blender Foundation\Blender 4.3\blender.exe",
            job);

        Assert.Contains("\"C:\\Program Files\\Blender Foundation\\Blender 4.3\\blender.exe\"", cmd);
        Assert.Contains("-b \"C:\\My Renders\\scene 01.blend\"", cmd);
        // Trailing backslash inside quotes MUST be doubled so CommandLineToArgvW doesn't escape the closing quote
        Assert.Contains("-o \"D:\\Final Renders\\\\\"", cmd);
        Assert.EndsWith(" -a", cmd);
    }

    [Fact]
    public void GenerateBatchScript_EscapesPercentSignsAndIncludesEnabledJobsOnly()
    {
        var jobs = new List<RenderJob>
        {
            new() { FilePath = @"C:\Proj\100%Ready & Final.blend", IsEnabled = true, Mode = RenderMode.Animation },
            new() { FilePath = @"C:\Proj\disabled.blend", IsEnabled = false, Mode = RenderMode.Animation },
            new() { FilePath = @"C:\Proj\shot2.blend", IsEnabled = true, Mode = RenderMode.SingleOrCustomFrames, FrameSpec = "5" }
        };

        var bat = BlenderCommandBuilder.GenerateBatchScript(
            @"C:\Program Files\Blender Foundation\Blender 4.3\blender.exe",
            jobs,
            new BatchScriptOptions(ContinueOnError: false, KeepWindowOpen: true, PostRenderAction: PostRenderAction.Beep));

        Assert.StartsWith("@echo off", bat);
        Assert.Contains("chcp 65001 >nul", bat);
        Assert.Contains("setlocal DisableDelayedExpansion", bat);
        Assert.Contains("100%%Ready", bat);
        Assert.DoesNotContain("disabled.blend", bat);
        Assert.Contains("shot2.blend", bat);
        Assert.Contains("goto :summary", bat);
        Assert.Contains("[console]::beep", bat);
        Assert.Contains("pause", bat);
    }

    [Fact]
    public void GenerateBatchScript_UsesPerJobBlenderExecutableWhenOverridden()
    {
        var jobs = new List<RenderJob>
        {
            new() { FilePath = @"C:\Proj\default_ver.blend", IsEnabled = true },
            new()
            {
                FilePath = @"C:\Proj\legacy_36.blend",
                IsEnabled = true,
                BlenderExecutablePath = @"N:\APP\Blender 3.6\blender.exe"
            }
        };

        var bat = BlenderCommandBuilder.GenerateBatchScript(
            @"C:\Program Files\Blender Foundation\Blender 4.5\blender.exe",
            jobs);

        Assert.Contains("\"C:\\Program Files\\Blender Foundation\\Blender 4.5\\blender.exe\" -b C:\\Proj\\default_ver.blend -a", bat);
        Assert.Contains("\"N:\\APP\\Blender 3.6\\blender.exe\" -b C:\\Proj\\legacy_36.blend -a", bat);
    }
}
