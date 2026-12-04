using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace BlenderBatchRender.Core.Services;

public sealed record BlenderInstallation(
    string ExecutablePath,
    string VersionLabel,
    string Source,
    Version? ParsedVersion,
    bool IsCustom = false)
{
    public string DisplayName => string.IsNullOrWhiteSpace(VersionLabel)
        ? ExecutablePath
        : VersionLabel;

    public string ShortLocation
    {
        get
        {
            if (string.IsNullOrWhiteSpace(ExecutablePath))
                return string.Empty;
            var dir = Path.GetDirectoryName(ExecutablePath);
            return string.IsNullOrWhiteSpace(dir) ? ExecutablePath : dir;
        }
    }

    public string TooltipText => string.IsNullOrWhiteSpace(ExecutablePath)
        ? VersionLabel
        : $"{VersionLabel}\n{ExecutablePath}";
}

public static partial class BlenderLocator
{
    [GeneratedRegex(@"Blender\s*(\d+(?:\.\d+){1,3})", RegexOptions.IgnoreCase)]
    private static partial Regex FolderVersionRegex();

    [GeneratedRegex(@"(\d+\.\d+(?:\.\d+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex NumericVersionRegex();

    /// <summary>
    /// Discovers Blender installations on the current machine and merges any user-added custom paths.
    /// </summary>
    public static IReadOnlyList<BlenderInstallation> DiscoverInstallations(IEnumerable<string>? customPaths = null)
    {
        var candidates = new List<(string Path, string Source, bool IsCustom)>();

        // Include manually saved custom Blender executables first so IsCustom flag is preserved
        if (customPaths is not null)
        {
            foreach (var custom in customPaths)
            {
                if (!string.IsNullOrWhiteSpace(custom) && File.Exists(custom))
                    candidates.Add((custom.Trim(), "Custom", true));
            }
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            ScanBlenderFoundationDir(Path.Combine(programFiles, "Blender Foundation"), "Program Files", candidates);
            ScanBlenderFoundationDir(Path.Combine(programFilesX86, "Blender Foundation"), "Program Files (x86)", candidates);
            ScanBlenderFoundationDir(Path.Combine(localAppData, "Programs", "Blender Foundation"), "LocalAppData", candidates);
            ScanBlenderFoundationDir(@"C:\Blender", "C:\\Blender", candidates);
            ScanBlenderFoundationDir(Path.Combine(localAppData, "Blender Launcher", "stable"), "Blender Launcher", candidates);
            ScanBlenderFoundationDir(Path.Combine(localAppData, "Blender Launcher", "daily"), "Blender Launcher", candidates);

            string[] steamPaths =
            [
                Path.Combine(programFilesX86, "Steam", "steamapps", "common", "Blender", "blender.exe"),
                Path.Combine(programFiles, "Steam", "steamapps", "common", "Blender", "blender.exe"),
                @"D:\SteamLibrary\steamapps\common\Blender\blender.exe",
                @"E:\SteamLibrary\steamapps\common\Blender\blender.exe"
            ];
            foreach (var steamExe in steamPaths)
            {
                if (File.Exists(steamExe))
                    candidates.Add((steamExe, "Steam", false));
            }

            var wingetLink = Path.Combine(localAppData, "Microsoft", "WinGet", "Links", "blender.exe");
            if (File.Exists(wingetLink))
                candidates.Add((wingetLink, "WinGet", false));
        }

        foreach (var pathExe in FindInPath())
        {
            candidates.Add((pathExe, "PATH", false));
        }

        return NormalizeAndSort(candidates, probeBinaryVersion: true);
    }

    /// <summary>
    /// Inspects a single manually browsed Blender executable and resolves its real version label.
    /// </summary>
    public static BlenderInstallation InspectExecutable(string executablePath, bool isCustom = true, bool probeBinaryVersion = true)
    {
        var normalized = executablePath.Trim();
        var source = isCustom ? "Custom" : "Detected";
        var (label, parsed) = ResolveVersion(normalized, source, probeBinaryVersion);
        return new BlenderInstallation(normalized, label, source, parsed, IsCustom: isCustom);
    }

    /// <summary>
    /// Pure helper for testing discovery sorting and version extraction on arbitrary paths.
    /// </summary>
    public static IReadOnlyList<BlenderInstallation> NormalizeAndSort(
        IEnumerable<(string Path, string Source)> candidates)
    {
        return NormalizeAndSort(candidates.Select(c => (c.Path, c.Source, false)), probeBinaryVersion: false);
    }

    public static IReadOnlyList<BlenderInstallation> NormalizeAndSort(
        IEnumerable<(string Path, string Source, bool IsCustom)> candidates,
        bool probeBinaryVersion = false)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<BlenderInstallation>();

        foreach (var (rawPath, source, isCustom) in candidates)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                continue;

            var normalized = rawPath.Trim();
            if (!seen.Add(normalized))
                continue;

            var (label, parsed) = ResolveVersion(normalized, source, probeBinaryVersion);
            results.Add(new BlenderInstallation(normalized, label, source, parsed, isCustom));
        }

        // Disambiguate duplicate version labels (e.g. two copies of Blender 4.2 in different drives/folders)
        var labelCounts = results
            .GroupBy(r => r.VersionLabel, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < results.Count; i++)
        {
            var item = results[i];
            if (labelCounts.TryGetValue(item.VersionLabel, out var count) && count > 1)
            {
                var parent = GetShortParentLabel(item.ExecutablePath);
                if (!string.IsNullOrWhiteSpace(parent))
                {
                    results[i] = item with { VersionLabel = $"{item.VersionLabel} ({parent})" };
                }
            }
        }

        return results
            .OrderByDescending(i => i.ParsedVersion ?? new Version(0, 0))
            .ThenBy(i => i.IsCustom ? 1 : 0)
            .ThenBy(i => i.Source, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.ExecutablePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static (string Label, Version? ParsedVersion) ParseVersionFromPath(string executablePath, string source)
    {
        var match = FolderVersionRegex().Match(executablePath);
        if (match.Success)
        {
            var rawVer = match.Groups[1].Value;
            if (Version.TryParse(rawVer, out var parsed))
                return ($"Blender {FormatCleanVersion(parsed)}", parsed);
            return ($"Blender {rawVer}", null);
        }

        var parent = GetShortParentLabel(executablePath);
        if (!string.IsNullOrWhiteSpace(parent))
            return ($"Blender ({parent})", null);

        return ($"Blender ({source})", null);
    }

    private static (string Label, Version? ParsedVersion) ResolveVersion(string executablePath, string source, bool probeBinaryVersion)
    {
        // 1. On Windows, read the embedded PE FileVersionInfo directly from blender.exe (instant, works for N:\APP\Blender\blender.exe!)
        if (probeBinaryVersion && File.Exists(executablePath))
        {
            var peVer = TryReadPeVersion(executablePath);
            if (peVer is not null)
                return ($"Blender {FormatCleanVersion(peVer)}", peVer);
        }

        // 2. Check folder path pattern (e.g. "Blender 4.5")
        var folderMatch = FolderVersionRegex().Match(executablePath);
        if (folderMatch.Success)
        {
            var rawVer = folderMatch.Groups[1].Value;
            if (Version.TryParse(rawVer, out var parsed))
                return ($"Blender {FormatCleanVersion(parsed)}", parsed);
            return ($"Blender {rawVer}", null);
        }

        // 3. Fallback: ask `blender --version` quickly (handles portable/non-PE builds without version in path)
        if (probeBinaryVersion && File.Exists(executablePath))
        {
            var cliVer = TryProbeCliVersion(executablePath);
            if (cliVer is not null)
                return ($"Blender {FormatCleanVersion(cliVer)}", cliVer);
        }

        // 4. Last fallback: show parent folder name so it's still clearly identifiable
        var parent = GetShortParentLabel(executablePath);
        if (!string.IsNullOrWhiteSpace(parent))
            return ($"Blender ({parent})", null);

        return ($"Blender ({source})", null);
    }

    private static Version? TryReadPeVersion(string executablePath)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return null;

        try
        {
            var info = FileVersionInfo.GetVersionInfo(executablePath);
            // Check ProductVersion / FileVersion strings first, then numeric parts
            foreach (var raw in new[] { info.ProductVersion, info.FileVersion })
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var m = NumericVersionRegex().Match(raw);
                if (m.Success && Version.TryParse(m.Groups[1].Value, out var parsed) && parsed.Major > 0)
                    return parsed;
            }

            if (info.FileMajorPart > 0)
            {
                return info.FileBuildPart > 0
                    ? new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart)
                    : new Version(info.FileMajorPart, info.FileMinorPart);
            }
        }
        catch
        {
            // Ignore unreadable version resources
        }

