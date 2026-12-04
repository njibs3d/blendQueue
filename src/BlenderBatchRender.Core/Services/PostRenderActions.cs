using System.Diagnostics;
using System.Runtime.InteropServices;
using BlenderBatchRender.Core.Models;

namespace BlenderBatchRender.Core.Services;

public static class PostRenderActions
{
    public static void Execute(PostRenderAction action, string? outputDirectory, Action<string> log)
    {
        try
        {
            switch (action)
            {
                case PostRenderAction.None:
                    break;

                case PostRenderAction.Beep:
                    log("[POST] Playing completion notification sound...");
                    if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    {
                        Console.Beep(880, 200);
                        Console.Beep(1174, 300);
                    }
                    else
                    {
                        Console.Write('\a');
                    }
                    break;

                case PostRenderAction.OpenOutputFolder:
                    if (!string.IsNullOrWhiteSpace(outputDirectory) && Directory.Exists(outputDirectory))
                    {
                        log($"[POST] Opening folder: {outputDirectory}");
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = outputDirectory,
                            UseShellExecute = true
                        });
                    }
                    else
                    {
                        log("[POST] No output directory found to open.");
                    }
                    break;

                case PostRenderAction.Sleep:
                    if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    {
                        log("[POST] Putting Windows PC to sleep...");
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = "rundll32.exe",
                            Arguments = "powrprof.dll,SetSuspendState 0,1,0",
                            UseShellExecute = false,
                            CreateNoWindow = true
                        });
                    }
                    else
                    {
                        log("[POST] Sleep action is only supported on Windows.");
                    }
                    break;

                case PostRenderAction.Shutdown:
                    if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    {
                        log("[POST] Scheduling Windows shutdown in 60 seconds (run 'shutdown /a' in CMD to cancel)...");
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = "shutdown.exe",
                            Arguments = "/s /t 60 /c \"blendQueue render queue completed.\"",
                            UseShellExecute = false,
                            CreateNoWindow = true
                        });
                    }
                    else
                    {
                        log("[POST] Shutdown action is only supported on Windows.");
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            log($"[POST] Failed to execute post-render action '{action}': {ex.Message}");
        }
    }
}
