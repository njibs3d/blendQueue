using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using Avalonia.Media;
using Avalonia.Threading;
using BlenderBatchRender.Core.Models;
using BlenderBatchRender.Core.Services;

namespace BlenderBatchRender.App.ViewModels;

public sealed class MainWindowViewModel : ViewModelBase
{
    private readonly RenderQueueRunner _runner = new();
    private readonly DispatcherTimer _elapsedTimer;
    private readonly Stopwatch _renderStopwatch = new();
    private readonly List<string> _customBlenderPaths = [];

    private bool _isSyncingBlenderSelection;
    private string _blenderExecutablePath = string.Empty;
    private BlenderInstallation? _selectedInstallation;
    private RenderJobViewModel? _selectedJob;
    private bool _isRendering;
    private bool _isDragOver;
    private bool _continueOnError = true;
    private bool _keepExternalCmdOpen = true;
    private PostRenderAction _postRenderAction = PostRenderAction.None;

    private string _selectedCommandPreview = string.Empty;
    private string _batchScriptPreview = string.Empty;
    private string _overallStatusText = "Drop .blend files or folders anywhere to start.";
    private string _renderOverlayDetail = string.Empty;
    private string _bannerMessage = string.Empty;
    private int _activeRunJobCount;

    public ObservableCollection<BlenderInstallation> DiscoveredInstallations { get; } = [];
    public ObservableCollection<OptionItem> JobBlenderOptions { get; } = [];
    public ObservableCollection<RenderJobViewModel> Jobs { get; } = [];

    public IReadOnlyList<OptionItem> OutputFormatOptions { get; } =
        BlenderCommandBuilder.OutputFormats.Select(x => new OptionItem(x.Value, x.Label)).ToList();

    public IReadOnlyList<OptionItem> ResolutionPresetOptions { get; } =
        BlenderCommandBuilder.ResolutionPresets.Select(x => new OptionItem(x.Key, x.Label)).ToList();

    public IReadOnlyList<OptionItem> RenderEngineOptions { get; } =
        BlenderCommandBuilder.RenderEngines.Select(x => new OptionItem(x.Value, x.Label)).ToList();

    public IReadOnlyList<OptionItem> CyclesDeviceOptions { get; } =
        BlenderCommandBuilder.CyclesDevices.Select(x => new OptionItem(x.Value, x.Label)).ToList();

    public IReadOnlyList<string> PostRenderActionLabels { get; } =
    [
        "Do Nothing",
        "Play Beep Sound",
        "Open Output Folder",
        "Sleep PC",
        "Shutdown PC (60s)"
    ];

    public RelayCommand RescanBlenderCommand { get; }
    public RelayCommand RemoveSelectedBlenderCommand { get; }
    public RelayCommand MoveUpCommand { get; }
    public RelayCommand MoveDownCommand { get; }
    public RelayCommand DuplicateJobCommand { get; }
    public RelayCommand RemoveSelectedCommand { get; }
    public RelayCommand ClearAllCommand { get; }
    public RelayCommand ApplySelectedToAllCommand { get; }
    public AsyncRelayCommand StartRenderCommand { get; }

    public MainWindowViewModel()
    {
        RescanBlenderCommand = new RelayCommand(ScanBlenderInstallations);
        RemoveSelectedBlenderCommand = new RelayCommand(RemoveSelectedCustomBlender, () => !IsRendering && CanRemoveSelectedBlender);
        MoveUpCommand = new RelayCommand(MoveSelectedUp, () => !IsRendering && SelectedJob is not null && Jobs.IndexOf(SelectedJob) > 0);
        MoveDownCommand = new RelayCommand(MoveSelectedDown, () => !IsRendering && SelectedJob is not null && Jobs.IndexOf(SelectedJob) >= 0 && Jobs.IndexOf(SelectedJob) < Jobs.Count - 1);
        DuplicateJobCommand = new RelayCommand(DuplicateSelectedJob, () => !IsRendering && SelectedJob is not null);
        RemoveSelectedCommand = new RelayCommand(RemoveSelectedJob, () => !IsRendering && SelectedJob is not null);
        ClearAllCommand = new RelayCommand(ClearAllJobs, () => !IsRendering && Jobs.Count > 0);
        ApplySelectedToAllCommand = new RelayCommand(ApplySelectedSettingsToAll, () => !IsRendering && SelectedJob is not null && Jobs.Count > 1);
        StartRenderCommand = new AsyncRelayCommand(StartRenderAsync, CanStartRender);

        _elapsedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _elapsedTimer.Tick += (_, _) => UpdateRenderingStatus();

        LoadSavedSettings();
        ScanBlenderInstallations();
        RefreshPreviews();
    }

