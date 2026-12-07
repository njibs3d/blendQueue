using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using BlenderBatchRender.App.ViewModels;
using BlenderBatchRender.App.Views;
using BlenderBatchRender.Core.Models;
using BlenderBatchRender.Core.Services;

namespace BlenderBatchRender.App;

public partial class App : Application
{
    private BlendQueueBridgeServer? _bridgeServer;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainWindowViewModel();
            var startupRequest = Program.InitialStartupRequest
                                 ?? StartupArgumentsParser.Parse(desktop.Args);

            if (startupRequest.HasItems)
            {
                // Support dragging .blend files onto blendQueue.exe and launching from the Blender add-on
                vm.AddBridgeRequest(startupRequest);
            }

            var mainWindow = new MainWindow
            {
                DataContext = vm
            };

            desktop.MainWindow = mainWindow;

            StartBridgeServer(vm, mainWindow);

            mainWindow.Closed += (_, _) => StopBridgeServer();
            desktop.Exit += (_, _) => StopBridgeServer();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void StartBridgeServer(MainWindowViewModel vm, MainWindow mainWindow)
    {
        try
        {
            var version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
            _bridgeServer = new BlendQueueBridgeServer(
                request => HandleBridgeRequestAsync(vm, mainWindow, request),
                appVersion: version);
            _bridgeServer.Start();
        }
        catch
        {
            // Non-fatal if localhost bridge cannot bind
            _bridgeServer = null;
        }
    }

    private static Task<BridgeResponse> HandleBridgeRequestAsync(
        MainWindowViewModel vm,
        MainWindow mainWindow,
        BridgeRequest request)
    {
        var action = (request.Action ?? "add").Trim().ToLowerInvariant();

        return Dispatcher.UIThread.InvokeAsync(() =>
        {
            switch (action)
            {
                case "ping":
                    return new BridgeResponse
                    {
                        Ok = true,
                        Message = "pong",
                        QueueCount = vm.Jobs.Count
                    };

                case "focus":
                    mainWindow.BringToFront();
                    return new BridgeResponse
                    {
                        Ok = true,
                        Message = "focused",
                        QueueCount = vm.Jobs.Count
                    };

                case "add":
                default:
                    if (vm.IsRendering)
                    {
                        if (request.FocusWindow)
                            mainWindow.BringToFront();

                        return new BridgeResponse
                        {
                            Ok = true,
                            AddedCount = 0,
                            QueueCount = vm.Jobs.Count,
                            Message = "blendQueue is currently rendering. Wait for the active terminal render to finish before adding more files."
                        };
                    }

                    var added = vm.AddBridgeRequest(request);
                    if (request.FocusWindow)
                        mainWindow.BringToFront();

                    return new BridgeResponse
                    {
                        Ok = true,
                        AddedCount = added,
                        QueueCount = vm.Jobs.Count,
                        Message = added > 0
                            ? $"Added {added} .blend file(s) to blendQueue."
                            : "No valid .blend files were found to add."
                    };
            }
        }).GetTask();
    }

    private void StopBridgeServer()
    {
        var server = Interlocked.Exchange(ref _bridgeServer, null);
        server?.Dispose();
    }
}
