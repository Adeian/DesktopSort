using DesktopSort.Native;

namespace DesktopSort.Desktop;

/// <summary>What happens when the user double-clicks an icon.</summary>
public enum ActionKind
{
    LaunchProgram,
    OpenFolder,
    OpenWebsite,
    OpenFile,
    SystemLocation,
    Unknown,
}

/// <summary>Result of classifying a desktop item.</summary>
internal sealed class ItemAction
{
    public ActionKind Kind { get; init; }
    /// <summary>The effective target (file path, folder, URL or shell location).</summary>
    public string Target { get; init; } = "";
    /// <summary>Lower-case extension of the effective target, including the dot (e.g. ".pdf").</summary>
    public string Extension { get; init; } = "";
    /// <summary>For files: the application that opens them. For programs: the program name.</summary>
    public string OpensWith { get; init; } = "";

    public string Describe() => Kind switch
    {
        ActionKind.LaunchProgram => $"Launches {OpensWith}",
        ActionKind.OpenFolder => "Opens folder",
        ActionKind.OpenWebsite => "Opens website",
        ActionKind.OpenFile => string.IsNullOrEmpty(OpensWith) ? $"Opens {Extension} file" : $"Opens in {OpensWith}",
        ActionKind.SystemLocation => "Opens system location",
        _ => "Unknown",
    };

    public static string KindLabel(ActionKind kind) => kind switch
    {
        ActionKind.LaunchProgram => "Launch a program",
        ActionKind.OpenFolder => "Open a folder",
        ActionKind.OpenWebsite => "Open a website",
        ActionKind.OpenFile => "Open a file / document",
        ActionKind.SystemLocation => "Open a system location",
        _ => "Unknown / broken",
    };
}