    public string BlenderExecutablePath
    {
        get => _blenderExecutablePath;
        set
        {
            var v = (value ?? string.Empty).Trim();
            if (!SetProperty(ref _blenderExecutablePath, v))
                return;

            OnPropertyChanged(nameof(IsBlenderPathValid));
            OnPropertyChanged(nameof(BlenderStatusBrush));
            OnPropertyChanged(nameof(BlenderStatusTooltip));

            if (!_isSyncingBlenderSelection)
                SyncInstallationForPath(v);

            RebuildJobBlenderOptions();
            RefreshPreviews();
            SaveCurrentSettings();
            StartRenderCommand.RaiseCanExecuteChanged();
        }
    }

    public BlenderInstallation? SelectedInstallation
    {
        get => _selectedInstallation;
        set
        {
            if (!SetProperty(ref _selectedInstallation, value))
                return;

            OnPropertyChanged(nameof(CanRemoveSelectedBlender));
            RemoveSelectedBlenderCommand.RaiseCanExecuteChanged();

            if (!_isSyncingBlenderSelection && value is not null)
            {
                _isSyncingBlenderSelection = true;
                try
                {
                    BlenderExecutablePath = value.ExecutablePath;
                }
                finally
                {
                    _isSyncingBlenderSelection = false;
                }
            }
        }
    }

    public bool CanRemoveSelectedBlender => SelectedInstallation is { IsCustom: true };

    public bool IsBlenderPathValid =>
        !string.IsNullOrWhiteSpace(BlenderExecutablePath) && File.Exists(BlenderExecutablePath);

    public IBrush BlenderStatusBrush => IsBlenderPathValid
        ? new SolidColorBrush(Color.Parse("#3FB950"))
        : new SolidColorBrush(Color.Parse("#E5534B"));

    public string BlenderStatusTooltip => IsBlenderPathValid
        ? $"Default Blender: {SelectedInstallation?.VersionLabel ?? "Custom"}\n{BlenderExecutablePath}"
        : "Blender executable not found. Click + Add or select an installed version.";

    public RenderJobViewModel? SelectedJob
    {
        get => _selectedJob;
        set
        {
            if (SetProperty(ref _selectedJob, value))
            {
                OnPropertyChanged(nameof(HasSelectedJob));
                OnPropertyChanged(nameof(SelectedJobBlenderOption));
                OnPropertyChanged(nameof(SelectedOutputFormatOption));
                OnPropertyChanged(nameof(SelectedResolutionPresetOption));
                OnPropertyChanged(nameof(SelectedRenderEngineOption));
                OnPropertyChanged(nameof(SelectedCyclesDeviceOption));
                RefreshPreviews();
                RaiseQueueCommandStates();
            }
        }
    }

    public bool HasSelectedJob => SelectedJob is not null;
    public bool IsQueueEmpty => Jobs.Count == 0;
    public bool HasJobs => Jobs.Count > 0;
    public int EnabledJobCount => Jobs.Count(j => j.IsEnabled);
    public string QueueCountLabel => Jobs.Count == 0
        ? "0 files"
        : $"{EnabledJobCount} of {Jobs.Count} enabled";

    public OptionItem? SelectedJobBlenderOption
    {
        get
        {
            if (JobBlenderOptions.Count == 0)
                return null;
            if (SelectedJob is null || string.IsNullOrWhiteSpace(SelectedJob.BlenderExecutablePath))
                return JobBlenderOptions[0];

            return JobBlenderOptions.FirstOrDefault(
                       o => string.Equals(o.Value, SelectedJob.BlenderExecutablePath, StringComparison.OrdinalIgnoreCase))
                   ?? JobBlenderOptions[0];
        }
        set
        {
            if (SelectedJob is not null && value is not null)
            {
                SelectedJob.BlenderExecutablePath = value.Value;
                OnPropertyChanged();
            }
        }
    }

    public OptionItem? SelectedOutputFormatOption
    {
        get => SelectedJob is null
            ? OutputFormatOptions[0]
            : OutputFormatOptions.FirstOrDefault(o => string.Equals(o.Value, SelectedJob.OutputFormat, StringComparison.OrdinalIgnoreCase)) ?? OutputFormatOptions[0];
        set
        {
            if (SelectedJob is not null && value is not null)
            {
                SelectedJob.OutputFormat = value.Value;
                OnPropertyChanged();
            }
        }
    }

