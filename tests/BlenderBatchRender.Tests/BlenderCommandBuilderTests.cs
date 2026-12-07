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
            OverrideOutput = true,
            OutputPath = @"D:\Renders\hero_",
            OutputFileNamePattern = "",
            CreateSubfolderPerFile = false,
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
    public void BuildArguments_OverrideOutputWithSubfolderMp4ResolutionSamples_EmitsOrderedArgsAndPythonExpr()
    {
        var job = new RenderJob
        {
            FilePath = @"C:\Projects\hero_shot.blend",
            OverrideOutput = true,
            OutputPath = @"D:\FinalRenders",
            OutputFileNamePattern = "{name}_####",
            CreateSubfolderPerFile = true,
            OutputFormat = "MP4_H264",
            ResolutionX = 1920,
            ResolutionY = 1080,
            ResolutionPercent = 50,
            SamplesOverride = 64,
            SkipExistingFrames = true,
            TransparentBackground = true,
            Mode = RenderMode.Animation
        };

        var args = BlenderCommandBuilder.BuildArguments(job);

        Assert.Equal("-b", args[0]);
        Assert.Equal(@"C:\Projects\hero_shot.blend", args[1]);
        Assert.Equal("-o", args[2]);
        Assert.Equal(@"D:\FinalRenders\hero_shot\hero_shot_####", args[3]);
        Assert.Equal("-F", args[4]);
        Assert.Equal("FFMPEG", args[5]);
        Assert.Equal("--python-expr", args[6]);

        var expr = args[7];
        Assert.Contains("r.resolution_x=1920", expr);
        Assert.Contains("r.resolution_y=1080", expr);
        Assert.Contains("r.resolution_percentage=50", expr);
        Assert.Contains("r.ffmpeg.format='MPEG4'", expr);
        Assert.Contains("r.ffmpeg.codec='H264'", expr);
        Assert.Contains("setattr(s.cycles,'samples',64)", expr);
        Assert.Contains("r.use_overwrite=False", expr);
        Assert.Contains("r.film_transparent=True", expr);
        Assert.DoesNotContain("\"", expr); // Must stay single-quoted for safe Windows cmd.exe/.bat quoting
        Assert.Equal("-a", args[8]);
    }

    [Fact]
    public void BuildArguments_OverrideOutputDisabled_IgnoresConfiguredOutputFields()
    {
        var job = new RenderJob
        {
            FilePath = @"C:\Scenes\shot.blend",
            OverrideOutput = false,
            OutputPath = @"D:\Renders",
            OutputFormat = "PNG",
            ResolutionX = 1280,
            ResolutionY = 720,
            SamplesOverride = 32,
            Mode = RenderMode.Animation
        };

        var args = BlenderCommandBuilder.BuildArguments(job);

        Assert.Equal(["-b", @"C:\Scenes\shot.blend", "-a"], args);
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
            OverrideOutput = true,
            OutputPath = @"D:\Final Renders\",
            OutputFileNamePattern = "",
            CreateSubfolderPerFile = false,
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
    public void GenerateBatchScript_IsMinimalCleanEscapesPercentAndIncludesEnabledJobsOnly()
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
        Assert.DoesNotContain("chcp", bat);
        Assert.DoesNotContain("setlocal", bat);
        Assert.DoesNotContain("SUCCEEDED", bat);
        Assert.DoesNotContain("goto :summary", bat);
        Assert.Contains("100%%Ready", bat);
        Assert.DoesNotContain("disabled.blend", bat);
        Assert.Contains("\"C:\\Proj\\shot2.blend\" -f 5", bat);
        Assert.Contains("if errorlevel 1 exit /b 1", bat);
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

        Assert.Contains("\"C:\\Program Files\\Blender Foundation\\Blender 4.5\\blender.exe\" -b \"C:\\Proj\\default_ver.blend\" -a", bat);
        Assert.Contains("\"N:\\APP\\Blender 3.6\\blender.exe\" -b \"C:\\Proj\\legacy_36.blend\" -a", bat);
    }
}
