using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using BlenderBatchRender.Core.Models;

namespace BlenderBatchRender.Core.Services;

public sealed record JobStartedEvent(RenderJob Job, int QueueIndex, int TotalEnabled, string CommandPreview);

public sealed record JobProgressEvent(
    RenderJob Job,
    BlenderProgressUpdate Update,
    double? EstimatedPercent);

public sealed record JobFinishedEvent(
    RenderJob Job,
    RenderJobStatus FinalStatus,
    int ExitCode,
    TimeSpan Elapsed,
    string? LastSavedFile,
    string? ErrorMessage);

public sealed record QueueSummary(
    int Succeeded,
    int Failed,
    int Cancelled,
    int Skipped,
    TimeSpan TotalElapsed,
    string? LastOutputDirectory);

public sealed class RenderQueueRunner
{
    private readonly object _procLock = new();
    private Process? _activeProcess;
    private CancellationTokenSource? _queueCts;
    private CancellationTokenSource? _currentJobCts;
    private volatile bool _pauseAfterCurrent;

    public bool IsRunning => _queueCts is not null && !_queueCts.IsCancellationRequested;
    public bool PauseAfterCurrent => _pauseAfterCurrent;

    public event Action<string, bool>? LogReceived;
    public event Action<JobStartedEvent>? JobStarted;
    public event Action<JobProgressEvent>? JobProgress;
    public event Action<JobFinishedEvent>? JobFinished;

    public void RequestPauseAfterCurrent(bool pause)
    {
        _pauseAfterCurrent = pause;
        Log(pause
            ? "[QUEUE] Will pause after the current render finishes."
            : "[QUEUE] Pause-after-current cleared.", isError: false);
    }

    public void CancelCurrentJob()
    {
        Log("[QUEUE] Skipping/cancelling current render job...", isError: false);
        _currentJobCts?.Cancel();
        KillActiveProcess();
    }

    public void CancelAll()
    {
        Log("[QUEUE] Stopping render queue...", isError: false);
        _queueCts?.Cancel();
        _currentJobCts?.Cancel();
        KillActiveProcess();
    }

