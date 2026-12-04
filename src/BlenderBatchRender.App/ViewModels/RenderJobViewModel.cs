using Avalonia.Media;
using BlenderBatchRender.Core.Models;
using BlenderBatchRender.Core.Services;

namespace BlenderBatchRender.App.ViewModels;

public sealed record OptionItem(string Value, string Label)
{
    public override string ToString() => Label;
}

public sealed class RenderJobViewModel : ViewModelBase
{
    private readonly Action _onChanged;
    private readonly Func<string, string?>? _resolveVersionLabel;
    private int _queueNumber;
    private RenderJobStatus _status;
    private string _statusDetail = string.Empty;
    private double _progressPercent;
    private bool _isProgressIndeterminate;
    private string _elapsedText = string.Empty;
    private string? _lastSavedFile;
    private string _startFrameText;
    private string _endFrameText;
    private string _frameStepText;
    private string _resolutionXText;
    private string _resolutionYText;
    private string _resolutionPercentText;
    private string _samplesOverrideText;

    public RenderJob Model { get; }

    public RenderJobViewModel(RenderJob model, Action onChanged, Func<string, string?>? resolveVersionLabel = null)
    {
        Model = model;
        _onChanged = onChanged;
        _resolveVersionLabel = resolveVersionLabel;
        _status = model.Status;
        _startFrameText = model.StartFrame?.ToString() ?? string.Empty;
        _endFrameText = model.EndFrame?.ToString() ?? string.Empty;
        _frameStepText = Math.Max(1, model.FrameStep).ToString();
        _resolutionXText = model.ResolutionX?.ToString() ?? string.Empty;
        _resolutionYText = model.ResolutionY?.ToString() ?? string.Empty;
        _resolutionPercentText = model.ResolutionPercent?.ToString() ?? string.Empty;
        _samplesOverrideText = model.SamplesOverride?.ToString() ?? string.Empty;
    }

    public int QueueNumber
    {
        get => _queueNumber;
        set
        {
            if (SetProperty(ref _queueNumber, value))
                OnPropertyChanged(nameof(QueueNumberLabel));
        }
    }

    public string QueueNumberLabel => QueueNumber.ToString("00");
    public string FilePath => Model.FilePath;
    public string FileName => Model.FileName;
    public string DirectoryPath => Model.DirectoryPath;

