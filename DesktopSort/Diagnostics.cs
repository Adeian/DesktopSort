using System.Text;
using DesktopSort.Desktop;
using DesktopSort.Native;
using DesktopSort.Settings;

namespace DesktopSort;

/// <summary>Read-only report of the desktop as DesktopSort sees it (used by the --dump switch).</summary>
internal static class Diagnostics
{
    /// <summary>Moves one icon (by display name) to a screen position, like a user drag. Used for testing.</summary>
    public static void Move(string displayName, int x, int y)
    {
        using var view = new DesktopView();
        view.Connect();
        var item = view.GetItems().FirstOrDefault(i => i.DisplayName.Equals(displayName, StringComparison.OrdinalIgnoreCase));
        if (item != null)
            view.SetPositions(new Dictionary<string, Point> { [item.Key] = new Point(x, y) });
    }

    /// <summary>Restores icon positions and desktop view flags from the first-run backup.</summary>
    public static bool RestoreBackup()
    {
        var backup = LayoutBackup.Load();
        if (backup == null) return false;
        using var view = new DesktopView();
        view.Connect();
        const uint mask = ShellGuids.FWF_AUTOARRANGE | ShellGuids.FWF_SNAPTOGRID;
        view.SetPositions(backup.Positions.ToDictionary(kv => kv.Key, kv => new Point(kv.Value[0], kv.Value[1]), StringComparer.OrdinalIgnoreCase));
        view.SetFolderFlags(mask, backup.FolderFlags & mask);
        return true;
    }

    public static string Dump(AppSettings settings)
    {
        var sb = new StringBuilder();
        using var view = new DesktopView();
        view.Connect();
        sb.AppendLine($"Folder flags: 0x{view.GetFolderFlags():X8}");
        sb.AppendLine($"Spacing: {view.GetSpacing()}");
        foreach (var s in Screen.AllScreens)
            sb.AppendLine($"Screen {s.DeviceName}: {s.Bounds} work {s.WorkingArea} scale {NativeMethods.ScaleForRect(s.Bounds)}");
        var enabled = settings.Areas.Where(a => a.Enabled).ToList();
        foreach (var item in view.GetItems().OrderBy(i => i.DisplayName))
        {
            var action = IconClassifier.Classify(item);
            var area = Organizer.MatchArea(action, enabled);
            sb.AppendLine($"{item.DisplayName,-40} @{item.ScreenPosition,-14} {action.Kind,-15} {area?.Title,-22} {action.Describe()} | {action.Target}");
        }
        return sb.ToString();
    }
}
