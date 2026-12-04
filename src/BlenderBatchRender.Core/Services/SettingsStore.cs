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
}
