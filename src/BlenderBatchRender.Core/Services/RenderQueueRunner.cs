using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using BlenderBatchRender.Core.Models;

namespace BlenderBatchRender.Core.Services;

public sealed record ExternalRenderResult(
    string ScriptPath,
    int ExitCode,
    TimeSpan Elapsed);

public sealed class RenderQueueRunner
{
    /// <summary>
    /// Writes a clean, minimal Windows .bat script into %TEMP%\blendQueue (or override folder).
    /// </summary>
    public static string WriteBatchScript(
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

        return scriptPath;
    }

    /// <summary>
    /// Writes the clean .bat script, launches it in Windows Terminal / Command Prompt (cmd.exe),
    /// and awaits until the terminal process exits (so the caller can freeze the UI while rendering).
    /// </summary>
    public async Task<ExternalRenderResult> RunInWindowsTerminalAsync(
        string blenderExecutablePath,
        IReadOnlyList<RenderJob> jobs,
        BatchScriptOptions options,
        string? scriptDirectoryOverride = null)
    {
        var scriptPath = WriteBatchScript(blenderExecutablePath, jobs, options, scriptDirectoryOverride);
        var sw = Stopwatch.StartNew();
        var exitCode = 0;

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{scriptPath}\"\"",
                UseShellExecute = true
            };

            using var process = Process.Start(psi);
            if (process is not null)
            {
                await process.WaitForExitAsync();
                exitCode = process.ExitCode;
            }
        }

        sw.Stop();
        return new ExternalRenderResult(scriptPath, exitCode, sw.Elapsed);
    }

    public static string FormatDuration(TimeSpan ts)
    {
        return ts.TotalHours >= 1
            ? ts.ToString(@"hh\:mm\:ss")
            : ts.ToString(@"mm\:ss");
    }
}
