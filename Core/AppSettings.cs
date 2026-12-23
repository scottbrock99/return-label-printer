using System.Text.Json;

namespace ReturnLabelPrinter.Core;

/// <summary>User preferences, saved as JSON in %LocalAppData%\ReturnLabelPrinter\settings.json.</summary>
public sealed class AppSettings
{
    public string? Printer { get; set; }
    /// <summary>Chosen paper size name per printer.</summary>
    public Dictionary<string, string> PaperByPrinter { get; set; } = new();
    public bool BlackAndWhite { get; set; } = true;
    public int Darkness { get; set; }
    public bool SharpenBarcodes { get; set; } = true;
    public bool LockRatio { get; set; } = true;
    public bool AutoDetect { get; set; } = true;
    /// <summary>System, Light or Dark.</summary>
    public string Theme { get; set; } = "System";
    /// <summary>Ask GitHub for a newer version each time the app starts.</summary>
    public bool CheckForUpdates { get; set; } = true;
    public List<string> RecentFiles { get; set; } = new();
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public bool Maximized { get; set; }

    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReturnLabelPrinter");
    static string FilePath => Path.Combine(Dir, "settings.json");
    static readonly JsonSerializerOptions json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { /* a damaged settings file just means defaults */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch { /* not worth interrupting the user over */ }
    }

    public void AddRecent(string path)
    {
        RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, path);
        if (RecentFiles.Count > 8) RecentFiles.RemoveRange(8, RecentFiles.Count - 8);
    }
}