/// <summary>Works out what launching a desktop icon would do: resolves shortcuts and internet
/// shortcuts, then classifies the effective target.</summary>
internal static class IconClassifier
{
    private static readonly HashSet<string> ProgramExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".bat", ".cmd", ".msc", ".scr", ".cpl", ".appref-ms", ".msi", ".pif", ".application",
    };

    private const string AppsFolderClsid = "::{4234D49B-0245-4DF3-B780-3893943456E1}";

    private static readonly Dictionary<string, string?> AssocCache = new(StringComparer.OrdinalIgnoreCase);

    public static ItemAction Classify(DesktopItem item)
    {
        try
        {
            return ClassifyCore(item);
        }
        catch
        {
            return new ItemAction { Kind = ActionKind.Unknown, Target = item.Key };
        }
    }

    private static ItemAction ClassifyCore(DesktopItem item)
    {
        var path = item.FileSystemPath;

        // Pure shell items (Recycle Bin, This PC, Control Panel, Network, ...).
        if (string.IsNullOrEmpty(path))
            return ClassifyShellLocation(item.Key);

        var ext = Path.GetExtension(path).ToLowerInvariant();

        if (Directory.Exists(path))
            return new ItemAction { Kind = ActionKind.OpenFolder, Target = path };

        if (ext == ".lnk")
        {
            var (target, parsing, args) = ShortcutReader.Read(path);
            if (target != null)
                return ClassifyTarget(target, args);
            if (parsing != null)
                return ClassifyShellLocation(parsing);
            return new ItemAction { Kind = ActionKind.Unknown, Target = path, Extension = ext };
        }

        if (ext is ".url" or ".website")
        {
            var url = ReadInternetShortcut(path);
            if (url != null) return ClassifyUrl(url);
            return new ItemAction { Kind = ActionKind.OpenWebsite, Target = path, Extension = ext };
        }

        return ClassifyTarget(path, null);
    }

    private static ItemAction ClassifyTarget(string target, string? args)
    {
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && !uri.IsFile)
            return ClassifyUrl(target);

        if (Directory.Exists(target) || target.EndsWith('\\') || IsDriveRoot(target))
            return new ItemAction { Kind = ActionKind.OpenFolder, Target = target };

        var ext = Path.GetExtension(target).ToLowerInvariant();

        if (ProgramExtensions.Contains(ext))
        {
            // explorer.exe <folder> and browsers pointed at a URL behave like their argument.
            var fileName = Path.GetFileName(target);
            if (fileName.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(args))
            {
                var a = args.Trim().Trim('"');
                if (Directory.Exists(a)) return new ItemAction { Kind = ActionKind.OpenFolder, Target = a };
                if (a.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || a.StartsWith("::{"))
                    return ClassifyShellLocation(a);
            }
            return new ItemAction
            {
                Kind = ActionKind.LaunchProgram,
                Target = target,
                Extension = ext,
                OpensWith = ProgramName(target),
            };
        }

        if (ext is ".url" or ".website")
        {
            var url = File.Exists(target) ? ReadInternetShortcut(target) : null;
            return url != null ? ClassifyUrl(url) : new ItemAction { Kind = ActionKind.OpenWebsite, Target = target, Extension = ext };
        }

        return new ItemAction
        {
            Kind = ActionKind.OpenFile,
            Target = target,
            Extension = ext,
            OpensWith = AssociatedApp(ext) ?? "",
        };
    }

    private static ItemAction ClassifyUrl(string url)
    {
        var scheme = url.Split(':', 2)[0].ToLowerInvariant();
        if (scheme is "http" or "https" or "ftp")
            return new ItemAction { Kind = ActionKind.OpenWebsite, Target = url, OpensWith = AssociatedApp(scheme) ?? "" };
        if (scheme == "file" && Uri.TryCreate(url, UriKind.Absolute, out var u))
            return ClassifyTarget(u.LocalPath, null);
        // Custom protocols (steam://, ms-settings:, mailto:, ...) launch the application registered for them.
        var app = AssociatedApp(scheme);
        if (scheme.StartsWith("ms-settings") || scheme == "shell")
            return new ItemAction { Kind = ActionKind.SystemLocation, Target = url, OpensWith = app ?? "" };
        return new ItemAction { Kind = ActionKind.LaunchProgram, Target = url, OpensWith = app ?? scheme };
    }

    private static ItemAction ClassifyShellLocation(string parsingName)
    {
        // Store / packaged apps live in the AppsFolder; launching them starts a program.
        if (parsingName.StartsWith(AppsFolderClsid, StringComparison.OrdinalIgnoreCase) ||
            parsingName.StartsWith("shell:AppsFolder", StringComparison.OrdinalIgnoreCase))
        {
            var id = parsingName.Contains('\\') ? parsingName[(parsingName.LastIndexOf('\\') + 1)..] : parsingName;
            return new ItemAction { Kind = ActionKind.LaunchProgram, Target = parsingName, OpensWith = id.Split('!')[0].Split('_')[0] };
        }
        if (parsingName.Length > 2 && parsingName[1] == ':' && Directory.Exists(parsingName))
            return new ItemAction { Kind = ActionKind.OpenFolder, Target = parsingName };
        return new ItemAction { Kind = ActionKind.SystemLocation, Target = parsingName };
    }

    private static bool IsDriveRoot(string p) => p.Length is 2 or 3 && p[1] == ':' && char.IsLetter(p[0]);

    private static string ProgramName(string exePath)
    {
        try
        {
            if (File.Exists(exePath))
            {
                var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(exePath);
                if (!string.IsNullOrWhiteSpace(info.FileDescription)) return info.FileDescription.Trim();
                if (!string.IsNullOrWhiteSpace(info.ProductName)) return info.ProductName.Trim();
            }
        }
        catch { }
        return Path.GetFileNameWithoutExtension(exePath);
    }

    private static string? AssociatedApp(string extOrScheme)
    {
        lock (AssocCache)
        {
            if (AssocCache.TryGetValue(extOrScheme, out var cached)) return cached;
            string? name = null;
            try { name = NativeMethods.GetAssociatedAppName(extOrScheme); } catch { }
            AssocCache[extOrScheme] = name;
            return name;
        }
    }

    public static void ClearCache()
    {
        lock (AssocCache) AssocCache.Clear();
    }

    private static string? ReadInternetShortcut(string path)
    {
        try
        {
            foreach (var line in File.ReadLines(path))
            {
                var t = line.Trim();
                if (t.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                    return t[4..].Trim();
            }
        }
        catch { }
        return null;
    }
}
