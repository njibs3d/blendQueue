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
    private readonly StringBuilder _terminalBuffer = new();
    private readonly DispatcherTimer _elapsedTimer;
    private readonly Stopwatch _queueStopwatch = new();
    private readonly List<string> _customBlenderPaths = [];

    private bool _isSyncingBlenderSelection;
    private string _blenderExecutablePath = string.Empty;
    private BlenderInstallation? _selectedInstallation;
    private RenderJobViewModel? _selectedJob;
    private bool _isRendering;
    private bool _isDragOver;
    private bool _continueOnError = true;
    private bool _autoScrollTerminal = true;
    private bool _keepExternalCmdOpen = true;
    private bool _pauseAfterCurrent;
    private ExecutionMode _executionMode = ExecutionMode.IntegratedTerminal;
    private PostRenderAction _postRenderAction = PostRenderAction.None;
    private int _selectedBottomTabIndex;

    private string _terminalOutput = string.Empty;
    private string _selectedCommandPreview = string.Empty;
    private string _batchScriptPreview = string.Empty;
    private double _overallProgressPercent;
    private string _overallStatusText = "Drop .blend files or folders anywhere to start.";
    private string _bannerMessage = string.Empty;
    private int _completedCount;
    private int _totalEnabledRunCount;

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

    public IReadOnlyList<string> ExecutionModeLabels { get; } =
    [
        "Built-in Live Terminal",
        "Open External Windows CMD"
    ];

    public IReadOnlyList<string> PostRenderActionLabels { get; } =
    [
        "Do Nothing",
        "Play Beep Sound",
        "Open Output Folder",
        "Sleep PC",
        "Shutdown PC (60s)"
    ];

    public event Action? TerminalLogAppended;

    public RelayCommand RescanBlenderCommand { get; }
    public RelayCommand RemoveSelectedBlenderCommand { get; }
    public RelayCommand MoveUpCommand { get; }
    public RelayCommand MoveDownCommand { get; }
    public RelayCommand DuplicateJobCommand { get; }
    public RelayCommand RemoveSelectedCommand { get; }
    public RelayCommand ClearCompletedCommand { get; }
    public RelayCommand ClearAllCommand { get; }
    public RelayCommand ResetStatusesCommand { get; }
    public RelayCommand ApplySelectedToAllCommand { get; }
    public RelayCommand ClearTerminalCommand { get; }
    public RelayCommand SkipCurrentJobCommand { get; }
    public RelayCommand StopQueueCommand { get; }
    public RelayCommand TogglePauseAfterCurrentCommand { get; }
    public AsyncRelayCommand StartRenderCommand { get; }

    public MainWindowViewModel()
    {
        RescanBlenderCommand = new RelayCommand(ScanBlenderInstallations);
        RemoveSelectedBlenderCommand = new RelayCommand(RemoveSelectedCustomBlender, () => !IsRendering && CanRemoveSelectedBlender);
        MoveUpCommand = new RelayCommand(MoveSelectedUp, () => !IsRendering && SelectedJob is not null && Jobs.IndexOf(SelectedJob) > 0);
        MoveDownCommand = new RelayCommand(MoveSelectedDown, () => !IsRendering && SelectedJob is not null && Jobs.IndexOf(SelectedJob) >= 0 && Jobs.IndexOf(SelectedJob) < Jobs.Count - 1);
        DuplicateJobCommand = new RelayCommand(DuplicateSelectedJob, () => !IsRendering && SelectedJob is not null);
        RemoveSelectedCommand = new RelayCommand(RemoveSelectedJob, () => !IsRendering && SelectedJob is not null);
        ClearCompletedCommand = new RelayCommand(ClearCompletedJobs, () => !IsRendering && Jobs.Any(j => j.Status == RenderJobStatus.Completed));
        ClearAllCommand = new RelayCommand(ClearAllJobs, () => !IsRendering && Jobs.Count > 0);
        ResetStatusesCommand = new RelayCommand(ResetAllStatuses, () => !IsRendering && Jobs.Count > 0);
        ApplySelectedToAllCommand = new RelayCommand(ApplySelectedSettingsToAll, () => !IsRendering && SelectedJob is not null && Jobs.Count > 1);
        ClearTerminalCommand = new RelayCommand(ClearTerminal);
        SkipCurrentJobCommand = new RelayCommand(() => _runner.CancelCurrentJob(), () => IsRendering);
        StopQueueCommand = new RelayCommand(() => _runner.CancelAll(), () => IsRendering);
        TogglePauseAfterCurrentCommand = new RelayCommand(TogglePauseAfterCurrent, () => IsRendering);
        StartRenderCommand = new AsyncRelayCommand(StartRenderAsync, CanStartRender);

        _runner.LogReceived += OnRunnerLog;
        _runner.JobStarted += OnRunnerJobStarted;
        _runner.JobProgress += OnRunnerJobProgress;
        _runner.JobFinished += OnRunnerJobFinished;

        _elapsedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _elapsedTimer.Tick += (_, _) => UpdateRunningStatusHeader();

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
            {
                SyncInstallationForPath(v);
            }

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

            return ResolutionPresetOptions[^1]; // Custom
        }
        set
        {
            if (SelectedJob is null || value is null) return;
            var preset = BlenderCommandBuilder.ResolutionPresets.FirstOrDefault(p => p.Key == value.Value);
            if (preset.Key == "blend")
            {
                SelectedJob.ApplyResolutionPreset(null, null);
            }
            else if (preset.W.HasValue && preset.H.HasValue)
            {
                SelectedJob.ApplyResolutionPreset(preset.W, preset.H);
            }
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

    public ExecutionMode ExecutionMode
    {
        get => _executionMode;
        set
        {
            if (SetProperty(ref _executionMode, value))
            {
                OnPropertyChanged(nameof(SelectedExecutionModeIndex));
                OnPropertyChanged(nameof(IsExternalCmdMode));
                OnPropertyChanged(nameof(RenderButtonText));
                RefreshPreviews();
                SaveCurrentSettings();
            }
        }
    }

    public int SelectedExecutionModeIndex
    {
        get => (int)ExecutionMode;
        set
        {
            if (value is 0 or 1)
                ExecutionMode = (ExecutionMode)value;
        }
    }

    public bool IsExternalCmdMode => ExecutionMode == ExecutionMode.ExternalCmd;

    public string RenderButtonText
    {
        get
        {
            if (IsRendering) return "RENDERING...";
            if (ExecutionMode == ExecutionMode.ExternalCmd) return "▶  RENDER!!! (CMD)";
            var hasCompleted = Jobs.Any(j => j.IsEnabled && j.Status == RenderJobStatus.Completed);
            var hasRemaining = Jobs.Any(j => j.IsEnabled && j.Status != RenderJobStatus.Completed);
            return hasCompleted && hasRemaining ? "▶  RESUME RENDER!!!" : "▶  RENDER!!!";
        }
    }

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

    public bool AutoScrollTerminal
    {
        get => _autoScrollTerminal;
        set
        {
            if (SetProperty(ref _autoScrollTerminal, value))
                SaveCurrentSettings();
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

    public bool PauseAfterCurrent
    {
        get => _pauseAfterCurrent;
        set
        {
            if (SetProperty(ref _pauseAfterCurrent, value))
                OnPropertyChanged(nameof(PauseAfterCurrentLabel));
        }
    }

    public string PauseAfterCurrentLabel => PauseAfterCurrent ? "Resume Queue" : "Pause After Current";

    public int SelectedBottomTabIndex
    {
        get => _selectedBottomTabIndex;
        set
        {
            if (SetProperty(ref _selectedBottomTabIndex, value))
            {
                OnPropertyChanged(nameof(IsLiveTerminalTab));
                OnPropertyChanged(nameof(IsBatchScriptTab));
            }
        }
    }

    public bool IsLiveTerminalTab => SelectedBottomTabIndex == 0;
    public bool IsBatchScriptTab => SelectedBottomTabIndex == 1;

    public string TerminalOutput
    {
        get => _terminalOutput;
        set => SetProperty(ref _terminalOutput, value);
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

    public double OverallProgressPercent
    {
        get => _overallProgressPercent;
        set => SetProperty(ref _overallProgressPercent, value);
    }

    public string OverallStatusText
    {
        get => _overallStatusText;
        set => SetProperty(ref _overallStatusText, value);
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

    /// <summary>
    /// Adds a manually browsed Blender executable to the saved versions list, detects its actual version,
    /// and optionally selects it as the active default version in the top bar.
    /// </summary>
    public BlenderInstallation? AddBlenderVersion(string executablePath, bool selectAsDefault = true)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            return null;

        var normalized = executablePath.Trim();
        if (!_customBlenderPaths.Any(p => string.Equals(p, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            _customBlenderPaths.Add(normalized);
        }

        RebuildInstallationsList(selectPath: selectAsDefault ? normalized : BlenderExecutablePath);
        SaveCurrentSettings();

        var added = DiscoveredInstallations.FirstOrDefault(
            i => string.Equals(i.ExecutablePath, normalized, StringComparison.OrdinalIgnoreCase));

        if (added is not null)
        {
            AppendLog($"[BLENDER] Added {added.VersionLabel}: {added.ExecutablePath}");
        }

        return added;
    }

    /// <summary>
    /// Adds a manually browsed Blender executable and assigns it specifically to the currently selected .blend file.
    /// </summary>
    public void AssignBlenderVersionToSelectedJob(string executablePath)
    {
        if (SelectedJob is null || string.IsNullOrWhiteSpace(executablePath))
            return;

        var added = AddBlenderVersion(executablePath, selectAsDefault: false);
        var resolvedPath = added?.ExecutablePath ?? executablePath.Trim();
        SelectedJob.BlenderExecutablePath = resolvedPath;
        OnPropertyChanged(nameof(SelectedJobBlenderOption));
        AppendLog($"[QUEUE] Assigned {added?.VersionLabel ?? resolvedPath} to '{SelectedJob.FileName}'.");
    }

    public int AddPaths(IEnumerable<string> rawPaths)
    {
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
        AppendLog($"[QUEUE] Added {blendFiles.Count} .blend file(s) to queue.");
        return blendFiles.Count;
    }

    public void SaveQueueToFile(string filePath)
    {
        var doc = new QueueDocument
        {
            BlenderExecutablePath = BlenderExecutablePath,
            Jobs = Jobs.Select(j => j.Model).ToList()
        };
        SettingsStore.SaveQueue(filePath, doc);
        AppendLog($"[QUEUE] Saved queue ({Jobs.Count} job(s)) to {filePath}");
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
        AppendLog($"[QUEUE] Loaded queue ({Jobs.Count} job(s)) from {filePath}");
    }

    public void ExportBatchScriptToFile(string filePath)
    {
        var script = BuildCurrentBatchScript();
        var normalized = script.Replace("\r\n", "\n").Replace("\n", "\r\n");
        File.WriteAllText(filePath, normalized, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        AppendLog($"[CMD] Exported Windows batch script to {filePath}");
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
            {
                SelectInstallationSilently(first);
                AppendLog($"[BLENDER] Auto-detected {first.VersionLabel}: {first.ExecutablePath}");
            }
            else
            {
                AppendLog("[BLENDER] No Blender installation auto-detected. Click '+ Add' to locate blender.exe.");
            }
        }
        else if (SelectedInstallation is not null)
        {
            AppendLog($"[BLENDER] Ready ({DiscoveredInstallations.Count} version(s) available) — Default: {SelectedInstallation.VersionLabel}");
        }
    }

    private void RebuildInstallationsList(string? selectPath)
    {
        // Ensure currently active valid path is kept in custom list if it isn't auto-detected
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
            // User typed/pasted a valid new blender.exe path — detect its version and select it immediately!
            if (!_customBlenderPaths.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)))
                _customBlenderPaths.Add(path);

            RebuildInstallationsList(selectPath: path);
        }
        else
        {
            // Path doesn't exist yet — clear stale dropdown selection so it doesn't show the wrong version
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

        // Clear any jobs that pointed to the removed custom path
        foreach (var job in Jobs)
        {
            if (string.Equals(job.BlenderExecutablePath, target.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                job.BlenderExecutablePath = string.Empty;
        }

        AppendLog($"[BLENDER] Removed custom version: {target.VersionLabel} ({target.ExecutablePath})");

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
        {
            JobBlenderOptions.Add(new OptionItem(inst.ExecutablePath, inst.VersionLabel));
        }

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

    private bool CanStartRender()
    {
        if (IsRendering) return false;
        if (Jobs.Count == 0 || EnabledJobCount == 0) return false;
        return true;
    }

    private async Task StartRenderAsync()
    {
        BannerMessage = string.Empty;

        var enabledVms = Jobs.Where(j => j.IsEnabled).ToList();
        if (enabledVms.Count == 0)
        {
            BannerMessage = "Enable at least one .blend file in the queue to render.";
            return;
        }

        // Validate every enabled job has a valid resolved Blender executable (default or per-file override)
        foreach (var vm in enabledVms)
        {
            var resolvedExe = BlenderCommandBuilder.ResolveBlenderExecutable(BlenderExecutablePath, vm.Model);
            if (string.IsNullOrWhiteSpace(resolvedExe) || !File.Exists(resolvedExe))
            {
                BannerMessage = string.IsNullOrWhiteSpace(vm.BlenderExecutablePath)
                    ? "Please select a valid default blender.exe first (top bar → + Add)."
                    : $"Blender executable for '{vm.FileName}' was not found: {vm.BlenderExecutablePath}";
                AppendLog($"[ERROR] {BannerMessage}");
                return;
            }
        }

        if (ExecutionMode == ExecutionMode.ExternalCmd)
        {
            var options = new BatchScriptOptions(
                ContinueOnError: ContinueOnError,
                KeepWindowOpen: KeepExternalCmdOpen,
                PostRenderAction: PostRenderAction);

            var batPath = _runner.LaunchInExternalCmd(
                BlenderExecutablePath,
                Jobs.Select(j => j.Model).ToList(),
                options);

            OverallStatusText = $"Launched in Windows CMD ({enabledVms.Count} job(s)) · {Path.GetFileName(batPath)}";
            SelectedBottomTabIndex = 0;
            return;
        }

        // Integrated Live Terminal Mode
        var jobsToRunVms = enabledVms.Where(j => j.Status != RenderJobStatus.Completed).ToList();
        if (jobsToRunVms.Count == 0)
        {
            jobsToRunVms = enabledVms;
        }

        foreach (var vm in jobsToRunVms)
            vm.ResetRuntimeState();

        foreach (var vm in Jobs.Where(j => !j.IsEnabled))
            vm.Status = RenderJobStatus.Skipped;

        _completedCount = 0;
        _totalEnabledRunCount = jobsToRunVms.Count;
        OverallProgressPercent = 0;
        PauseAfterCurrent = false;
        IsRendering = true;
        SelectedBottomTabIndex = 0;

        _queueStopwatch.Restart();
        _elapsedTimer.Start();
        UpdateRunningStatusHeader();

        try
        {
            var summary = await _runner.RunIntegratedAsync(
                BlenderExecutablePath,
                jobsToRunVms.Select(j => j.Model).ToList(),
                ContinueOnError);

            _queueStopwatch.Stop();
            _elapsedTimer.Stop();

            OverallProgressPercent = summary.Cancelled > 0 ? OverallProgressPercent : 100;
            OverallStatusText = $"Finished in {RenderQueueRunner.FormatDuration(summary.TotalElapsed)}  ·  Done: {summary.Succeeded}  ·  Failed: {summary.Failed}" +
                                (summary.Cancelled > 0 ? $"  ·  Cancelled: {summary.Cancelled}" : "");

            if (summary.Cancelled == 0 && PostRenderAction != PostRenderAction.None)
            {
                PostRenderActions.Execute(PostRenderAction, summary.LastOutputDirectory, msg => AppendLog(msg));
            }
        }
        finally
        {
            _elapsedTimer.Stop();
            IsRendering = false;
            PauseAfterCurrent = false;
            OnPropertyChanged(nameof(RenderButtonText));
        }
    }

    private void OnRunnerLog(string line, bool isError)
    {
        Dispatcher.UIThread.Post(() => AppendLog(line));
    }

    private void OnRunnerJobStarted(JobStartedEvent ev)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var vm = FindJobVm(ev.Job.Id);
            if (vm is not null)
            {
                vm.Status = RenderJobStatus.Rendering;
                vm.StatusDetail = "Starting Blender...";
                vm.IsProgressIndeterminate = true;
                vm.ProgressPercent = 0;
                SelectedJob = vm;
            }
            UpdateRunningStatusHeader();
        });
    }

    private void OnRunnerJobProgress(JobProgressEvent ev)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var vm = FindJobVm(ev.Job.Id);
            if (vm is null) return;

            if (!string.IsNullOrWhiteSpace(ev.Update.SummaryText))
                vm.StatusDetail = ev.Update.SummaryText;

            if (ev.Update.LastSavedFile is not null)
                vm.LastSavedFile = ev.Update.LastSavedFile;

            if (ev.EstimatedPercent.HasValue)
            {
                vm.IsProgressIndeterminate = false;
                vm.ProgressPercent = ev.EstimatedPercent.Value;

                if (_totalEnabledRunCount > 0)
                {
                    OverallProgressPercent = Math.Clamp(
                        ((_completedCount + ev.EstimatedPercent.Value / 100.0) / _totalEnabledRunCount) * 100.0,
                        0, 100);
                }
            }
        });
    }

    private void OnRunnerJobFinished(JobFinishedEvent ev)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var vm = FindJobVm(ev.Job.Id);
            if (vm is not null)
            {
                vm.Status = ev.FinalStatus;
                vm.IsProgressIndeterminate = false;
                vm.ProgressPercent = ev.FinalStatus == RenderJobStatus.Completed ? 100 : vm.ProgressPercent;
                vm.ElapsedText = RenderQueueRunner.FormatDuration(ev.Elapsed);
                vm.LastSavedFile = ev.LastSavedFile ?? vm.LastSavedFile;

                vm.StatusDetail = ev.FinalStatus switch
                {
                    RenderJobStatus.Completed => ev.LastSavedFile is not null
                        ? $"Saved {Path.GetFileName(ev.LastSavedFile)}"
                        : "Completed",
                    RenderJobStatus.Failed => !string.IsNullOrWhiteSpace(ev.ErrorMessage)
                        ? ev.ErrorMessage
                        : $"Exited with code {ev.ExitCode}",
                    RenderJobStatus.Cancelled => "Cancelled by user",
                    _ => vm.StatusDetail
                };
            }

            _completedCount++;
            if (_totalEnabledRunCount > 0)
            {
                OverallProgressPercent = Math.Clamp((_completedCount / (double)_totalEnabledRunCount) * 100.0, 0, 100);
            }
            UpdateRunningStatusHeader();
            ClearCompletedCommand.RaiseCanExecuteChanged();
        });
    }

    private void UpdateRunningStatusHeader()
    {
        if (!IsRendering) return;
        var currentIndex = Math.Min(_completedCount + 1, Math.Max(1, _totalEnabledRunCount));
        OverallStatusText = $"Rendering job {currentIndex} / {_totalEnabledRunCount}  ·  Elapsed {RenderQueueRunner.FormatDuration(_queueStopwatch.Elapsed)}";
    }

    private void TogglePauseAfterCurrent()
    {
        PauseAfterCurrent = !PauseAfterCurrent;
        _runner.RequestPauseAfterCurrent(PauseAfterCurrent);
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

        if (Jobs.Count > 0)
            SelectedJob = Jobs[Math.Min(idx, Jobs.Count - 1)];
        else
            SelectedJob = null;

        NotifyQueueMetadataChanged();
    }

    private void ClearCompletedJobs()
    {
        var completed = Jobs.Where(j => j.Status == RenderJobStatus.Completed).ToList();
        foreach (var item in completed)
            Jobs.Remove(item);

        RenumberJobs();
        if (SelectedJob is not null && !Jobs.Contains(SelectedJob))
            SelectedJob = Jobs.FirstOrDefault();

        NotifyQueueMetadataChanged();
    }

    private void ClearAllJobs()
    {
        Jobs.Clear();
        SelectedJob = null;
        OverallProgressPercent = 0;
        OverallStatusText = "Drop .blend files or folders anywhere to start.";
        NotifyQueueMetadataChanged();
    }

    private void ResetAllStatuses()
    {
        foreach (var job in Jobs)
            job.ResetRuntimeState();
        OverallProgressPercent = 0;
        OverallStatusText = $"Ready — {EnabledJobCount} job(s) queued.";
        ClearCompletedCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(RenderButtonText));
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
        AppendLog($"[QUEUE] Applied settings from '{SelectedJob.FileName}' to all {Jobs.Count} job(s).");
    }

    private void ClearTerminal()
    {
        _terminalBuffer.Clear();
        TerminalOutput = string.Empty;
    }

    private void AppendLog(string line)
    {
        if (_terminalBuffer.Length > 250_000)
        {
            _terminalBuffer.Remove(0, 80_000);
        }
        _terminalBuffer.AppendLine(line);
        TerminalOutput = _terminalBuffer.ToString();
        TerminalLogAppended?.Invoke();
    }

    private void OnJobEdited()
    {
        OnPropertyChanged(nameof(EnabledJobCount));
        OnPropertyChanged(nameof(QueueCountLabel));
        OnPropertyChanged(nameof(SelectedResolutionPresetOption));
        RefreshPreviews();
        StartRenderCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(RenderButtonText));
    }

    private void NotifyQueueMetadataChanged()
    {
        OnPropertyChanged(nameof(IsQueueEmpty));
        OnPropertyChanged(nameof(HasJobs));
        OnPropertyChanged(nameof(EnabledJobCount));
        OnPropertyChanged(nameof(QueueCountLabel));
        OnPropertyChanged(nameof(RenderButtonText));
        RefreshPreviews();
        RaiseQueueCommandStates();

        if (!IsRendering)
        {
            OverallStatusText = Jobs.Count == 0
                ? "Drop .blend files or folders anywhere to start."
                : $"Ready — {EnabledJobCount} of {Jobs.Count} job(s) queued.";
        }
    }

    private void RefreshPreviews()
    {
        SelectedCommandPreview = SelectedJob is not null
            ? SelectedJob.FormatCommandPreview(BlenderExecutablePath)
            : "Select a .blend file in the queue to preview its Blender terminal command.";

        BatchScriptPreview = BuildCurrentBatchScript();
    }

    private void RenumberJobs()
    {
        for (var i = 0; i < Jobs.Count; i++)
            Jobs[i].QueueNumber = i + 1;
    }

    private RenderJobViewModel? FindJobVm(Guid id) => Jobs.FirstOrDefault(j => j.Model.Id == id);

    private void RaiseQueueCommandStates()
    {
        RemoveSelectedBlenderCommand.RaiseCanExecuteChanged();
        MoveUpCommand.RaiseCanExecuteChanged();
        MoveDownCommand.RaiseCanExecuteChanged();
        DuplicateJobCommand.RaiseCanExecuteChanged();
        RemoveSelectedCommand.RaiseCanExecuteChanged();
        ClearCompletedCommand.RaiseCanExecuteChanged();
        ClearAllCommand.RaiseCanExecuteChanged();
        ResetStatusesCommand.RaiseCanExecuteChanged();
        ApplySelectedToAllCommand.RaiseCanExecuteChanged();
        SkipCurrentJobCommand.RaiseCanExecuteChanged();
        StopQueueCommand.RaiseCanExecuteChanged();
        TogglePauseAfterCurrentCommand.RaiseCanExecuteChanged();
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
        _executionMode = s.ExecutionMode;
        _continueOnError = s.ContinueOnError;
        _autoScrollTerminal = s.AutoScrollTerminal;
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
                ExecutionMode = ExecutionMode,
                ContinueOnError = ContinueOnError,
                AutoScrollTerminal = AutoScrollTerminal,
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