        return null;
    }

    private static Version? TryProbeCliVersion(string executablePath)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = "--version",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc is null) return null;

            var firstLine = proc.StandardOutput.ReadLine();
            if (!proc.WaitForExit(1500))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
            }

            if (!string.IsNullOrWhiteSpace(firstLine))
            {
                var m = FolderVersionRegex().Match(firstLine);
                if (m.Success && Version.TryParse(m.Groups[1].Value, out var parsed))
                    return parsed;
            }
        }
        catch
        {
            // Ignore probe failures
        }

        return null;
    }

    private static string FormatCleanVersion(Version v)
    {
        if (v.Build > 0)
            return $"{v.Major}.{v.Minor}.{v.Build}";
        return $"{v.Major}.{v.Minor}";
    }

    private static string GetShortParentLabel(string executablePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(executablePath))
                return string.Empty;

            var parts = executablePath.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                return string.Empty;

            var parentFolder = parts[^2];
            var first = parts[0];
            if (first.Length == 2 && first[1] == ':')
            {
                return string.Equals(parentFolder, first, StringComparison.OrdinalIgnoreCase)
                    ? first
                    : $"{first}\\{parentFolder}";
            }

            return parentFolder;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Extracts valid .blend files from a mix of file paths and directory paths.
    /// Ignores .blend1 / .blend2 backup files.
    /// </summary>
    public static IReadOnlyList<string> ExtractBlendFiles(IEnumerable<string> inputPaths)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawPath in inputPaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                continue;

            if (File.Exists(rawPath))
            {
                if (IsBlendFile(rawPath) && seen.Add(rawPath))
                    result.Add(rawPath);
            }
            else if (Directory.Exists(rawPath))
            {
                try
                {
                    var enumOptions = new EnumerationOptions
                    {
                        RecurseSubdirectories = true,
                        MatchCasing = MatchCasing.CaseInsensitive,
                        IgnoreInaccessible = true
                    };
                    var files = Directory.EnumerateFiles(rawPath, "*.blend", enumOptions)
                        .Where(IsBlendFile)
                        .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);

                    foreach (var file in files)
                    {
                        if (seen.Add(file))
                            result.Add(file);
                    }
                }
                catch
                {
                    // Skip unreadable directories gracefully
                }
            }
        }

        return result;
    }

    public static bool IsBlendFile(string path)
    {
        return string.Equals(Path.GetExtension(path), ".blend", StringComparison.OrdinalIgnoreCase);
    }

    private static void ScanBlenderFoundationDir(string baseDir, string source, List<(string Path, string Source, bool IsCustom)> candidates)
    {
        if (string.IsNullOrWhiteSpace(baseDir) || !Directory.Exists(baseDir))
            return;

        try
        {
            var directExe = Path.Combine(baseDir, "blender.exe");
            if (File.Exists(directExe))
                candidates.Add((directExe, source, false));

            foreach (var subDir in Directory.EnumerateDirectories(baseDir))
            {
                var exe = Path.Combine(subDir, "blender.exe");
                if (File.Exists(exe))
                    candidates.Add((exe, source, false));
            }
        }
        catch
        {
            // Ignore access errors
        }
    }

    private static IEnumerable<string> FindInPath()
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
            yield break;

        var exeName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "blender.exe" : "blender";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string candidate;
            try
            {
                candidate = Path.Combine(dir, exeName);
            }
            catch
            {
                continue;
            }

            if (File.Exists(candidate))
                yield return candidate;
        }
    }
}