    public OptionItem? SelectedResolutionPresetOption
    {
        get
        {
            if (SelectedJob is null)
                return ResolutionPresetOptions[0];

            var w = SelectedJob.Model.ResolutionX;
            var h = SelectedJob.Model.ResolutionY;
            if (!w.HasValue && !h.HasValue)
                return ResolutionPresetOptions[0];

            var match = BlenderCommandBuilder.ResolutionPresets.FirstOrDefault(p => p.W == w && p.H == h);
            if (!string.IsNullOrEmpty(match.Key))
                return ResolutionPresetOptions.FirstOrDefault(o => o.Value == match.Key) ?? ResolutionPresetOptions[^1];

            return ResolutionPresetOptions[^1];
        }
        set
        {
            if (SelectedJob is null || value is null) return;
            var preset = BlenderCommandBuilder.ResolutionPresets.FirstOrDefault(p => p.Key == value.Value);
            if (preset.Key == "blend")
                SelectedJob.ApplyResolutionPreset(null, null);
            else if (preset.W.HasValue && preset.H.HasValue)
                SelectedJob.ApplyResolutionPreset(preset.W, preset.H);
            OnPropertyChanged();
        }
    }

    public OptionItem? SelectedRenderEngineOption
    {
        get => SelectedJob is null
            ? RenderEngineOptions[0]
            : RenderEngineOptions.FirstOrDefault(o => string.Equals(o.Value, SelectedJob.RenderEngine, StringComparison.OrdinalIgnoreCase)) ?? RenderEngineOptions[0];
        set
        {
            if (SelectedJob is not null && value is not null)
            {
                SelectedJob.RenderEngine = value.Value;
                OnPropertyChanged();
            }
        }
    }

