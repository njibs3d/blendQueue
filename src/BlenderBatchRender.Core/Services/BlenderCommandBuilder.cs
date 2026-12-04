using System.Text;
using BlenderBatchRender.Core.Models;

namespace BlenderBatchRender.Core.Services;

public sealed record BatchScriptOptions(
    bool ContinueOnError = true,
    bool KeepWindowOpen = true,
    PostRenderAction PostRenderAction = PostRenderAction.None);

public static class BlenderCommandBuilder
{
    public static readonly IReadOnlyList<(string Value, string Label)> OutputFormats =
    [
        ("", "Use .blend setting"),
        ("PNG", "PNG"),
        ("MP4_H264", "MP4 Video (H.264)"),
        ("JPEG", "JPEG"),
        ("OPEN_EXR", "OpenEXR"),
        ("OPEN_EXR_MULTILAYER", "OpenEXR MultiLayer"),
        ("FFMPEG", "FFmpeg (use .blend codec)"),
        ("TIFF", "TIFF"),
        ("WEBP", "WebP"),
        ("BMP", "BMP"),
        ("TARGA", "Targa")
    ];

    public static readonly IReadOnlyList<(string Value, string Label)> RenderEngines =
    [
        ("", "Use .blend setting"),
        ("CYCLES", "Cycles"),
        ("BLENDER_EEVEE_NEXT", "EEVEE (Blender 4.2–4.5)"),
        ("BLENDER_EEVEE", "EEVEE (Blender <4.2 / 5.0+)"),
        ("BLENDER_WORKBENCH", "Workbench")
    ];

    public static readonly IReadOnlyList<(string Value, string Label)> CyclesDevices =
    [
        ("", "Use .blend setting"),
        ("OPTIX", "OPTIX (NVIDIA RTX)"),
        ("CUDA", "CUDA (NVIDIA)"),
        ("HIP", "HIP (AMD)"),
        ("ONEAPI", "oneAPI (Intel)"),
        ("METAL", "Metal (Apple)"),
        ("CPU", "CPU"),
        ("OPTIX+CPU", "OPTIX + CPU"),
        ("CUDA+CPU", "CUDA + CPU"),
        ("HIP+CPU", "HIP + CPU")
    ];

    public static readonly IReadOnlyList<(string Key, string Label, int? W, int? H)> ResolutionPresets =
    [
        ("blend", "Use .blend setting", null, null),
        ("1080p", "1920 × 1080 (Full HD)", 1920, 1080),
        ("4k", "3840 × 2160 (4K UHD)", 3840, 2160),
        ("1440p", "2560 × 1440 (2K QHD)", 2560, 1440),
        ("720p", "1280 × 720 (HD)", 1280, 720),
        ("vertical", "1080 × 1920 (9:16 Vertical)", 1080, 1920),
        ("square", "1080 × 1080 (1:1 Square)", 1080, 1080),
        ("custom", "Custom", null, null)
    ];