    public bool IsEnabled
    {
        get => Model.IsEnabled;
        set
        {
            if (Model.IsEnabled == value) return;
            Model.IsEnabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(RowOpacity));
            _onChanged();
        }
    }

    public double RowOpacity => IsEnabled ? 1.0 : 0.42;

    public RenderMode Mode
    {
        get => Model.Mode;
        set
        {
            if (Model.Mode == value) return;
            Model.Mode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsFullAnimationMode));
            OnPropertyChanged(nameof(IsFrameRangeMode));
            OnPropertyChanged(nameof(IsCustomFrameMode));
            OnPropertyChanged(nameof(FrameRangeHint));
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public bool IsFullAnimationMode
    {
        get => Mode == RenderMode.Animation;
        set { if (value) Mode = RenderMode.Animation; }
    }

    public bool IsFrameRangeMode
    {
        get => Mode == RenderMode.FrameRange;
        set { if (value) Mode = RenderMode.FrameRange; }
    }

    public bool IsCustomFrameMode
    {
        get => Mode == RenderMode.SingleOrCustomFrames;
        set { if (value) Mode = RenderMode.SingleOrCustomFrames; }
    }

    public string StartFrameText
    {
        get => _startFrameText;
        set
        {
            var cleaned = value ?? string.Empty;
            if (!SetProperty(ref _startFrameText, cleaned))
                return;

            if (string.IsNullOrWhiteSpace(cleaned))
                Model.StartFrame = null;
            else if (int.TryParse(cleaned.Trim(), out var parsed))
                Model.StartFrame = parsed;

            if (Mode != RenderMode.FrameRange && !string.IsNullOrWhiteSpace(cleaned))
                Mode = RenderMode.FrameRange;

            OnPropertyChanged(nameof(FrameRangeHint));
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public string EndFrameText
    {
        get => _endFrameText;
        set
        {
            var cleaned = value ?? string.Empty;
            if (!SetProperty(ref _endFrameText, cleaned))
                return;

            if (string.IsNullOrWhiteSpace(cleaned))
                Model.EndFrame = null;
            else if (int.TryParse(cleaned.Trim(), out var parsed))
                Model.EndFrame = parsed;

            if (Mode != RenderMode.FrameRange && !string.IsNullOrWhiteSpace(cleaned))
                Mode = RenderMode.FrameRange;

            OnPropertyChanged(nameof(FrameRangeHint));
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public string FrameStepText
    {
        get => _frameStepText;
        set
        {
            var cleaned = value ?? string.Empty;
            if (!SetProperty(ref _frameStepText, cleaned))
                return;

            var parsedStep = int.TryParse(cleaned.Trim(), out var parsed) && parsed >= 1 ? parsed : 1;
            if (Model.FrameStep != parsedStep)
            {
                Model.FrameStep = parsedStep;
                OnPropertyChanged(nameof(FrameStep));
                OnPropertyChanged(nameof(FrameRangeHint));
                OnPropertyChanged(nameof(SettingsSummary));
                _onChanged();
            }
        }
    }

    public decimal? FrameStep
    {
        get => Model.FrameStep;
        set
        {
            var v = Math.Max(1, (int)(value ?? 1));
            if (Model.FrameStep == v) return;
            Model.FrameStep = v;
            _frameStepText = v.ToString();
            OnPropertyChanged();
            OnPropertyChanged(nameof(FrameStepText));
            OnPropertyChanged(nameof(FrameRangeHint));
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public string FrameSpec
    {
        get => Model.FrameSpec;
        set
        {
            var v = value ?? "1";
            if (Model.FrameSpec == v) return;
            Model.FrameSpec = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public string FrameRangeHint
    {
        get
        {
            if (Mode != RenderMode.FrameRange)
                return "Uses the start & end frames saved in the .blend file.";

            var s = Model.StartFrame;
            var e = Model.EndFrame;
            var step = Math.Max(1, Model.FrameStep);
            var stepText = step > 1 ? $" · step {step}" : "";

            if (s.HasValue && e.HasValue)
            {
                var effEnd = Math.Max(s.Value, e.Value);
                var count = ((effEnd - s.Value) / step) + 1;
                return $"Frames {s.Value} → {effEnd} ({count} frame{(count == 1 ? "" : "s")}{stepText})";
            }
            if (s.HasValue)
                return $"From frame {s.Value} → .blend end{stepText}";
            if (e.HasValue)
                return $"From .blend start → frame {e.Value}{stepText}";
            return $"Uses .blend start & end frames{stepText}";
        }
    }

    // --- Render Output Override Properties ---

    public bool OverrideOutput
    {
        get => Model.OverrideOutput;
        set
        {
            if (Model.OverrideOutput == value) return;
            Model.OverrideOutput = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ResolvedOutputPreview));
            OnPropertyChanged(nameof(HasResolvedOutputPreview));
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public string OutputPath
    {
        get => Model.OutputPath;
        set
        {
            var v = value ?? string.Empty;
            if (Model.OutputPath == v) return;
            Model.OutputPath = v;
            if (!string.IsNullOrWhiteSpace(v) && !Model.OverrideOutput)
            {
                Model.OverrideOutput = true;
                OnPropertyChanged(nameof(OverrideOutput));
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(ResolvedOutputPreview));
            OnPropertyChanged(nameof(HasResolvedOutputPreview));
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public string OutputFileNamePattern
    {
        get => Model.OutputFileNamePattern;
        set
        {
            var v = value ?? string.Empty;
            if (Model.OutputFileNamePattern == v) return;
            Model.OutputFileNamePattern = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ResolvedOutputPreview));
            OnPropertyChanged(nameof(HasResolvedOutputPreview));
            _onChanged();
        }
    }

    public bool CreateSubfolderPerFile
    {
        get => Model.CreateSubfolderPerFile;
        set
        {
            if (Model.CreateSubfolderPerFile == value) return;
            Model.CreateSubfolderPerFile = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ResolvedOutputPreview));
            OnPropertyChanged(nameof(HasResolvedOutputPreview));
            _onChanged();
        }
    }

    public string ResolvedOutputPreview
    {
        get
        {
            if (!Model.OverrideOutput)
                return string.Empty;
            var resolved = BlenderCommandBuilder.ResolveOutputPath(Model);
            return string.IsNullOrWhiteSpace(resolved) ? string.Empty : $"→ {resolved}";
        }
    }

    public bool HasResolvedOutputPreview => !string.IsNullOrWhiteSpace(ResolvedOutputPreview);

    public string OutputFormat
    {
        get => Model.OutputFormat;
        set
        {
            var v = value ?? string.Empty;
            if (Model.OutputFormat == v) return;
            Model.OutputFormat = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public string ResolutionXText
    {
        get => _resolutionXText;
        set
        {
            var cleaned = value ?? string.Empty;
            if (!SetProperty(ref _resolutionXText, cleaned))
                return;

            Model.ResolutionX = int.TryParse(cleaned.Trim(), out var parsed) && parsed > 0 ? parsed : null;
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public string ResolutionYText
    {
        get => _resolutionYText;
        set
        {
            var cleaned = value ?? string.Empty;
            if (!SetProperty(ref _resolutionYText, cleaned))
                return;

            Model.ResolutionY = int.TryParse(cleaned.Trim(), out var parsed) && parsed > 0 ? parsed : null;
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public string ResolutionPercentText
    {
        get => _resolutionPercentText;
        set
        {
            var cleaned = value ?? string.Empty;
            if (!SetProperty(ref _resolutionPercentText, cleaned))
                return;

            Model.ResolutionPercent = int.TryParse(cleaned.Trim(), out var parsed) && parsed > 0 ? parsed : null;
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public string SamplesOverrideText
    {
        get => _samplesOverrideText;
        set
        {
            var cleaned = value ?? string.Empty;
            if (!SetProperty(ref _samplesOverrideText, cleaned))
                return;

            Model.SamplesOverride = int.TryParse(cleaned.Trim(), out var parsed) && parsed > 0 ? parsed : null;
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public bool SkipExistingFrames
    {
        get => Model.SkipExistingFrames;
        set
        {
            if (Model.SkipExistingFrames == value) return;
            Model.SkipExistingFrames = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public bool TransparentBackground
    {
        get => Model.TransparentBackground;
        set
        {
            if (Model.TransparentBackground == value) return;
            Model.TransparentBackground = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public void ApplyResolutionPreset(int? w, int? h)
    {
        Model.ResolutionX = w;
        Model.ResolutionY = h;
        _resolutionXText = w?.ToString() ?? string.Empty;
        _resolutionYText = h?.ToString() ?? string.Empty;
        OnPropertyChanged(nameof(ResolutionXText));
        OnPropertyChanged(nameof(ResolutionYText));
        OnPropertyChanged(nameof(SettingsSummary));
        _onChanged();
    }

    public string RenderEngine
    {
        get => Model.RenderEngine;
        set
        {
            var v = value ?? string.Empty;
            if (Model.RenderEngine == v) return;
            Model.RenderEngine = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public string CyclesDevice
    {
        get => Model.CyclesDevice;
        set
        {
            var v = value ?? string.Empty;
            if (Model.CyclesDevice == v) return;
            Model.CyclesDevice = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public string SceneName
    {
        get => Model.SceneName;
        set
        {
            var v = value ?? string.Empty;
            if (Model.SceneName == v) return;
            Model.SceneName = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public string ExtraArgs
    {
        get => Model.ExtraArgs;
        set
        {
            var v = value ?? string.Empty;
            if (Model.ExtraArgs == v) return;
            Model.ExtraArgs = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public string BlenderExecutablePath
    {
        get => Model.BlenderExecutablePath;
        set
        {
            var v = value ?? string.Empty;
            if (Model.BlenderExecutablePath == v) return;
            Model.BlenderExecutablePath = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasCustomBlenderVersion));
            OnPropertyChanged(nameof(BlenderOverrideLabel));
            OnPropertyChanged(nameof(SettingsSummary));
            _onChanged();
        }
    }

    public bool HasCustomBlenderVersion => !string.IsNullOrWhiteSpace(Model.BlenderExecutablePath);

    public string BlenderOverrideLabel
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Model.BlenderExecutablePath))
                return string.Empty;

            var resolved = _resolveVersionLabel?.Invoke(Model.BlenderExecutablePath);
            if (!string.IsNullOrWhiteSpace(resolved))
                return resolved;

            return BlenderLocator.ParseVersionFromPath(Model.BlenderExecutablePath, "Custom").Label;
        }
    }

    public void RefreshVersionDisplay()
    {
        OnPropertyChanged(nameof(BlenderOverrideLabel));
        OnPropertyChanged(nameof(SettingsSummary));
    }

    public RenderJobStatus Status
    {
        get => _status;
        set
        {
            if (SetProperty(ref _status, value))
            {
                Model.Status = value;
                OnPropertyChanged(nameof(StatusLabel));
                OnPropertyChanged(nameof(StatusDotBrush));
                OnPropertyChanged(nameof(StatusTextBrush));
                OnPropertyChanged(nameof(IsRendering));
                OnPropertyChanged(nameof(ShowProgressBar));
            }
        }
    }

    public string StatusDetail
    {
        get => _statusDetail;
        set
        {
            if (SetProperty(ref _statusDetail, value))
                OnPropertyChanged(nameof(HasStatusDetail));
        }
    }

    public bool HasStatusDetail => !string.IsNullOrWhiteSpace(StatusDetail);

    public double ProgressPercent
    {
        get => _progressPercent;
        set => SetProperty(ref _progressPercent, value);
    }

    public bool IsProgressIndeterminate
    {
        get => _isProgressIndeterminate;
        set => SetProperty(ref _isProgressIndeterminate, value);
    }

    public string ElapsedText
    {
        get => _elapsedText;
        set
        {
            if (SetProperty(ref _elapsedText, value))
                OnPropertyChanged(nameof(HasElapsedText));
        }
    }

    public bool HasElapsedText => !string.IsNullOrWhiteSpace(ElapsedText);

    public string? LastSavedFile
    {
        get => _lastSavedFile;
        set => SetProperty(ref _lastSavedFile, value);
    }

    public bool IsRendering => Status == RenderJobStatus.Rendering;
    public bool ShowProgressBar => Status == RenderJobStatus.Rendering;

    public string StatusLabel => Status switch
    {
        RenderJobStatus.Queued => "Queued",
        RenderJobStatus.Rendering => "Rendering",
        RenderJobStatus.Completed => "Done",
        RenderJobStatus.Failed => "Failed",
        RenderJobStatus.Cancelled => "Cancelled",
        RenderJobStatus.Skipped => "Skipped",
        _ => "Queued"
    };

    public IBrush StatusDotBrush => Status switch
    {
        RenderJobStatus.Queued => new SolidColorBrush(Color.Parse("#5E616A")),
        RenderJobStatus.Rendering => new SolidColorBrush(Color.Parse("#E87D0D")),
        RenderJobStatus.Completed => new SolidColorBrush(Color.Parse("#3FB950")),
        RenderJobStatus.Failed => new SolidColorBrush(Color.Parse("#E5534B")),
        RenderJobStatus.Cancelled => new SolidColorBrush(Color.Parse("#D29922")),
        RenderJobStatus.Skipped => new SolidColorBrush(Color.Parse("#4B4E56")),
        _ => new SolidColorBrush(Color.Parse("#5E616A"))
    };

    public IBrush StatusTextBrush => Status switch
    {
        RenderJobStatus.Queued => new SolidColorBrush(Color.Parse("#8B8E96")),
        RenderJobStatus.Rendering => new SolidColorBrush(Color.Parse("#F5A65B")),
        RenderJobStatus.Completed => new SolidColorBrush(Color.Parse("#57C96B")),
        RenderJobStatus.Failed => new SolidColorBrush(Color.Parse("#F27872")),
        RenderJobStatus.Cancelled => new SolidColorBrush(Color.Parse("#E3B341")),
        RenderJobStatus.Skipped => new SolidColorBrush(Color.Parse("#686B74")),
        _ => new SolidColorBrush(Color.Parse("#8B8E96"))
    };

    public string SettingsSummary
    {
        get
        {
            var parts = new List<string>();
            switch (Mode)
            {
                case RenderMode.Animation:
                    parts.Add("Full (-a)");
                    break;
                case RenderMode.FrameRange:
                    var stepSuffix = Model.FrameStep > 1 ? $" · step {Model.FrameStep}" : "";
                    if (Model.StartFrame.HasValue && Model.EndFrame.HasValue)
                        parts.Add($"Frames {Model.StartFrame.Value}–{Math.Max(Model.StartFrame.Value, Model.EndFrame.Value)}{stepSuffix}");
                    else if (Model.StartFrame.HasValue)
                        parts.Add($"From frame {Model.StartFrame.Value}{stepSuffix}");
                    else if (Model.EndFrame.HasValue)
                        parts.Add($"Up to frame {Model.EndFrame.Value}{stepSuffix}");
                    else
                        parts.Add($"Full{stepSuffix}");
                    break;
                case RenderMode.SingleOrCustomFrames:
                    parts.Add($"Frames {(string.IsNullOrWhiteSpace(Model.FrameSpec) ? "1" : Model.FrameSpec.Trim())}");
                    break;
            }

            if (Model.OverrideOutput)
            {
                if (Model.ResolutionX is > 0 && Model.ResolutionY is > 0)
                {
                    var pctSuffix = Model.ResolutionPercent is > 0 and not 100 ? $" @{Model.ResolutionPercent}%" : "";
                    parts.Add($"{Model.ResolutionX}×{Model.ResolutionY}{pctSuffix}");
                }
                else if (Model.ResolutionPercent is > 0)
                {
                    parts.Add($"Scale {Model.ResolutionPercent}%");
                }

                if (!string.IsNullOrWhiteSpace(Model.OutputFormat))
                    parts.Add(Model.OutputFormat == "MP4_H264" ? "MP4" : Model.OutputFormat);

                if (Model.SamplesOverride is > 0)
                    parts.Add($"{Model.SamplesOverride} spp");

                if (!string.IsNullOrWhiteSpace(Model.OutputPath))
                    parts.Add("Output override");
            }

            if (!string.IsNullOrWhiteSpace(Model.RenderEngine))
                parts.Add(Model.RenderEngine.Replace("BLENDER_", ""));
            if (!string.IsNullOrWhiteSpace(Model.CyclesDevice))
                parts.Add(Model.CyclesDevice);
            if (!string.IsNullOrWhiteSpace(Model.SceneName))
                parts.Add($"Scene: {Model.SceneName}");

            return string.Join("  ·  ", parts);
        }
    }

    public void ResetRuntimeState()
    {
        Status = RenderJobStatus.Queued;
        StatusDetail = string.Empty;
        ProgressPercent = 0;
        IsProgressIndeterminate = false;
        ElapsedText = string.Empty;
        LastSavedFile = null;
    }

    public void CopySettingsFrom(RenderJob source)
    {
        Model.StartFrame = source.StartFrame;
        Model.EndFrame = source.EndFrame;
        _startFrameText = source.StartFrame?.ToString() ?? string.Empty;
        _endFrameText = source.EndFrame?.ToString() ?? string.Empty;
        OnPropertyChanged(nameof(StartFrameText));
        OnPropertyChanged(nameof(EndFrameText));

        Mode = source.Mode;
        FrameStep = source.FrameStep;
        FrameSpec = source.FrameSpec;

        OverrideOutput = source.OverrideOutput;
        OutputPath = source.OutputPath;
        OutputFileNamePattern = source.OutputFileNamePattern;
        CreateSubfolderPerFile = source.CreateSubfolderPerFile;
        OutputFormat = source.OutputFormat;

        Model.ResolutionX = source.ResolutionX;
        Model.ResolutionY = source.ResolutionY;
        Model.ResolutionPercent = source.ResolutionPercent;
        Model.SamplesOverride = source.SamplesOverride;
        _resolutionXText = source.ResolutionX?.ToString() ?? string.Empty;
        _resolutionYText = source.ResolutionY?.ToString() ?? string.Empty;
        _resolutionPercentText = source.ResolutionPercent?.ToString() ?? string.Empty;
        _samplesOverrideText = source.SamplesOverride?.ToString() ?? string.Empty;
        OnPropertyChanged(nameof(ResolutionXText));
        OnPropertyChanged(nameof(ResolutionYText));
        OnPropertyChanged(nameof(ResolutionPercentText));
        OnPropertyChanged(nameof(SamplesOverrideText));

        SkipExistingFrames = source.SkipExistingFrames;
        TransparentBackground = source.TransparentBackground;

        RenderEngine = source.RenderEngine;
        CyclesDevice = source.CyclesDevice;
        SceneName = source.SceneName;
        ExtraArgs = source.ExtraArgs;
        BlenderExecutablePath = source.BlenderExecutablePath;
        OnPropertyChanged(nameof(FrameRangeHint));
        OnPropertyChanged(nameof(ResolvedOutputPreview));
        OnPropertyChanged(nameof(HasResolvedOutputPreview));
        OnPropertyChanged(nameof(SettingsSummary));
    }

    public string FormatCommandPreview(string blenderPath) =>
        BlenderCommandBuilder.FormatWindowsCommandLine(blenderPath, Model);
}
