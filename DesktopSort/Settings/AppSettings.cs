using System.Text.Json;
using System.Text.Json.Serialization;
using DesktopSort.Desktop;

namespace DesktopSort.Settings;

public enum IconSortOrder
{
    Name,
    Extension,
    OpensWith,
    None,
}

/// <summary>An area on the desktop and the rule deciding which icons belong in it.</summary>
public sealed class AreaConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "New Area";
    public bool Enabled { get; set; } = true;

    /// <summary>Icons whose launch action is one of these kinds match this area.</summary>
    public List<ActionKind> Kinds { get; set; } = new();

    /// <summary>Optional extension filter (e.g. ".pdf"). Applies to the effective target. Empty = any.</summary>
    public List<string> Extensions { get; set; } = new();

    /// <summary>Optional filter on the program that opens the item (substring, case-insensitive). Empty = any.</summary>
    public List<string> OpensWith { get; set; } = new();

    /// <summary>Receives every icon that no other area claims.</summary>
    public bool CatchAll { get; set; }

    /// <summary>ARGB colour of the header.</summary>
    public int Color { get; set; } = unchecked((int)0xFF3A6EA5);

    // Bounds in physical screen pixels.
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; } = 320;
    public int Height { get; set; } = 240;

    [JsonIgnore]
    public Rectangle Bounds
    {
        get => new(X, Y, Width, Height);
        set { X = value.X; Y = value.Y; Width = value.Width; Height = value.Height; }
    }

    public AreaConfig Clone()
    {
        var c = (AreaConfig)MemberwiseClone();
        c.Kinds = new List<ActionKind>(Kinds);
        c.Extensions = new List<string>(Extensions);
        c.OpensWith = new List<string>(OpensWith);
        return c;
    }
}

public sealed class AppSettings
{
    public List<AreaConfig> Areas { get; set; } = new();

    /// <summary>Manual assignments: desktop item key → area id. Overrides the rules.</summary>
    public Dictionary<string, string> Overrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool StartWithWindows { get; set; }
    public bool KeepOrganized { get; set; } = true;
    public int EnforceIntervalSeconds { get; set; } = 3;
    public bool RememberManualMoves { get; set; } = true;
    public bool DisableAutoArrange { get; set; } = true;
    public bool AutoSizeAreas { get; set; } = true;
    public IconSortOrder SortOrder { get; set; } = IconSortOrder.Name;
    public bool LockAreas { get; set; }
    public bool ShowAreas { get; set; } = true;
    public bool ShowItemCount { get; set; } = true;
    public bool SnapAreas { get; set; } = true;
    public int SnapDistance { get; set; } = 12;

    /// <summary>Header height at 100% scaling (DIPs).</summary>
    public int HeaderHeight { get; set; } = 28;
    public float HeaderFontSize { get; set; } = 10f;
    public string FontFamily { get; set; } = "Segoe UI";
    public int HeaderOpacity { get; set; } = 220;   // 0-255
    public int BodyOpacity { get; set; } = 40;      // 0-255 (tint over the area body)
    public int BorderOpacity { get; set; } = 150;   // 0-255
    public int BodyColor { get; set; } = unchecked((int)0xFF101418);
    /// <summary>Inner padding around icons (DIPs).</summary>
    public int Padding { get; set; } = 6;

    public bool FirstRunDone { get; set; }

    public AppSettings Clone()
    {
        var json = JsonSerializer.Serialize(this, SettingsStore.JsonOptions);
        return JsonSerializer.Deserialize<AppSettings>(json, SettingsStore.JsonOptions)!;
    }

    public static AppSettings CreateDefault()
    {
        var s = new AppSettings();
        s.Areas.AddRange(DefaultAreas());
        return s;
    }

