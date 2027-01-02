using System.Text.Json;

namespace Skimmer;

sealed class AppSettings
{
    // Background indexing
    public List<string> IndexFolders { get; set; } = new();
    // Keep the original schedule separate so older installations never
    // interpret a saved one-time folder as a recurring job.
    public List<string> OneTimeFolders { get; set; } = new();
    public bool BackgroundIndexing { get; set; } = true;
    public bool IndexSubfolders { get; set; } = true;
    public int RescanMinutes { get; set; } = 30;

    // Cache lifetime
    public int CacheMaxAgeDays { get; set; } = 30;
    public int CacheMaxSizeMB { get; set; } = 4096;

    // View
    public int TileSize { get; set; } = 160;
    public bool ShowNames { get; set; } = true;
    public int SortMode { get; set; } = 0;          // 0 name, 1 date, 2 size
    public bool SortDescending { get; set; } = false;
    public bool ShowOverlay { get; set; } = true;   // info bar in full-screen viewer
    public bool AppendNewPhotos { get; set; }
    public bool ShowNewPhotoCount { get; set; }
    public bool RememberPosition { get; set; } = true;
    public bool FolderView { get; set; }
    public string Archive1 { get; set; } = "";
    public string Archive2 { get; set; } = "";
    public string Language { get; set; } = "auto";  // auto | ru | en
    /// <summary>Theme of Skimmer 0.4 - 0.5 (dark | light | system). Only read once to fill theme-settings.json.</summary>
    public string Theme { get; set; } = "";

    // Updates
    public bool AutoUpdateCheck { get; set; } = true;
    /// <summary>Skimmer 0.2 - 0.5; moved to update-state.json.</summary>
    public string SkippedVersion { get; set; } = "";

    // Window state
    public string LastFolder { get; set; } = "";
    public int WindowX { get; set; } = int.MinValue;
    public int WindowY { get; set; } = int.MinValue;
    public int WindowW { get; set; } = 1280;
    public int WindowH { get; set; } = 820;
    public bool Maximized { get; set; } = false;
    public int TreeWidth { get; set; } = 270;

    static AppSettings current;
    public static AppSettings Current => current ??= Load();

    static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile));
                if (s != null)
                {
                    s.IndexFolders ??= new List<string>();
                    s.OneTimeFolders ??= new List<string>();
                    s.IndexFolders.RemoveAll(string.IsNullOrWhiteSpace);
                    s.OneTimeFolders.RemoveAll(string.IsNullOrWhiteSpace);
                    return s;
                }
            }
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            AtomicFile.WriteAllText(AppPaths.SettingsFile,
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }),
                new System.Text.UTF8Encoding(false));
        }
        catch { }
    }
}
