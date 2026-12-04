using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BlenderBatchRender.App.ViewModels;

namespace BlenderBatchRender.App.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _subscribedVm;

    public MainWindow()
    {
        InitializeComponent();

        AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_subscribedVm is not null)
        {
            _subscribedVm.TerminalLogAppended -= ScrollTerminalToEnd;
            _subscribedVm = null;
        }

        if (ViewModel is not null)
        {
            _subscribedVm = ViewModel;
            _subscribedVm.TerminalLogAppended += ScrollTerminalToEnd;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (ViewModel is { IsRendering: true })
        {
            ViewModel.StopQueueCommand.Execute(null);
        }
        base.OnClosing(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (ViewModel is null) return;

        // Avoid hijacking Delete while typing inside a TextBox
        if (FocusManager?.GetFocusedElement() is TextBox)
            return;

        if (e.Key == Key.Delete && ViewModel.RemoveSelectedCommand.CanExecute(null))
        {
            ViewModel.RemoveSelectedCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && e.KeyModifiers.HasFlag(KeyModifiers.Control) && ViewModel.MoveUpCommand.CanExecute(null))
        {
            ViewModel.MoveUpCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Down && e.KeyModifiers.HasFlag(KeyModifiers.Control) && ViewModel.MoveDownCommand.CanExecute(null))
        {
            ViewModel.MoveDownCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.F5 && ViewModel.StartRenderCommand.CanExecute(null))
        {
            ViewModel.StartRenderCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void ScrollTerminalToEnd()
    {
        if (ViewModel is not { AutoScrollTerminal: true })
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (TerminalTextBox is null) return;
            TerminalTextBox.CaretIndex = TerminalTextBox.Text?.Length ?? 0;
            var sv = TerminalTextBox.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            sv?.ScrollToEnd();
        }, DispatcherPriority.Background);
    }

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        UpdateDragState(e);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        UpdateDragState(e);
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        if (ViewModel is not null)
            ViewModel.IsDragOver = false;
    }

    private void UpdateDragState(DragEventArgs e)
    {
        var hasFiles = e.Data.Contains(DataFormats.Files);
        e.DragEffects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;
        if (ViewModel is not null)
            ViewModel.IsDragOver = hasFiles;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (ViewModel is null) return;
        ViewModel.IsDragOver = false;

        if (!e.Data.Contains(DataFormats.Files))
            return;

        var items = e.Data.GetFiles();
        if (items is null) return;

        var localPaths = items
            .Select(item => item.TryGetLocalPath())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!)
            .ToList();

        if (localPaths.Count > 0)
            ViewModel.AddPaths(localPaths);
    }

    private async void OnAddFilesClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null) return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Blender Files (.blend)",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Blender Files") { Patterns = ["*.blend"] },
                FilePickerFileTypes.All
            ]
        });

        var paths = files
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!)
            .ToList();

        if (paths.Count > 0)
            ViewModel.AddPaths(paths);
    }

    private async void OnAddFolderClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null) return;

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select Folder Containing .blend Files",
            AllowMultiple = true
        });

        var paths = folders
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!)
            .ToList();

        if (paths.Count > 0)
            ViewModel.AddPaths(paths);
    }

    private async void OnBrowseBlenderClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null) return;

        var path = await PickBlenderExecutableAsync("Add Blender Executable");
        if (!string.IsNullOrWhiteSpace(path))
            ViewModel.AddBlenderVersion(path, selectAsDefault: true);
    }

    private async void OnBrowseJobBlenderClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel?.SelectedJob is null) return;

        var path = await PickBlenderExecutableAsync($"Choose Blender Version for {ViewModel.SelectedJob.FileName}");
        if (!string.IsNullOrWhiteSpace(path))
            ViewModel.AssignBlenderVersionToSelectedJob(path);
    }

    private async Task<string?> PickBlenderExecutableAsync(string title)
    {
        var isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = isWindows
                ? [new FilePickerFileType("Blender Executable") { Patterns = ["blender.exe", "*.exe"] }, FilePickerFileTypes.All]
                : [FilePickerFileTypes.All]
        });

        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    private async void OnBrowseOutputFolderClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel?.SelectedJob is null) return;

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select Render Output Folder",
            AllowMultiple = false
        });

        var folder = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(folder))
        {
            // Ensure trailing directory separator so Blender treats it as a directory prefix
            if (!folder.EndsWith(Path.DirectorySeparatorChar) && !folder.EndsWith('/'))
                folder += Path.DirectorySeparatorChar;
            ViewModel.SelectedJob.OutputPath = folder;
        }
    }

    private async void OnSaveQueueClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null) return;

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Render Queue",
            SuggestedFileName = "blendqueue.json",
            DefaultExtension = "json",
            FileTypeChoices = [new FilePickerFileType("Render Queue JSON") { Patterns = ["*.json"] }]
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            ViewModel.SaveQueueToFile(path);
    }

    private async void OnLoadQueueClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null) return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Load Render Queue",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Render Queue JSON") { Patterns = ["*.json"] }]
        });

        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
        {
            try
            {
                ViewModel.LoadQueueFromFile(path);
            }
            catch (Exception ex)
            {
                ViewModel.BannerMessage = $"Could not load queue file: {ex.Message}";
            }
        }
    }

    private async void OnExportBatClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null) return;

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Windows Terminal Batch Script (.bat)",
            SuggestedFileName = "blendqueue.bat",
            DefaultExtension = "bat",
            FileTypeChoices = [new FilePickerFileType("Windows Batch Script") { Patterns = ["*.bat"] }]
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            ViewModel.ExportBatchScriptToFile(path);
    }

    private async void OnCopyCommandClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || Clipboard is null) return;
        await Clipboard.SetTextAsync(ViewModel.SelectedCommandPreview);
    }

    private async void OnCopyTerminalOrBatClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || Clipboard is null) return;
        var text = ViewModel.SelectedBottomTabIndex == 1
            ? ViewModel.BatchScriptPreview
            : ViewModel.TerminalOutput;
        await Clipboard.SetTextAsync(text);
    }

    private void OnDismissBannerClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
            ViewModel.BannerMessage = string.Empty;
    }
}
