using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using BlenderBatchRender.App.ViewModels;
using BlenderBatchRender.App.Views;

namespace BlenderBatchRender.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainWindowViewModel();
            if (desktop.Args is { Length: > 0 })
            {
                // Support dragging .blend files onto the .exe icon on Windows!
                vm.AddPaths(desktop.Args);
            }

            desktop.MainWindow = new MainWindow
            {
                DataContext = vm
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