    public static IEnumerable<AreaConfig> DefaultAreas()
    {
        yield return new AreaConfig { Title = "Programs", Kinds = { ActionKind.LaunchProgram }, Color = unchecked((int)0xFF2E7D32) };
        yield return new AreaConfig { Title = "Folders", Kinds = { ActionKind.OpenFolder }, Color = unchecked((int)0xFFC08A00) };
        yield return new AreaConfig { Title = "Web Links", Kinds = { ActionKind.OpenWebsite }, Color = unchecked((int)0xFF1565C0) };
        yield return new AreaConfig
        {
            Title = "Media",
            Kinds = { ActionKind.OpenFile },
            Extensions =
            {
                ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".tif", ".tiff", ".svg", ".ico", ".raw",
                ".mp3", ".wav", ".flac", ".m4a", ".aac", ".ogg", ".wma",
                ".mp4", ".mkv", ".mov", ".avi", ".wmv", ".webm", ".m4v",
            },
            Color = unchecked((int)0xFF8E24AA),
        };
        yield return new AreaConfig
        {
            Title = "Archives & Installers",
            Kinds = { ActionKind.OpenFile },
            Extensions = { ".zip", ".7z", ".rar", ".tar", ".gz", ".iso", ".cab", ".msix", ".appx", ".msixbundle" },
            Color = unchecked((int)0xFF6D4C41),
        };
        yield return new AreaConfig { Title = "Documents", Kinds = { ActionKind.OpenFile }, Color = unchecked((int)0xFFC62828) };
        yield return new AreaConfig { Title = "System", Kinds = { ActionKind.SystemLocation }, Color = unchecked((int)0xFF546E7A) };
        yield return new AreaConfig { Title = "Other", Kinds = { ActionKind.Unknown }, CatchAll = true, Color = unchecked((int)0xFF455A64) };
    }
}

internal static class SettingsStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Where settings, the layout backup and the log live: %APPDATA%\DesktopSort, or — in portable
    /// mode, when a "DesktopSort.portable" file sits next to the executable — a "DesktopSort-data"
    /// folder beside it.
    /// </summary>
    public static string Folder { get; } = ResolveFolder();

    public static bool IsPortable { get; private set; }

    private static string ResolveFolder()
    {
        try
        {
            var exeDir = Path.GetDirectoryName(Environment.ProcessPath);
            if (exeDir != null && File.Exists(Path.Combine(exeDir, "DesktopSort.portable")))
            {
                IsPortable = true;
                return Path.Combine(exeDir, "DesktopSort-data");
            }
        }
        catch { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopSort");
    }

    public static string SettingsPath => Path.Combine(Folder, "settings.json");
    public static string BackupPath => Path.Combine(Folder, "original-layout.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), JsonOptions);
                if (s != null)
                {
                    s.Overrides = new Dictionary<string, string>(s.Overrides ?? new(), StringComparer.OrdinalIgnoreCase);
                    return s;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("Failed to load settings: " + ex.Message);
            try { File.Copy(SettingsPath, SettingsPath + ".bad", true); } catch { }
        }
        return AppSettings.CreateDefault();
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Folder);
        var tmp = SettingsPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(tmp, SettingsPath, true);
    }
}

/// <summary>Snapshot of the desktop before DesktopSort first touched it, so it can be restored.</summary>
internal sealed class LayoutBackup
{
    public DateTime Taken { get; set; }
    public uint FolderFlags { get; set; }
    public Dictionary<string, int[]> Positions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static LayoutBackup? Load()
    {
        try
        {
            if (File.Exists(SettingsStore.BackupPath))
                return JsonSerializer.Deserialize<LayoutBackup>(File.ReadAllText(SettingsStore.BackupPath), SettingsStore.JsonOptions);
        }
        catch { }
        return null;
    }

    public void Save()
    {
        Directory.CreateDirectory(SettingsStore.Folder);
        File.WriteAllText(SettingsStore.BackupPath, JsonSerializer.Serialize(this, SettingsStore.JsonOptions));
    }
}

internal static class Log
{
    private static readonly object Gate = new();
    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(SettingsStore.Folder);
                var path = Path.Combine(SettingsStore.Folder, "log.txt");
                if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Delete(path);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
        }
        catch { }
    }
}
