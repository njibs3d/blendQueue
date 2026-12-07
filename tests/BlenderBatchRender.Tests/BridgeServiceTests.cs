using System.Net;
using System.Net.Sockets;
using System.Text;
using BlenderBatchRender.Core.Models;
using BlenderBatchRender.Core.Services;
using Xunit;

namespace BlenderBatchRender.Tests;

public class BridgeServiceTests
{
    [Fact]
    public void StartupArgumentsParser_EmptyArgs_ProducesFocusRequest()
    {
        var req = StartupArgumentsParser.Parse([]);

        Assert.Equal("focus", req.Action);
        Assert.True(req.FocusWindow);
        Assert.False(req.HasItems);
    }

    [Fact]
    public void StartupArgumentsParser_PositionalBlendPathsOnly_ProducesRawPaths()
    {
        var req = StartupArgumentsParser.Parse([@"D:\Scenes\shot01.blend", @"D:\Scenes\Folder"]);

        Assert.Equal("add", req.Action);
        Assert.Empty(req.Jobs);
        Assert.Equal(2, req.RawPaths.Count);
        Assert.Equal(@"D:\Scenes\shot01.blend", req.RawPaths[0]);
        Assert.Equal(@"D:\Scenes\Folder", req.RawPaths[1]);
    }

    [Fact]
    public void StartupArgumentsParser_WithAddonFlags_ProducesStructuredJobPayload()
    {
        var req = StartupArgumentsParser.Parse([
            @"D:\Projects\hero.blend",
            "--blender", @"C:\Program Files\Blender Foundation\Blender 5.0\blender.exe",
            "--scene", "MainScene",
            "--mode", "range",
            "--start", "10",
            "--end", "120",
            "--step", "2",
            "--source", "Blender 5.0.1",
            "--no-focus"
        ]);

        Assert.Equal("add", req.Action);
        Assert.False(req.FocusWindow);
        Assert.Single(req.Jobs);
        Assert.Empty(req.RawPaths);

        var job = req.Jobs[0];
        Assert.Equal(@"D:\Projects\hero.blend", job.FilePath);
        Assert.Equal(@"C:\Program Files\Blender Foundation\Blender 5.0\blender.exe", job.BlenderExecutablePath);
        Assert.Equal("MainScene", job.SceneName);
        Assert.Equal(RenderMode.FrameRange, job.Mode);
        Assert.Equal(10, job.StartFrame);
        Assert.Equal(120, job.EndFrame);
        Assert.Equal(2, job.FrameStep);
        Assert.Equal("Blender 5.0.1", job.SourceApp);
    }

