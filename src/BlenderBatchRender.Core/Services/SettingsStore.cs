using System.Text.Json;
using BlenderBatchRender.Core.Models;

namespace BlenderBatchRender.Core.Services;

public static class SettingsStore
{
    public static string GetSettingsDirectory()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appData))
            appData = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        return Path.Combine(appData, "blendQueue");
    }

    public static string GetSettingsFilePath() => Path.Combine(GetSettingsDirectory(), "settings.json");

    public static string GetBridgeFilePath() => Path.Combine(GetSettingsDirectory(), "bridge.json");

    public static AppSettings LoadSettings(string? pathOverride = null)
    {
        var filePath = pathOverride ?? GetSettingsFilePath();
        if (!File.Exists(filePath))
            return new AppSettings();

        try
        {
            var json = File.ReadAllText(filePath);
            return JsonSerializer.Deserialize(json, AppJsonContext.Default.AppSettings) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void SaveSettings(AppSettings settings, string? pathOverride = null)
    {
        var filePath = pathOverride ?? GetSettingsFilePath();
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(settings, AppJsonContext.Default.AppSettings);
        File.WriteAllText(filePath, json);
    }

    public static void SaveQueue(string filePath, QueueDocument document)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        document.SavedAtUtc = DateTime.UtcNow;
        var json = JsonSerializer.Serialize(document, AppJsonContext.Default.QueueDocument);
        File.WriteAllText(filePath, json);
    }

    public static QueueDocument LoadQueue(string filePath)
    {
        var json = File.ReadAllText(filePath);
        var doc = JsonSerializer.Deserialize(json, AppJsonContext.Default.QueueDocument) ?? new QueueDocument();
        foreach (var job in doc.Jobs)
        {
            if (!job.OverrideOutput &&
                (!string.IsNullOrWhiteSpace(job.OutputPath) || !string.IsNullOrWhiteSpace(job.OutputFormat)))
            {
                job.OverrideOutput = true;
            }
        }
        return doc;
    }

    public static BridgeInfo? LoadBridgeInfo(string? pathOverride = null)
    {
        var filePath = pathOverride ?? GetBridgeFilePath();
        if (!File.Exists(filePath))
            return null;

        try
        {
            var json = File.ReadAllText(filePath);
            return JsonSerializer.Deserialize(json, AppJsonContext.Default.BridgeInfo);
        }
        catch
        {
            return null;
        }
    }

    public static void SaveBridgeInfo(BridgeInfo info, string? pathOverride = null)
    {
        var filePath = pathOverride ?? GetBridgeFilePath();
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        info.UpdatedAtUtc = DateTime.UtcNow;
        var json = JsonSerializer.Serialize(info, AppJsonContext.Default.BridgeInfo);
        var tempPath = $"{filePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, filePath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            File.WriteAllText(filePath, json);
        }
    }
}
