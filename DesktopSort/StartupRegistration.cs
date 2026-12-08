using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using DesktopSort.Native;
using Microsoft.Win32;

namespace DesktopSort;

/// <summary>
/// "Start with Windows": a DesktopSort shortcut in the user's Startup folder. (A shortcut rather than a
/// Run registry value so the installer can remove it reliably on uninstall.)
/// </summary>
internal static class StartupRegistration
{
    private const string LegacyRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string LegacyValueName = "DesktopSort";

    public static string ShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "DesktopSort.lnk");

    public static bool IsEnabled() => File.Exists(ShortcutPath) || LegacyRunValue() != null;

    public static void Set(bool enabled)
    {
        try
        {
            RemoveLegacyRunValue();
            if (enabled)
                CreateShortcut(ShortcutPath, Environment.ProcessPath!);
            else if (File.Exists(ShortcutPath))
                File.Delete(ShortcutPath);
        }
        catch (Exception ex)
        {
            Settings.Log.Write("Startup registration failed: " + ex.Message);
        }
    }

    /// <summary>Earlier builds used the Run key; move such an entry to the Startup folder.</summary>
    public static void MigrateLegacyEntry()
    {
        if (LegacyRunValue() is { } value &&
            value.Trim().Trim('"').Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            Set(true);
    }

    private static string? LegacyRunValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(LegacyRunKey);
        return key?.GetValue(LegacyValueName) as string;
    }

    private static void RemoveLegacyRunValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(LegacyRunKey, writable: true);
        if (key?.GetValue(LegacyValueName) != null) key.DeleteValue(LegacyValueName, false);
    }

    private static void CreateShortcut(string lnkPath, string target)
    {
        object? obj = null;
        try
        {
            obj = new ShellLinkCoClass();
            var link = (IShellLinkW)obj;
            link.SetPath(target);
            link.SetWorkingDirectory(Path.GetDirectoryName(target)!);
            link.SetDescription("Keeps desktop icons organized into areas");
            Directory.CreateDirectory(Path.GetDirectoryName(lnkPath)!);
            ((IPersistFile)obj).Save(lnkPath, true);
        }
        finally
        {
            if (obj != null) Marshal.FinalReleaseComObject(obj);
        }
    }
}