    [Fact]
    public void StartupArgumentsParser_JobJsonWithDeleteFlag_LoadsAndCleansUpTempFile()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"bq_job_{Guid.NewGuid():N}.json");
        File.WriteAllText(tempFile, """
            {
              "filePath": "C:\\Work\\scene.blend",
              "blenderExecutablePath": "C:\\Blender 4.5\\blender.exe",
              "mode": "SingleOrCustomFrames",
              "frameSpec": "42",
              "sourceApp": "Blender 4.5.0"
            }
            """);

        var req = StartupArgumentsParser.Parse(["--job-json", tempFile, "--delete-job-json"]);

        Assert.False(File.Exists(tempFile));
        Assert.Single(req.Jobs);
        Assert.Equal(@"C:\Work\scene.blend", req.Jobs[0].FilePath);
        Assert.Equal(RenderMode.SingleOrCustomFrames, req.Jobs[0].Mode);
        Assert.Equal("42", req.Jobs[0].FrameSpec);
    }

    [Fact]
    public async Task BridgeServerAndClient_RoundTripsAddAndPreservesExecutablePathOnDispose()
    {
        var bridgeFile = Path.Combine(Path.GetTempPath(), $"bq_bridge_{Guid.NewGuid():N}.json");
        var fakeExe = @"C:\Tools\blendQueue\blendQueue.exe";
        BridgeRequest? received = null;

        try
        {
            using (var server = new BlendQueueBridgeServer(
                req =>
                {
                    received = req;
                    return Task.FromResult(new BridgeResponse
                    {
                        Ok = true,
                        AddedCount = req.Jobs.Count,
                        QueueCount = 3,
                        Message = "Added from test"
                    });
                },
                appVersion: "1.1.0",
                executablePath: fakeExe,
                bridgeFilePathOverride: bridgeFile))
            {
                server.Start();

                var activeInfo = SettingsStore.LoadBridgeInfo(bridgeFile);
                Assert.NotNull(activeInfo);
                Assert.Equal(fakeExe, activeInfo!.ExecutablePath);
                Assert.Equal(server.Port, activeInfo.Port);
                Assert.False(string.IsNullOrWhiteSpace(activeInfo.Token));

                var response = await BlendQueueBridgeClient.TrySendAsync(
                    new BridgeRequest
                    {
                        Action = "add",
                        FocusWindow = true,
                        Jobs =
                        [
                            new BridgeJobPayload
                            {
                                FilePath = @"D:\Shots\intro.blend",
                                BlenderExecutablePath = @"C:\Program Files\Blender Foundation\Blender 5.0\blender.exe",
                                SceneName = "Scene",
                                Mode = RenderMode.Animation,
                                SourceApp = "Blender 5.0.0"
                            }
                        ]
                    },
                    bridgeFilePathOverride: bridgeFile);

                Assert.NotNull(response);
                Assert.True(response!.Ok);
                Assert.Equal(1, response.AddedCount);
                Assert.Equal(3, response.QueueCount);
                Assert.Equal("1.1.0", response.AppVersion);
                Assert.NotNull(received);
                Assert.Single(received!.Jobs);
                Assert.Equal(@"D:\Shots\intro.blend", received.Jobs[0].FilePath);

                // Unauthorized token must be rejected
                using var rawClient = new TcpClient();
                await rawClient.ConnectAsync(IPAddress.Loopback, server.Port);
                using var stream = rawClient.GetStream();
                var badPayload = Encoding.UTF8.GetBytes("{\"token\":\"wrong\",\"action\":\"ping\"}\n");
                await stream.WriteAsync(badPayload);
                await stream.FlushAsync();

                using var reader = new StreamReader(stream, Encoding.UTF8);
                var badReply = await reader.ReadLineAsync();
                Assert.NotNull(badReply);
                Assert.Contains("\"ok\":false", badReply, StringComparison.OrdinalIgnoreCase);
            }

            // After clean shutdown, port/token are cleared while executablePath stays cached for auto-launch
            var closedInfo = SettingsStore.LoadBridgeInfo(bridgeFile);
            Assert.NotNull(closedInfo);
            Assert.Equal(fakeExe, closedInfo!.ExecutablePath);
            Assert.Equal(0, closedInfo.Port);
            Assert.Equal(string.Empty, closedInfo.Token);
        }
        finally
        {
            if (File.Exists(bridgeFile)) File.Delete(bridgeFile);
        }
    }

    [Fact]
    public async Task EndToEnd_PythonBridgeClient_SendsJobToLiveCSharpBridgeServer()
    {
        // Locate blender-addon/blendqueue/bridge.py relative to repo root
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? bridgePy = null;
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "blender-addon", "blendqueue", "bridge.py");
            if (File.Exists(candidate))
            {
                bridgePy = candidate;
                break;
            }
            dir = dir.Parent;
        }

        if (bridgePy is null)
            return;

        var bridgeFile = Path.Combine(Path.GetTempPath(), $"bq_e2e_bridge_{Guid.NewGuid():N}.json");
        BridgeRequest? captured = null;

        try
        {
            using var server = new BlendQueueBridgeServer(
                req =>
                {
                    captured = req;
                    return Task.FromResult(new BridgeResponse
                    {
                        Ok = true,
                        AddedCount = req.Jobs.Count,
                        QueueCount = 5,
                        Message = "Queued"
                    });
                },
                appVersion: "1.0.0",
                executablePath: "/fake/blendQueue",
                bridgeFilePathOverride: bridgeFile);

            server.Start();

            var script = """
                import importlib.util, json, sys
                spec = importlib.util.spec_from_file_location("bq_bridge", sys.argv[1])
                mod = importlib.util.module_from_spec(spec)
                sys.modules["bq_bridge"] = mod
                spec.loader.exec_module(mod)
                res = mod.add_blend_file(
                    job_payload={
                        "filePath": "/tmp/e2e_shot.blend",
                        "blenderExecutablePath": "/opt/blender-5.0/blender",
                        "sceneName": "Scene",
                        "mode": "FrameRange",
                        "startFrame": 12,
                        "endFrame": 48,
                        "frameStep": 2,
                        "sourceApp": "Blender 5.0.1",
                    },
                    focus_window=True,
                    bridge_file=sys.argv[2],
                )
                print(json.dumps({"ok": res.ok, "launched": res.launched, "added": res.added_count, "queue": res.queue_count}))
                """;

            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = OperatingSystem.IsWindows() ? "python" : "python3",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(bridgePy);
            psi.ArgumentList.Add(bridgeFile);

            System.Diagnostics.Process? proc = null;
            try
            {
                proc = System.Diagnostics.Process.Start(psi);
            }
            catch
            {
                return; // Skip only if Python is not installed on the test machine
            }

            Assert.NotNull(proc);
            var stdout = await proc!.StandardOutput.ReadToEndAsync();
            var stderr = await proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync();

            Assert.True(proc.ExitCode == 0, $"Python exited {proc.ExitCode}: {stderr}");
            Assert.Contains("\"ok\": true", stdout);
            Assert.Contains("\"launched\": false", stdout);
            Assert.Contains("\"queue\": 5", stdout);

            Assert.NotNull(captured);
            Assert.Equal("add", captured!.Action);
            Assert.Single(captured.Jobs);
            Assert.Equal("/tmp/e2e_shot.blend", captured.Jobs[0].FilePath);
            Assert.Equal("/opt/blender-5.0/blender", captured.Jobs[0].BlenderExecutablePath);
            Assert.Equal(RenderMode.FrameRange, captured.Jobs[0].Mode);
            Assert.Equal(12, captured.Jobs[0].StartFrame);
            Assert.Equal(48, captured.Jobs[0].EndFrame);
            Assert.Equal(2, captured.Jobs[0].FrameStep);
            Assert.Equal("Blender 5.0.1", captured.Jobs[0].SourceApp);
        }
        finally
        {
            if (File.Exists(bridgeFile)) File.Delete(bridgeFile);
        }
    }
}
