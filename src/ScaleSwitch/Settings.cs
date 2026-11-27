using System.Text.Json;

namespace ScaleSwitch;

internal sealed class Settings
{
    public string? QuickMonitor { get; set; }
    public int? QuickPercent { get; set; }
    public string Language { get; set; } = "ar";
    public Dictionary<string, int> Previous { get; set; } = new();

    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScaleSwitch");
    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch
        {
            // unreadable settings fall back to defaults
        }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // preferences are best-effort; the app keeps working in memory
        }
    }
}