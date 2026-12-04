using System.Runtime.InteropServices;
using BlenderBatchRender.Core.Models;
using BlenderBatchRender.Core.Services;
using Xunit;

namespace BlenderBatchRender.Tests;

public class RenderQueueRunnerTests
{
    [Fact]
    public async Task RunIntegratedAsync_RunsMultipleJobsStreamsProgressAndRespectsContinueOnError()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return; // Mock shell script test targets Linux/macOS CI environment

        var tempDir = Path.Combine(Path.GetTempPath(), "RenderRunnerTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var okBlend = Path.Combine(tempDir, "ok.blend");
            var failBlend = Path.Combine(tempDir, "fail.blend");
            var okBlend2 = Path.Combine(tempDir, "ok2.blend");
            File.WriteAllText(okBlend, "mock");
            File.WriteAllText(failBlend, "mock");
            File.WriteAllText(okBlend2, "mock");

            // Create a tiny mock "blender" script that prints realistic Blender progress output
            var mockBlender = Path.Combine(tempDir, "mock-blender.sh");
            File.WriteAllText(mockBlender, """
                #!/usr/bin/env bash
                FILE="$2"
                echo "Blender 4.3.0"
                if [[ "$FILE" == *"fail.blend" ]]; then
                  echo "Error: Simulated crash" >&2
                  exit 1
                fi
                echo "Fra:1 Mem:64.0M | Remaining:00:01.00 | Sample 16/32"
                echo "Fra:1 Mem:64.0M | Remaining:00:00.00 | Sample 32/32"
                echo "Saved: '/tmp/out_0001.png'"
                exit 0
                """);
            File.SetUnixFileMode(mockBlender,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var jobs = new List<RenderJob>
            {
                new() { FilePath = okBlend, Mode = RenderMode.SingleOrCustomFrames, FrameSpec = "1", IsEnabled = true },
                new() { FilePath = failBlend, Mode = RenderMode.Animation, IsEnabled = true },
                new() { FilePath = okBlend2, Mode = RenderMode.Animation, IsEnabled = true }
            };

            var runner = new RenderQueueRunner();
            var progressUpdates = new List<JobProgressEvent>();
            var finishedEvents = new List<JobFinishedEvent>();
            runner.JobProgress += e => progressUpdates.Add(e);
            runner.JobFinished += e => finishedEvents.Add(e);

            var summary = await runner.RunIntegratedAsync(mockBlender, jobs, continueOnError: true);

            Assert.Equal(2, summary.Succeeded);
            Assert.Equal(1, summary.Failed);
            Assert.Equal(0, summary.Cancelled);
            Assert.Equal(3, finishedEvents.Count);
            Assert.Equal(RenderJobStatus.Completed, finishedEvents[0].FinalStatus);
            Assert.Equal(RenderJobStatus.Failed, finishedEvents[1].FinalStatus);
            Assert.Equal(RenderJobStatus.Completed, finishedEvents[2].FinalStatus);
            Assert.Contains(progressUpdates, p => p.Update.CurrentSample == 32 && p.EstimatedPercent == 100.0);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void LaunchInExternalCmd_WritesUtf8WithoutBomAndCrlfLineEndings()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "BatOutputTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var runner = new RenderQueueRunner();
            var jobs = new List<RenderJob>
            {
                new() { FilePath = @"C:\Scenes\test.blend", Mode = RenderMode.Animation, IsEnabled = true }
            };

            var batPath = runner.LaunchInExternalCmd(
                @"C:\Program Files\Blender Foundation\Blender 4.3\blender.exe",
                jobs,
                new BatchScriptOptions(),
                scriptDirectoryOverride: tempDir);

            Assert.True(File.Exists(batPath));
            var rawBytes = File.ReadAllBytes(batPath);
            // Must NOT start with UTF-8 BOM (EF BB BF) because cmd.exe fails on BOM before @echo off
            Assert.False(rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF);
            var text = File.ReadAllText(batPath);
            Assert.StartsWith("@echo off\r\n", text);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