    public OptionItem? SelectedCyclesDeviceOption
    {
        get => SelectedJob is null
            ? CyclesDeviceOptions[0]
            : CyclesDeviceOptions.FirstOrDefault(o => string.Equals(o.Value, SelectedJob.CyclesDevice, StringComparison.OrdinalIgnoreCase)) ?? CyclesDeviceOptions[0];
        set
        {
            if (SelectedJob is not null && value is not null)
            {
                SelectedJob.CyclesDevice = value.Value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsRendering
    {
        get => _isRendering;
        set
        {
            if (SetProperty(ref _isRendering, value))
            {
                OnPropertyChanged(nameof(CanEditQueue));
                OnPropertyChanged(nameof(RenderButtonText));
                RaiseQueueCommandStates();
            }
        }
    }

    public bool CanEditQueue => !IsRendering;

    public bool IsDragOver
    {
        get => _isDragOver;
        set => SetProperty(ref _isDragOver, value);
    }

    public string RenderButtonText => IsRendering ? "RENDERING..." : "▶  RENDER!!!";

    public bool ContinueOnError
    {
        get => _continueOnError;
        set
        {
            if (SetProperty(ref _continueOnError, value))
            {
                RefreshPreviews();
                SaveCurrentSettings();
            }
        }
    }

    public bool KeepExternalCmdOpen
    {
        get => _keepExternalCmdOpen;
        set
        {
            if (SetProperty(ref _keepExternalCmdOpen, value))
            {
                RefreshPreviews();
                SaveCurrentSettings();
            }
        }
    }

    public PostRenderAction PostRenderAction
    {
        get => _postRenderAction;
        set
        {
            if (SetProperty(ref _postRenderAction, value))
            {
                OnPropertyChanged(nameof(SelectedPostRenderActionIndex));
                RefreshPreviews();
                SaveCurrentSettings();
            }
        }
    }

    public int SelectedPostRenderActionIndex
    {
        get => (int)PostRenderAction;
        set
        {
            if (value >= 0 && value < PostRenderActionLabels.Count)
                PostRenderAction = (PostRenderAction)value;
        }
    }

    public string SelectedCommandPreview
    {
        get => _selectedCommandPreview;
        set => SetProperty(ref _selectedCommandPreview, value);
    }

    public string BatchScriptPreview
    {
        get => _batchScriptPreview;
        set => SetProperty(ref _batchScriptPreview, value);
    }

    public string OverallStatusText
    {
        get => _overallStatusText;
        set => SetProperty(ref _overallStatusText, value);
    }

    public string RenderOverlayDetail
    {
        get => _renderOverlayDetail;
        set => SetProperty(ref _renderOverlayDetail, value);
    }

    public string BannerMessage
    {
        get => _bannerMessage;
        set
        {
            if (SetProperty(ref _bannerMessage, value))
                OnPropertyChanged(nameof(HasBannerMessage));
        }
    }

    public bool HasBannerMessage => !string.IsNullOrWhiteSpace(BannerMessage);

    public BlenderInstallation? AddBlenderVersion(string executablePath, bool selectAsDefault = true)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            return null;

        var normalized = executablePath.Trim();
        if (!_customBlenderPaths.Any(p => string.Equals(p, normalized, StringComparison.OrdinalIgnoreCase)))
            _customBlenderPaths.Add(normalized);

        RebuildInstallationsList(selectPath: selectAsDefault ? normalized : BlenderExecutablePath);
        SaveCurrentSettings();
        RefreshPreviews();

        return DiscoveredInstallations.FirstOrDefault(
            i => string.Equals(i.ExecutablePath, normalized, StringComparison.OrdinalIgnoreCase));
    }

    public void AssignBlenderVersionToSelectedJob(string executablePath)
    {
        if (SelectedJob is null || string.IsNullOrWhiteSpace(executablePath))
            return;

        var added = AddBlenderVersion(executablePath, selectAsDefault: false);
        var resolvedPath = added?.ExecutablePath ?? executablePath.Trim();
        SelectedJob.BlenderExecutablePath = resolvedPath;
        OnPropertyChanged(nameof(SelectedJobBlenderOption));
    }

    public int AddPaths(IEnumerable<string> rawPaths)
    {
        if (IsRendering) return 0;

        var blendFiles = BlenderLocator.ExtractBlendFiles(rawPaths);
        if (blendFiles.Count == 0)
        {
            BannerMessage = "No .blend files found in the dropped items.";
            return 0;
        }

        BannerMessage = string.Empty;
        RenderJobViewModel? firstAdded = null;

        foreach (var path in blendFiles)
        {
            var job = new RenderJob { FilePath = path };
            var vm = CreateJobViewModel(job);
            Jobs.Add(vm);
            firstAdded ??= vm;
        }

        RenumberJobs();
        SelectedJob ??= firstAdded;
        NotifyQueueMetadataChanged();
        return blendFiles.Count;
    }

    /// <summary>
    /// Enqueues structured jobs and/or raw paths received from the Blender add-on or CLI startup args.
    /// </summary>
    public int AddBridgeRequest(BridgeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (IsRendering) return 0;

        var addedCount = 0;
        RenderJobViewModel? lastAdded = null;
        string? sourceLabel = null;

        foreach (var payload in request.Jobs)
        {
            var path = (payload.FilePath ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) || !BlenderLocator.IsBlendFile(path))
                continue;

            var job = new RenderJob { FilePath = path };

            if (!string.IsNullOrWhiteSpace(payload.BlenderExecutablePath))
            {
                var blenderPath = payload.BlenderExecutablePath.Trim();
                if (File.Exists(blenderPath))
                {
                    if (!DiscoveredInstallations.Any(i => string.Equals(i.ExecutablePath, blenderPath, StringComparison.OrdinalIgnoreCase)))
                    {
                        AddBlenderVersion(blenderPath, selectAsDefault: false);
                    }
                    job.BlenderExecutablePath = blenderPath;
                }
            }

            if (!string.IsNullOrWhiteSpace(payload.SceneName))
                job.SceneName = payload.SceneName.Trim();

            if (payload.Mode.HasValue)
                job.Mode = payload.Mode.Value;

            if (payload.StartFrame.HasValue)
                job.StartFrame = payload.StartFrame.Value;

            if (payload.EndFrame.HasValue)
                job.EndFrame = payload.EndFrame.Value;

            if (payload.FrameStep is >= 1)
                job.FrameStep = payload.FrameStep.Value;

            if (!string.IsNullOrWhiteSpace(payload.FrameSpec))
                job.FrameSpec = payload.FrameSpec.Trim();

            if (!string.IsNullOrWhiteSpace(payload.SourceApp))
                sourceLabel ??= payload.SourceApp.Trim();

            var vm = CreateJobViewModel(job);
            Jobs.Add(vm);
            lastAdded = vm;
            addedCount++;
        }

        if (addedCount > 0)
        {
            BannerMessage = string.Empty;
            RenumberJobs();
            SelectedJob = lastAdded;
            NotifyQueueMetadataChanged();
            var suffix = string.IsNullOrWhiteSpace(sourceLabel) ? string.Empty : $" from {sourceLabel}";
            OverallStatusText = $"Added {addedCount} .blend file(s){suffix} — {EnabledJobCount} of {Jobs.Count} queued.";
        }

        if (request.RawPaths.Count > 0)
        {
            addedCount += AddPaths(request.RawPaths);
        }

        return addedCount;
    }

    public void SaveQueueToFile(string filePath)
    {
        var doc = new QueueDocument
        {
            BlenderExecutablePath = BlenderExecutablePath,
            Jobs = Jobs.Select(j => j.Model).ToList()
        };
        SettingsStore.SaveQueue(filePath, doc);
        OverallStatusText = $"Saved queue ({Jobs.Count} file(s)) to {Path.GetFileName(filePath)}";
    }

    public void LoadQueueFromFile(string filePath)
    {
        var doc = SettingsStore.LoadQueue(filePath);
        Jobs.Clear();

        foreach (var job in doc.Jobs)
        {
            job.Status = RenderJobStatus.Queued;
            if (!string.IsNullOrWhiteSpace(job.BlenderExecutablePath) &&
                File.Exists(job.BlenderExecutablePath) &&
                !DiscoveredInstallations.Any(i => string.Equals(i.ExecutablePath, job.BlenderExecutablePath, StringComparison.OrdinalIgnoreCase)))
            {
                AddBlenderVersion(job.BlenderExecutablePath, selectAsDefault: false);
            }
            Jobs.Add(CreateJobViewModel(job));
        }

        if (!string.IsNullOrWhiteSpace(doc.BlenderExecutablePath) && File.Exists(doc.BlenderExecutablePath))
            AddBlenderVersion(doc.BlenderExecutablePath, selectAsDefault: true);

        RenumberJobs();
        SelectedJob = Jobs.FirstOrDefault();
        NotifyQueueMetadataChanged();
    }

    public void ExportBatchScriptToFile(string filePath)
    {
        var script = BuildCurrentBatchScript();
        var normalized = script.Replace("\r\n", "\n").Replace("\n", "\r\n");
        File.WriteAllText(filePath, normalized, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        OverallStatusText = $"Exported .bat script to {Path.GetFileName(filePath)}";
    }

    public string BuildCurrentBatchScript()
    {
        var options = new BatchScriptOptions(
            ContinueOnError: ContinueOnError,
            KeepWindowOpen: KeepExternalCmdOpen,
            PostRenderAction: PostRenderAction);

        return BlenderCommandBuilder.GenerateBatchScript(
            BlenderExecutablePath,
            Jobs.Select(j => j.Model).ToList(),
            options);
    }

    public void ScanBlenderInstallations()
    {
        var previousPath = BlenderExecutablePath;
        RebuildInstallationsList(selectPath: previousPath);

        if (string.IsNullOrWhiteSpace(BlenderExecutablePath) || !File.Exists(BlenderExecutablePath))
        {
            var first = DiscoveredInstallations.FirstOrDefault();
            if (first is not null)
                SelectInstallationSilently(first);
        }
    }

    private void RebuildInstallationsList(string? selectPath)
    {
        var customSnapshot = _customBlenderPaths.ToList();
        if (!string.IsNullOrWhiteSpace(selectPath) &&
            File.Exists(selectPath) &&
            !customSnapshot.Any(p => string.Equals(p, selectPath, StringComparison.OrdinalIgnoreCase)))
        {
            customSnapshot.Add(selectPath);
        }

        var found = BlenderLocator.DiscoverInstallations(customSnapshot);

        _isSyncingBlenderSelection = true;
        try
        {
            DiscoveredInstallations.Clear();
            foreach (var inst in found)
                DiscoveredInstallations.Add(inst);

            var matched = string.IsNullOrWhiteSpace(selectPath)
                ? null
                : DiscoveredInstallations.FirstOrDefault(
                    i => string.Equals(i.ExecutablePath, selectPath, StringComparison.OrdinalIgnoreCase));

            if (matched is not null)
            {
                _selectedInstallation = matched;
                _blenderExecutablePath = matched.ExecutablePath;
                OnPropertyChanged(nameof(SelectedInstallation));
                OnPropertyChanged(nameof(BlenderExecutablePath));
                OnPropertyChanged(nameof(IsBlenderPathValid));
                OnPropertyChanged(nameof(BlenderStatusBrush));
                OnPropertyChanged(nameof(BlenderStatusTooltip));
                OnPropertyChanged(nameof(CanRemoveSelectedBlender));
                RemoveSelectedBlenderCommand.RaiseCanExecuteChanged();
            }
            else
            {
                _selectedInstallation = null;
                OnPropertyChanged(nameof(SelectedInstallation));
                OnPropertyChanged(nameof(CanRemoveSelectedBlender));
                RemoveSelectedBlenderCommand.RaiseCanExecuteChanged();
            }
        }
        finally
        {
            _isSyncingBlenderSelection = false;
        }

        RebuildJobBlenderOptions();
        foreach (var job in Jobs)
            job.RefreshVersionDisplay();
    }

    private void SyncInstallationForPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            ClearSelectedInstallationSilently();
            return;
        }

        var existing = DiscoveredInstallations.FirstOrDefault(
            i => string.Equals(i.ExecutablePath, path, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            _isSyncingBlenderSelection = true;
            try
            {
                _selectedInstallation = existing;
                OnPropertyChanged(nameof(SelectedInstallation));
                OnPropertyChanged(nameof(CanRemoveSelectedBlender));
                RemoveSelectedBlenderCommand.RaiseCanExecuteChanged();
            }
            finally
            {
                _isSyncingBlenderSelection = false;
            }
            return;
        }

        if (File.Exists(path))
        {
            if (!_customBlenderPaths.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)))
                _customBlenderPaths.Add(path);

            RebuildInstallationsList(selectPath: path);
        }
        else
        {
            ClearSelectedInstallationSilently();
        }
    }

    private void ClearSelectedInstallationSilently()
    {
        _isSyncingBlenderSelection = true;
        try
        {
            _selectedInstallation = null;
            OnPropertyChanged(nameof(SelectedInstallation));
            OnPropertyChanged(nameof(CanRemoveSelectedBlender));
            RemoveSelectedBlenderCommand.RaiseCanExecuteChanged();
        }
        finally
        {
            _isSyncingBlenderSelection = false;
        }
    }

    private void SelectInstallationSilently(BlenderInstallation installation)
    {
        _isSyncingBlenderSelection = true;
        try
        {
            _selectedInstallation = installation;
            _blenderExecutablePath = installation.ExecutablePath;
            OnPropertyChanged(nameof(SelectedInstallation));
            OnPropertyChanged(nameof(BlenderExecutablePath));
            OnPropertyChanged(nameof(IsBlenderPathValid));
            OnPropertyChanged(nameof(BlenderStatusBrush));
            OnPropertyChanged(nameof(BlenderStatusTooltip));
            OnPropertyChanged(nameof(CanRemoveSelectedBlender));
            RemoveSelectedBlenderCommand.RaiseCanExecuteChanged();
        }
        finally
        {
            _isSyncingBlenderSelection = false;
        }

        RebuildJobBlenderOptions();
        RefreshPreviews();
        SaveCurrentSettings();
    }

    private void RemoveSelectedCustomBlender()
    {
        if (SelectedInstallation is not { IsCustom: true } target)
            return;

        _customBlenderPaths.RemoveAll(p => string.Equals(p, target.ExecutablePath, StringComparison.OrdinalIgnoreCase));

        foreach (var job in Jobs)
        {
            if (string.Equals(job.BlenderExecutablePath, target.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                job.BlenderExecutablePath = string.Empty;
        }

        var nextPath = DiscoveredInstallations
            .FirstOrDefault(i => !string.Equals(i.ExecutablePath, target.ExecutablePath, StringComparison.OrdinalIgnoreCase))
            ?.ExecutablePath ?? string.Empty;

        RebuildInstallationsList(selectPath: nextPath);
        if (string.IsNullOrWhiteSpace(nextPath))
        {
            _blenderExecutablePath = string.Empty;
            OnPropertyChanged(nameof(BlenderExecutablePath));
            OnPropertyChanged(nameof(IsBlenderPathValid));
            OnPropertyChanged(nameof(BlenderStatusBrush));
            OnPropertyChanged(nameof(BlenderStatusTooltip));
        }
        SaveCurrentSettings();
        RefreshPreviews();
    }

    private void RebuildJobBlenderOptions()
    {
        var defaultLabel = SelectedInstallation?.VersionLabel
                           ?? (IsBlenderPathValid
                               ? BlenderLocator.ParseVersionFromPath(BlenderExecutablePath, "Custom").Label
                               : "Not set");

        JobBlenderOptions.Clear();
        JobBlenderOptions.Add(new OptionItem(string.Empty, $"Default ({defaultLabel})"));

        foreach (var inst in DiscoveredInstallations)
            JobBlenderOptions.Add(new OptionItem(inst.ExecutablePath, inst.VersionLabel));

        OnPropertyChanged(nameof(SelectedJobBlenderOption));
    }

    private string? ResolveVersionLabelForPath(string executablePath)
    {
        var match = DiscoveredInstallations.FirstOrDefault(
            i => string.Equals(i.ExecutablePath, executablePath, StringComparison.OrdinalIgnoreCase));
        return match?.VersionLabel;
    }

    private RenderJobViewModel CreateJobViewModel(RenderJob job) =>
        new(job, OnJobEdited, ResolveVersionLabelForPath);

    private bool CanStartRender() => !IsRendering && Jobs.Count > 0 && EnabledJobCount > 0;

    private async Task StartRenderAsync()
    {
        BannerMessage = string.Empty;

        var enabledVms = Jobs.Where(j => j.IsEnabled).ToList();
        if (enabledVms.Count == 0)
        {
            BannerMessage = "Enable at least one .blend file in the queue to render.";
            return;
        }

        foreach (var vm in enabledVms)
        {
            var resolvedExe = BlenderCommandBuilder.ResolveBlenderExecutable(BlenderExecutablePath, vm.Model);
            if (string.IsNullOrWhiteSpace(resolvedExe) || !File.Exists(resolvedExe))
            {
                BannerMessage = string.IsNullOrWhiteSpace(vm.BlenderExecutablePath)
                    ? "Please select a valid default blender.exe first (top bar → + Add)."
                    : $"Blender executable for '{vm.FileName}' was not found: {vm.BlenderExecutablePath}";
                return;
            }

            if (!File.Exists(vm.FilePath))
            {
                BannerMessage = $"Blend file not found: {vm.FilePath}";
                return;
            }
        }

        var options = new BatchScriptOptions(
            ContinueOnError: ContinueOnError,
            KeepWindowOpen: KeepExternalCmdOpen,
            PostRenderAction: PostRenderAction);

        _activeRunJobCount = enabledVms.Count;
        IsRendering = true;
        _renderStopwatch.Restart();
        _elapsedTimer.Start();
        UpdateRenderingStatus();

        try
        {
            var result = await _runner.RunInWindowsTerminalAsync(
                BlenderExecutablePath,
                Jobs.Select(j => j.Model).ToList(),
                options);

            _renderStopwatch.Stop();
            _elapsedTimer.Stop();

            OverallStatusText = result.ExitCode == 0
                ? $"Terminal closed — finished {_activeRunJobCount} file(s) in {RenderQueueRunner.FormatDuration(result.Elapsed)}"
                : $"Terminal closed with code {result.ExitCode} after {RenderQueueRunner.FormatDuration(result.Elapsed)}";
        }
        catch (Exception ex)
        {
            _renderStopwatch.Stop();
            _elapsedTimer.Stop();
            BannerMessage = $"Failed to launch Windows Terminal: {ex.Message}";
            OverallStatusText = "Failed to launch terminal.";
        }
        finally
        {
            _elapsedTimer.Stop();
            IsRendering = false;
        }
    }

    private void UpdateRenderingStatus()
    {
        if (!IsRendering) return;
        var elapsed = RenderQueueRunner.FormatDuration(_renderStopwatch.Elapsed);
        RenderOverlayDetail = $"{_activeRunJobCount} file(s)  ·  Elapsed {elapsed}";
        OverallStatusText = $"Rendering in Windows Terminal...  ·  {elapsed}";
    }

    private void MoveSelectedUp()
    {
        if (SelectedJob is null) return;
        var idx = Jobs.IndexOf(SelectedJob);
        if (idx <= 0) return;

        var item = SelectedJob;
        Jobs.Move(idx, idx - 1);
        SelectedJob = item;
        RenumberJobs();
        RefreshPreviews();
        RaiseQueueCommandStates();
    }

    private void MoveSelectedDown()
    {
        if (SelectedJob is null) return;
        var idx = Jobs.IndexOf(SelectedJob);
        if (idx < 0 || idx >= Jobs.Count - 1) return;

        var item = SelectedJob;
        Jobs.Move(idx, idx + 1);
        SelectedJob = item;
        RenumberJobs();
        RefreshPreviews();
        RaiseQueueCommandStates();
    }

    private void DuplicateSelectedJob()
    {
        if (SelectedJob is null) return;
        var idx = Jobs.IndexOf(SelectedJob);
        var clone = CreateJobViewModel(SelectedJob.Model.Clone());
        Jobs.Insert(idx + 1, clone);
        RenumberJobs();
        SelectedJob = clone;
        NotifyQueueMetadataChanged();
    }

    private void RemoveSelectedJob()
    {
        if (SelectedJob is null) return;
        var idx = Jobs.IndexOf(SelectedJob);
        Jobs.RemoveAt(idx);
        RenumberJobs();

        SelectedJob = Jobs.Count > 0 ? Jobs[Math.Min(idx, Jobs.Count - 1)] : null;
        NotifyQueueMetadataChanged();
    }

    private void ClearAllJobs()
    {
        Jobs.Clear();
        SelectedJob = null;
        OverallStatusText = "Drop .blend files or folders anywhere to start.";
        NotifyQueueMetadataChanged();
    }

    private void ApplySelectedSettingsToAll()
    {
        if (SelectedJob is null) return;
        var source = SelectedJob.Model;
        foreach (var vm in Jobs)
        {
            if (vm != SelectedJob)
                vm.CopySettingsFrom(source);
        }
        RefreshPreviews();
        OverallStatusText = $"Applied settings from '{SelectedJob.FileName}' to all {Jobs.Count} file(s).";
    }

    private void OnJobEdited()
    {
        OnPropertyChanged(nameof(EnabledJobCount));
        OnPropertyChanged(nameof(QueueCountLabel));
        OnPropertyChanged(nameof(SelectedResolutionPresetOption));
        RefreshPreviews();
        StartRenderCommand.RaiseCanExecuteChanged();
    }

    private void NotifyQueueMetadataChanged()
    {
        OnPropertyChanged(nameof(IsQueueEmpty));
        OnPropertyChanged(nameof(HasJobs));
        OnPropertyChanged(nameof(EnabledJobCount));
        OnPropertyChanged(nameof(QueueCountLabel));
        RefreshPreviews();
        RaiseQueueCommandStates();

        if (!IsRendering)
        {
            OverallStatusText = Jobs.Count == 0
                ? "Drop .blend files or folders anywhere to start."
                : $"Ready — {EnabledJobCount} of {Jobs.Count} file(s) queued.";
        }
    }

    private void RefreshPreviews()
    {
        SelectedCommandPreview = SelectedJob is not null
            ? SelectedJob.FormatCommandPreview(BlenderExecutablePath)
            : "Select a .blend file in the queue to preview its Blender command.";

        BatchScriptPreview = BuildCurrentBatchScript();
    }

    private void RenumberJobs()
    {
        for (var i = 0; i < Jobs.Count; i++)
            Jobs[i].QueueNumber = i + 1;
    }

    private void RaiseQueueCommandStates()
    {
        RemoveSelectedBlenderCommand.RaiseCanExecuteChanged();
        MoveUpCommand.RaiseCanExecuteChanged();
        MoveDownCommand.RaiseCanExecuteChanged();
        DuplicateJobCommand.RaiseCanExecuteChanged();
        RemoveSelectedCommand.RaiseCanExecuteChanged();
        ClearAllCommand.RaiseCanExecuteChanged();
        ApplySelectedToAllCommand.RaiseCanExecuteChanged();
        StartRenderCommand.RaiseCanExecuteChanged();
    }

    private void LoadSavedSettings()
    {
        var s = SettingsStore.LoadSettings();
        _blenderExecutablePath = s.BlenderExecutablePath ?? string.Empty;
        _customBlenderPaths.Clear();
        if (s.CustomBlenderPaths is { Count: > 0 })
        {
            foreach (var p in s.CustomBlenderPaths)
            {
                if (!string.IsNullOrWhiteSpace(p) &&
                    !_customBlenderPaths.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)))
                {
                    _customBlenderPaths.Add(p.Trim());
                }
            }
        }
        _continueOnError = s.ContinueOnError;
        _keepExternalCmdOpen = s.KeepExternalCmdOpen;
        _postRenderAction = s.PostRenderAction;
    }

    private void SaveCurrentSettings()
    {
        try
        {
            SettingsStore.SaveSettings(new AppSettings
            {
                BlenderExecutablePath = BlenderExecutablePath,
                CustomBlenderPaths = _customBlenderPaths.ToList(),
                ContinueOnError = ContinueOnError,
                KeepExternalCmdOpen = KeepExternalCmdOpen,
                PostRenderAction = PostRenderAction
            });
        }
        catch
        {
            // Non-fatal if settings path is read-only
        }
    }
}
