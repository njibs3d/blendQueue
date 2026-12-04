using Avalonia;

namespace BlenderBatchRender.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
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
