using Avalonia;
using BlenderBatchRender.Core.Models;
using BlenderBatchRender.Core.Services;

namespace BlenderBatchRender.App;

internal static class Program
{
    internal static BridgeRequest? InitialStartupRequest { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        var startupRequest = StartupArgumentsParser.Parse(args);

        // If blendQueue is already open, hand off the request (files/jobs/focus) and exit cleanly.
        var forwarded = BlendQueueBridgeClient.TrySend(startupRequest);
        if (forwarded is { Ok: true })
            return;

        InitialStartupRequest = startupRequest;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>();
#if WINDOWS_ONLY
        builder = builder.UseWin32().UseSkia();
#else
        builder = builder.UsePlatformDetect();
#endif
        return builder.LogToTrace();
    }
}