    /// <summary>
    /// Runs all enabled jobs sequentially in headless mode, streaming Blender terminal output in real time.
    /// </summary>
    public async Task<QueueSummary> RunIntegratedAsync(
        string blenderExecutablePath,
        IReadOnlyList<RenderJob> jobs,
        bool continueOnError)
    {
        _pauseAfterCurrent = false;
        _queueCts = new CancellationTokenSource();
        var queueToken = _queueCts.Token;

        var enabledJobs = jobs.Where(j => j.IsEnabled).ToList();
        var totalSw = Stopwatch.StartNew();

        var succeeded = 0;
        var failed = 0;
        var cancelled = 0;
        var skipped = jobs.Count - enabledJobs.Count;
        string? lastOutputDir = null;

        Log($"[QUEUE] Starting batch render of {enabledJobs.Count} job(s) using: {blenderExecutablePath}", false);

        try
        {
            for (var i = 0; i < enabledJobs.Count; i++)
            {
                if (queueToken.IsCancellationRequested)
                {
                    cancelled += enabledJobs.Count - i;
                    break;
                }

                var job = enabledJobs[i];
                var jobSw = Stopwatch.StartNew();
                var jobBlenderPath = BlenderCommandBuilder.ResolveBlenderExecutable(blenderExecutablePath, job);
                var cmdPreview = BlenderCommandBuilder.FormatWindowsCommandLine(blenderExecutablePath, job);
                var args = BlenderCommandBuilder.BuildArguments(job);

                job.Status = RenderJobStatus.Rendering;
                JobStarted?.Invoke(new JobStartedEvent(job, i + 1, enabledJobs.Count, cmdPreview));

                Log($"", false);
                Log($"======================================================================", false);
                Log($"[JOB {i + 1}/{enabledJobs.Count}] {job.FileName}", false);
                Log($"[CMD] {cmdPreview}", false);
                Log($"======================================================================", false);

                if (!File.Exists(jobBlenderPath))
                {
                    jobSw.Stop();
                    job.Status = RenderJobStatus.Failed;
                    failed++;
                    var err = $"Blender executable not found: {jobBlenderPath}";
                    Log($"[ERROR] {err}", true);
                    JobFinished?.Invoke(new JobFinishedEvent(job, RenderJobStatus.Failed, -1, jobSw.Elapsed, null, err));

                    if (!continueOnError)
                        break;
                    continue;
                }

                if (!File.Exists(job.FilePath))
                {
                    jobSw.Stop();
                    job.Status = RenderJobStatus.Failed;
                    failed++;
                    var err = $"Blend file not found: {job.FilePath}";
                    Log($"[ERROR] {err}", true);
                    JobFinished?.Invoke(new JobFinishedEvent(job, RenderJobStatus.Failed, -1, jobSw.Elapsed, null, err));

                    if (!continueOnError)
                        break;
                    continue;
                }

                _currentJobCts = CancellationTokenSource.CreateLinkedTokenSource(queueToken);
                var jobToken = _currentJobCts.Token;

                var completedFrames = 0;
                string? lastSavedFile = null;
                string? lastErrorLine = null;
                var exitCode = -1;

                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = jobBlenderPath,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8,
                        WorkingDirectory = Directory.Exists(job.DirectoryPath) ? job.DirectoryPath : Environment.CurrentDirectory
                    };
                    psi.Environment["PYTHONIOENCODING"] = "utf-8";

                    foreach (var arg in args)
                    {
                        psi.ArgumentList.Add(arg);
                    }

                    using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
                    lock (_procLock)
                    {
                        _activeProcess = process;
                    }

                    process.Start();

                    var stdoutTask = PumpStreamAsync(process.StandardOutput, isError: false, line =>
                    {
                        Log(line, false);
                        var parsed = BlenderOutputParser.ParseLine(line);
                        if (parsed is not null)
                        {
                            if (parsed.LastSavedFile is not null)
                            {
                                completedFrames++;
                                lastSavedFile = parsed.LastSavedFile;
                                var dir = Path.GetDirectoryName(lastSavedFile);
                                if (!string.IsNullOrWhiteSpace(dir))
                                    lastOutputDir = dir;
                            }
                            if (parsed.IsError)
                                lastErrorLine = line.Trim();

                            var pct = BlenderOutputParser.EstimateJobProgressPercent(job, parsed, completedFrames);
                            JobProgress?.Invoke(new JobProgressEvent(job, parsed, pct));
                        }
                    });

                    var stderrTask = PumpStreamAsync(process.StandardError, isError: true, line =>
                    {
                        Log(line, true);
                        var parsed = BlenderOutputParser.ParseLine(line);
                        if (parsed?.IsError == true)
                        {
                            lastErrorLine = line.Trim();
                            JobProgress?.Invoke(new JobProgressEvent(job, parsed, null));
                        }
                    });

                    try
                    {
                        await process.WaitForExitAsync(jobToken);
                    }
                    catch (OperationCanceledException)
                    {
                        TryKillProcess(process);
                    }

                    await Task.WhenAll(stdoutTask, stderrTask);
                    exitCode = process.HasExited ? process.ExitCode : -1;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    lastErrorLine = ex.Message;
                    Log($"[ERROR] Failed to start Blender: {ex.Message}", true);
                }
                finally
                {
                    lock (_procLock)
                    {
                        _activeProcess = null;
                    }
                    _currentJobCts?.Dispose();
                    _currentJobCts = null;
                }

                jobSw.Stop();

                RenderJobStatus finalStatus;
                if (queueToken.IsCancellationRequested || exitCode != 0 && jobToken.IsCancellationRequested)
                {
                    finalStatus = RenderJobStatus.Cancelled;
                    cancelled++;
                    Log($"[CANCELLED] {job.FileName} after {FormatDuration(jobSw.Elapsed)}", false);
                }
                else if (exitCode == 0)
                {
                    finalStatus = RenderJobStatus.Completed;
                    succeeded++;
                    Log($"[DONE] {job.FileName} finished in {FormatDuration(jobSw.Elapsed)}", false);
                }
                else
                {
                    finalStatus = RenderJobStatus.Failed;
                    failed++;
                    Log($"[FAILED] {job.FileName} exited with code {exitCode} after {FormatDuration(jobSw.Elapsed)}", true);
                }

                job.Status = finalStatus;
                JobFinished?.Invoke(new JobFinishedEvent(job, finalStatus, exitCode, jobSw.Elapsed, lastSavedFile, lastErrorLine));

                if (queueToken.IsCancellationRequested)
                {
                    cancelled += enabledJobs.Count - i - 1;
                    break;
                }

                if (finalStatus == RenderJobStatus.Failed && !continueOnError)
                {
                    Log("[QUEUE] Halted because 'Continue on Error' is disabled.", true);
                    break;
                }

                if (_pauseAfterCurrent && i < enabledJobs.Count - 1)
                {
                    Log("[QUEUE] Paused after completing current job.", false);
                    break;
                }
            }
        }
        finally
        {
            totalSw.Stop();
            _queueCts?.Dispose();
            _queueCts = null;
            _pauseAfterCurrent = false;
        }

        lastOutputDir ??= BlenderCommandBuilder.ResolveFirstOutputDirectory(enabledJobs);
        Log($"", false);
        Log($"[QUEUE] Finished in {FormatDuration(totalSw.Elapsed)} — Done: {succeeded}, Failed: {failed}, Cancelled: {cancelled}, Skipped: {skipped}", false);

        return new QueueSummary(succeeded, failed, cancelled, skipped, totalSw.Elapsed, lastOutputDir);
    }

    /// <summary>
    /// Generates a Windows .bat script and launches it automatically in a real Windows Command Prompt (cmd.exe) window.
    /// Returns the path to the generated .bat file.
    /// </summary>
    public string LaunchInExternalCmd(
        string blenderExecutablePath,
        IReadOnlyList<RenderJob> jobs,
        BatchScriptOptions options,
        string? scriptDirectoryOverride = null)
    {
        var dir = scriptDirectoryOverride ?? Path.Combine(Path.GetTempPath(), "blendQueue");
        Directory.CreateDirectory(dir);

        var scriptName = $"render_queue_{DateTime.Now:yyyyMMdd_HHmmss}.bat";
        var scriptPath = Path.Combine(dir, scriptName);
        var scriptContent = BlenderCommandBuilder.GenerateBatchScript(blenderExecutablePath, jobs, options);

        // Write UTF-8 WITHOUT BOM (cmd.exe chokes on BOM before @echo off) and CRLF line endings
        var normalizedContent = scriptContent.Replace("\r\n", "\n").Replace("\n", "\r\n");
        File.WriteAllText(scriptPath, normalizedContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        Log($"[CMD] Generated batch script: {scriptPath}", false);

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            // Use /c because the generated .bat script already includes `pause` when KeepWindowOpen is true,
            // so pressing any key cleanly closes the terminal instead of leaving a redundant prompt.
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{scriptPath}\"\"",
                UseShellExecute = true
            };
            Process.Start(psi);
            Log("[CMD] Launched Windows Command Prompt.", false);
        }
        else
        {
            Log("[CMD] External cmd.exe launch is Windows-only; .bat script was generated for inspection.", false);
        }

        return scriptPath;
    }

    private static async Task PumpStreamAsync(StreamReader reader, bool isError, Action<string> onLine)
    {
        try
        {
            while (true)
            {
                var line = await reader.ReadLineAsync();
                if (line is null)
                    break;
                onLine(line);
            }
        }
        catch
        {
            // Stream closed on process termination
        }
    }

    private void KillActiveProcess()
    {
        Process? proc;
        lock (_procLock)
        {
            proc = _activeProcess;
        }
        if (proc is not null)
        {
            TryKillProcess(proc);
        }
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Process may have already exited
        }
    }

    private void Log(string message, bool isError) => LogReceived?.Invoke(message, isError);

    public static string FormatDuration(TimeSpan ts)
    {
        return ts.TotalHours >= 1
            ? ts.ToString(@"hh\:mm\:ss")
            : ts.ToString(@"mm\:ss");
    }
}
