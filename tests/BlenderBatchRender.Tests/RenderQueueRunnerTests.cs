using BlenderBatchRender.Core.Models;
using BlenderBatchRender.Core.Services;
using Xunit;

namespace BlenderBatchRender.Tests;

public class RenderQueueRunnerTests
{
    [Fact]
    public async Task RunInWindowsTerminalAsync_WritesCleanMinimalUtf8NoBomCrlfBatchScript()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "BatOutputTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var runner = new RenderQueueRunner();
            var jobs = new List<RenderJob>
            {
                new() { FilePath = @"C:\Scenes\shot1.blend", Mode = RenderMode.Animation, IsEnabled = true },
                new() { FilePath = @"C:\Scenes\shot2.blend", Mode = RenderMode.FrameRange, StartFrame = 10, EndFrame = 50, IsEnabled = true }
            };

            var result = await runner.RunInWindowsTerminalAsync(
                @"C:\Program Files\Blender Foundation\Blender 4.5\blender.exe",
                jobs,
                new BatchScriptOptions(ContinueOnError: true, KeepWindowOpen: true),
                scriptDirectoryOverride: tempDir);

            Assert.True(File.Exists(result.ScriptPath));
            var rawBytes = File.ReadAllBytes(result.ScriptPath);
            // Must NOT start with UTF-8 BOM (EF BB BF) because cmd.exe fails on BOM before @echo off
            Assert.False(rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF);

            var expected =
                "@echo off\r\n" +
                "\"C:\\Program Files\\Blender Foundation\\Blender 4.5\\blender.exe\" -b \"C:\\Scenes\\shot1.blend\" -a\r\n" +
                "\"C:\\Program Files\\Blender Foundation\\Blender 4.5\\blender.exe\" -b \"C:\\Scenes\\shot2.blend\" -s 10 -e 50 -a\r\n" +
                "pause\r\n";

            Assert.Equal(expected, File.ReadAllText(result.ScriptPath));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