    /// <summary>
    /// Resolves the final Blender -o output path for a job, expanding {name} and optional per-file subfolder.
    /// Returns null if no output path override is active.
    /// </summary>
    public static string? ResolveOutputPath(RenderJob job)
    {
        if (string.IsNullOrWhiteSpace(job.OutputPath))
            return null;

        var raw = job.OutputPath.Trim();

        // If OverrideOutput is explicitly enabled, combine folder + optional subfolder + filename pattern
        if (job.OverrideOutput)
        {
            var sep = raw.Contains('\\') || (raw.Length >= 2 && raw[1] == ':') ? '\\' : '/';
            var stem = SanitizeFileStem(job.FileStem);
            var trimmedBase = raw.TrimEnd('\\', '/');

            // If user typed an explicit filename pattern inside OutputPath itself (e.g. contains '#' or '{name}'), expand directly
            if (raw.Contains('#') || raw.Contains("{name}", StringComparison.OrdinalIgnoreCase))
            {
                return raw.Replace("{name}", stem, StringComparison.OrdinalIgnoreCase);
            }

            var pattern = (job.OutputFileNamePattern ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(pattern))
            {
                return job.CreateSubfolderPerFile
                    ? $"{trimmedBase}{sep}{stem}{sep}"
                    : raw;
            }

            var expandedPattern = pattern.Replace("{name}", stem, StringComparison.OrdinalIgnoreCase);
            return job.CreateSubfolderPerFile
                ? $"{trimmedBase}{sep}{stem}{sep}{expandedPattern}"
                : $"{trimmedBase}{sep}{expandedPattern}";
        }

        // Legacy / direct OutputPath without OverrideOutput flag
        return raw.Replace("{name}", SanitizeFileStem(job.FileStem), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Builds a single-line, quote-safe Blender --python-expr for output settings that have no native CLI flag
    /// (resolution, resolution %, samples, MP4 H.264 container/codec, skip existing frames, transparent background).
    /// Returns null when no Python overrides are needed.
    /// </summary>
    public static string? BuildPythonOverrideExpression(RenderJob job)
    {
        if (!job.OverrideOutput)
            return null;

        var statements = new List<string>();

        if (job.ResolutionX is > 0)
            statements.Add($"r.resolution_x={job.ResolutionX.Value}");
        if (job.ResolutionY is > 0)
            statements.Add($"r.resolution_y={job.ResolutionY.Value}");
        if (job.ResolutionPercent is > 0)
            statements.Add($"r.resolution_percentage={job.ResolutionPercent.Value}");

        if (string.Equals(job.OutputFormat, "MP4_H264", StringComparison.OrdinalIgnoreCase))
        {
            statements.Add("r.ffmpeg.format='MPEG4'");
            statements.Add("r.ffmpeg.codec='H264'");
            statements.Add("r.ffmpeg.constant_rate_factor='HIGH'");
        }

        if (job.SamplesOverride is > 0)
        {
            var n = job.SamplesOverride.Value;
            statements.Add($"(setattr(s.cycles,'samples',{n}) if hasattr(s,'cycles') else None)");
            statements.Add($"(setattr(s.eevee,'taa_render_samples',{n}) if hasattr(s,'eevee') else None)");
        }

        if (job.SkipExistingFrames)
            statements.Add("r.use_overwrite=False");

        if (job.TransparentBackground)
            statements.Add("r.film_transparent=True");

        if (statements.Count == 0)
            return null;

        return "import bpy; s=bpy.context.scene; r=s.render; " + string.Join("; ", statements);
    }

    /// <summary>
    /// Builds Blender CLI arguments in strict left-to-right evaluation order.
    /// </summary>
    public static IReadOnlyList<string> BuildArguments(RenderJob job)
    {
        ArgumentNullException.ThrowIfNull(job);

        var args = new List<string>
        {
            "-b",
            job.FilePath
        };

        if (!string.IsNullOrWhiteSpace(job.SceneName))
        {
            args.Add("-S");
            args.Add(job.SceneName.Trim());
        }

        if (!string.IsNullOrWhiteSpace(job.RenderEngine))
        {
            args.Add("-E");
            args.Add(job.RenderEngine.Trim());
        }

        if (job.OverrideOutput)
        {
            var effectiveOutputPath = ResolveOutputPath(job);
            if (!string.IsNullOrWhiteSpace(effectiveOutputPath))
            {
                args.Add("-o");
                args.Add(NormalizeOutputPath(effectiveOutputPath));
            }

            if (!string.IsNullOrWhiteSpace(job.OutputFormat))
            {
                var fmt = job.OutputFormat.Trim();
                var blenderFormat = string.Equals(fmt, "MP4_H264", StringComparison.OrdinalIgnoreCase)
                    ? "FFMPEG"
                    : fmt;
                args.Add("-F");
                args.Add(blenderFormat);
            }

            var pyExpr = BuildPythonOverrideExpression(job);
            if (!string.IsNullOrWhiteSpace(pyExpr))
            {
                args.Add("--python-expr");
                args.Add(pyExpr);
            }
        }

        // Extra user arguments BEFORE render trigger (-a / -f) so flags take effect before rendering starts.
        // If the user included "--" in ExtraArgs, split so post-"--" args go at the end.
        var (preTriggerExtra, postDashExtra) = SplitExtraArgs(job.ExtraArgs);
        args.AddRange(preTriggerExtra);

        switch (job.Mode)
        {
            case RenderMode.Animation:
                args.Add("-a");
                break;

            case RenderMode.FrameRange:
            {
                var start = job.StartFrame;
                var end = job.EndFrame;
                var step = Math.Max(1, job.FrameStep);

                if (start.HasValue && end.HasValue && end.Value < start.Value)
                    end = start.Value;

                if (start.HasValue)
                {
                    args.Add("-s");
                    args.Add(start.Value.ToString());
                }
                if (end.HasValue)
                {
                    args.Add("-e");
                    args.Add(end.Value.ToString());
                }
                if (step > 1)
                {
                    args.Add("-j");
                    args.Add(step.ToString());
                }
                args.Add("-a");
                break;
            }

            case RenderMode.SingleOrCustomFrames:
            {
                var spec = string.IsNullOrWhiteSpace(job.FrameSpec) ? "1" : job.FrameSpec.Trim();
                args.Add("-f");
                args.Add(spec);
                break;
            }
        }

        var hasCyclesDevice = !string.IsNullOrWhiteSpace(job.CyclesDevice);
        if (hasCyclesDevice || postDashExtra.Count > 0)
        {
            args.Add("--");
            if (hasCyclesDevice)
            {
                args.Add("--cycles-device");
                args.Add(job.CyclesDevice.Trim());
            }
            args.AddRange(postDashExtra);
        }

        return args;
    }

    private static string SanitizeFileStem(string stem)
    {
        if (string.IsNullOrWhiteSpace(stem))
            return "render";
        return stem.Trim();
    }

    /// <summary>
    /// Returns the job's specific Blender executable if overridden, otherwise the queue default.
    /// </summary>
    public static string ResolveBlenderExecutable(string defaultBlenderExecutablePath, RenderJob job)
    {
        if (!string.IsNullOrWhiteSpace(job.BlenderExecutablePath))
            return job.BlenderExecutablePath.Trim();

        return string.IsNullOrWhiteSpace(defaultBlenderExecutablePath)
            ? "blender"
            : defaultBlenderExecutablePath.Trim();
    }

    /// <summary>
    /// Formats a copy-paste-ready command line for Windows Command Prompt (cmd.exe).
    /// </summary>
    public static string FormatWindowsCommandLine(string defaultBlenderExecutablePath, RenderJob job)
    {
        var exe = ResolveBlenderExecutable(defaultBlenderExecutablePath, job);
        var args = BuildArguments(job);

        var sb = new StringBuilder();
        sb.Append(QuoteWindowsArg(exe, alwaysQuote: exe.Contains(' ') || exe.Contains('\\') || exe.Contains('/')));
        foreach (var arg in args)
        {
            sb.Append(' ');
            sb.Append(QuoteWindowsArg(arg, alwaysQuote: false));
        }

        return sb.ToString();
    }

    /// <summary>
    /// Generates a self-contained Windows .bat script that renders all enabled jobs sequentially in cmd.exe.
    /// </summary>
    public static string GenerateBatchScript(
        string blenderExecutablePath,
        IReadOnlyList<RenderJob> jobs,
        BatchScriptOptions? options = null)
    {
        options ??= new BatchScriptOptions();
        var enabledJobs = jobs.Where(j => j.IsEnabled).ToList();
        var defaultExe = string.IsNullOrWhiteSpace(blenderExecutablePath) ? "blender" : blenderExecutablePath.Trim();

        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("chcp 65001 >nul");
        sb.AppendLine("setlocal DisableDelayedExpansion");
        sb.AppendLine("title blendQueue");
        sb.AppendLine();
        sb.AppendLine("echo ============================================================================");
        sb.AppendLine("echo   blendQueue — Render Queue");
        sb.AppendLine($"echo   Default Blender: {EscapeBatchEcho(defaultExe)}");
        sb.AppendLine($"echo   Jobs:            {enabledJobs.Count}");
        sb.AppendLine("echo   Started:         %DATE% %TIME%");
        sb.AppendLine("echo ============================================================================");
        sb.AppendLine("echo.");
        sb.AppendLine();
        sb.AppendLine("set \"SUCCEEDED=0\"");
        sb.AppendLine("set \"FAILED=0\"");
        sb.AppendLine();

        if (enabledJobs.Count == 0)
        {
            sb.AppendLine("echo No enabled .blend files in queue.");
        }
        else
        {
            for (var i = 0; i < enabledJobs.Count; i++)
            {
                var job = enabledJobs[i];
                var index = i + 1;
                var name = string.IsNullOrWhiteSpace(job.FileName) ? job.FilePath : job.FileName;
                var jobExe = ResolveBlenderExecutable(defaultExe, job);
                var cmd = EscapeForBatchCommand(FormatWindowsCommandLine(defaultExe, job));

                sb.AppendLine($"title [{index}/{enabledJobs.Count}] Rendering {EscapeBatchTitle(name)}");
                sb.AppendLine($"echo [{index}/{enabledJobs.Count}] Rendering: {EscapeBatchEcho(name)}");
                sb.AppendLine($"echo File:    {EscapeBatchEcho(job.FilePath)}");
                if (!string.IsNullOrWhiteSpace(job.BlenderExecutablePath))
                {
                    sb.AppendLine($"echo Blender: {EscapeBatchEcho(jobExe)}");
                }
                sb.AppendLine("echo ----------------------------------------------------------------------------");
                sb.AppendLine(cmd);
                sb.AppendLine("if errorlevel 1 (");
                sb.AppendLine("    set /a FAILED+=1");
                sb.AppendLine($"    echo [FAILED] Job {index}/{enabledJobs.Count}: {EscapeBatchEcho(name)}");
                if (!options.ContinueOnError)
                {
                    sb.AppendLine("    echo Stopping queue because Continue on Error is disabled.");
                    sb.AppendLine("    goto :summary");
                }
                sb.AppendLine(") else (");
                sb.AppendLine("    set /a SUCCEEDED+=1");
                sb.AppendLine($"    echo [DONE] Job {index}/{enabledJobs.Count}: {EscapeBatchEcho(name)}");
                sb.AppendLine(")");
                sb.AppendLine("echo.");
                sb.AppendLine();
            }
        }

        sb.AppendLine(":summary");
        sb.AppendLine("title blendQueue — Finished");
        sb.AppendLine("echo ============================================================================");
        sb.AppendLine("echo   QUEUE FINISHED  ^|  Succeeded: %SUCCEEDED%  ^|  Failed: %FAILED%");
        sb.AppendLine("echo   Ended: %DATE% %TIME%");
        sb.AppendLine("echo ============================================================================");

        switch (options.PostRenderAction)
        {
            case PostRenderAction.Beep:
                sb.AppendLine("powershell -NoProfile -Command \"[console]::beep(880,220); [console]::beep(1174,320)\"");
                break;

            case PostRenderAction.OpenOutputFolder:
                var firstOutputDir = ResolveFirstOutputDirectory(enabledJobs);
                if (!string.IsNullOrWhiteSpace(firstOutputDir))
                {
                    sb.AppendLine($"explorer \"{EscapeForBatchCommand(firstOutputDir)}\"");
                }
                break;

            case PostRenderAction.Sleep:
                sb.AppendLine("echo Putting PC to sleep in 10 seconds... Press Ctrl+C to cancel.");
                sb.AppendLine("timeout /t 10");
                sb.AppendLine("rundll32.exe powrprof.dll,SetSuspendState 0,1,0");
                break;

            case PostRenderAction.Shutdown:
                sb.AppendLine("echo Shutting down PC in 60 seconds... Run 'shutdown /a' to cancel.");
                sb.AppendLine("shutdown /s /t 60 /c \"blendQueue render queue completed.\"");
                break;
        }

        if (options.KeepWindowOpen &&
            options.PostRenderAction is not PostRenderAction.Sleep and not PostRenderAction.Shutdown)
        {
            sb.AppendLine("echo.");
            sb.AppendLine("pause");
        }

        return sb.ToString();
    }

    public static string? ResolveFirstOutputDirectory(IEnumerable<RenderJob> jobs)
    {
        foreach (var job in jobs)
        {
            if (job.OverrideOutput && !string.IsNullOrWhiteSpace(job.OutputPath))
            {
                var raw = job.OutputPath.Trim();
                if (raw.StartsWith("//", StringComparison.Ordinal))
                {
                    if (!string.IsNullOrWhiteSpace(job.DirectoryPath))
                        return job.DirectoryPath;
                }
                else if (Directory.Exists(raw))
                {
                    return raw;
                }
                else
                {
                    var resolved = ResolveOutputPath(job) ?? raw;
                    var dir = Path.GetDirectoryName(resolved);
                    if (!string.IsNullOrWhiteSpace(dir))
                        return dir;
                }
            }
            else if (!string.IsNullOrWhiteSpace(job.DirectoryPath))
            {
                return job.DirectoryPath;
            }
        }

        return null;
    }

    /// <summary>
    /// Normalizes output paths so directory paths don't lose trailing separators or create invalid quote escapes.
    /// </summary>
    public static string NormalizeOutputPath(string rawPath)
    {
        return rawPath.Trim();
    }

    /// <summary>
    /// Quotes an argument safely for Windows CommandLineToArgvW / cmd.exe.
    /// Handles embedded quotes and trailing backslashes (e.g. C:\Out\ -> "C:\Out\\")
    /// so Windows does not interpret \" as an escaped literal quote.
    /// </summary>
    public static string QuoteWindowsArg(string arg, bool alwaysQuote)
    {
        if (string.IsNullOrEmpty(arg))
            return "\"\"";

        var needsQuotes = alwaysQuote ||
                          arg.IndexOfAny([' ', '\t', '"', '&', '|', '<', '>', '(', ')', '^', '%', ';', ',']) >= 0;

        if (!needsQuotes)
            return arg;

        var sb = new StringBuilder();
        sb.Append('"');

        var backslashes = 0;
        foreach (var ch in arg)
        {
            if (ch == '\\')
            {
                backslashes++;
            }
            else if (ch == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
                backslashes = 0;
            }
            else
            {
                if (backslashes > 0)
                {
                    sb.Append('\\', backslashes);
                    backslashes = 0;
                }
                sb.Append(ch);
            }
        }

        if (backslashes > 0)
        {
            sb.Append('\\', backslashes * 2);
        }

        sb.Append('"');
        return sb.ToString();
    }

    /// <summary>
    /// Parses a free-form extra arguments string into tokens (respecting quoted arguments)
    /// and separates anything after a standalone "--".
    /// </summary>
    public static (List<string> PreDash, List<string> PostDash) SplitExtraArgs(string? extraArgs)
    {
        var pre = new List<string>();
        var post = new List<string>();

        if (string.IsNullOrWhiteSpace(extraArgs))
            return (pre, post);

        var tokens = TokenizeArguments(extraArgs);
        var afterDash = false;

        foreach (var token in tokens)
        {
            if (!afterDash && token == "--")
            {
                afterDash = true;
                continue;
            }

            if (afterDash)
                post.Add(token);
            else
                pre.Add(token);
        }

        return (pre, post);
    }

    public static List<string> TokenizeArguments(string input)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(input))
            return tokens;

        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < input.Length; i++)
        {
            var c = input[i];

            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0)
            tokens.Add(current.ToString());

        return tokens;
    }

    private static string EscapeForBatchCommand(string cmd)
    {
        // In .bat files, literal '%' must be doubled to '%%' to avoid env-var expansion.
        return cmd.Replace("%", "%%");
    }

    private static string EscapeBatchEcho(string text)
    {
        // Escape cmd metacharacters for safe unquoted echo lines
        return text
            .Replace("^", "^^")
            .Replace("%", "%%")
            .Replace("&", "^&")
            .Replace("|", "^|")
            .Replace("<", "^<")
            .Replace(">", "^>")
            .Replace("(", "^(")
            .Replace(")", "^)");
    }

    private static string EscapeBatchTitle(string text)
    {
        return EscapeBatchEcho(text);
    }
}
