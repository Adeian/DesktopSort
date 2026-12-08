using DesktopSort.Settings;
using DesktopSort.UI;

namespace DesktopSort;

internal static class Program
{
    private const string MutexName = @"Local\DesktopSort.SingleInstance";
    private const string ShowSettingsEventName = @"Local\DesktopSort.ShowSettings";
    private const string ExitEventName = @"Local\DesktopSort.Exit";

    [STAThread]
    private static int Main(string[] args)
    {
        bool Has(string flag) => args.Contains(flag, StringComparer.OrdinalIgnoreCase);

        // --exit: ask a running copy to close (the installer uses this before upgrading or uninstalling).
        if (Has("--exit"))
        {
            bool wasRunning = StopRunningInstance(TimeSpan.FromSeconds(15));
            Log.Write($"--exit: running copy {(wasRunning ? "closed" : "not found")}");
            return 0;
        }

        // Starting DesktopSort again while it runs opens the settings of the running copy.
        using var showSettings = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSettingsEventName);
        using var exitRequested = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        using var mutex = new Mutex(true, MutexName, out bool isFirst);

        int move = Array.FindIndex(args, a => a.Equals("--move", StringComparison.OrdinalIgnoreCase));
        if (move >= 0 && move + 3 < args.Length)
        {
            Diagnostics.Move(args[move + 1], int.Parse(args[move + 2]), int.Parse(args[move + 3]));
            return 0;
        }
        if (Has("--restore"))
        {
            // Put the icons back where they were before DesktopSort first ran.
            if (!isFirst)
            {
                MessageBox.Show("Exit the running DesktopSort first (tray icon > Exit), or use its \"Restore original icon layout\" menu item.",
                    "DesktopSort", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 1;
            }
            return Diagnostics.RestoreBackup() ? 0 : 3;
        }
        if (!isFirst && !Has("--dump"))
        {
            showSettings.Set();
            return 1;
        }

        ApplicationConfiguration.Initialize();

        // Diagnostic: write what DesktopSort sees (icons, positions, click action) to a file and exit.
        int dump = Array.FindIndex(args, a => a.Equals("--dump", StringComparison.OrdinalIgnoreCase));
        if (dump >= 0)
        {
            var output = dump + 1 < args.Length ? args[dump + 1] : Path.Combine(SettingsStore.Folder, "dump.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            File.WriteAllText(output, Diagnostics.Dump(SettingsStore.Load()));
            return 0;
        }
        Application.ThreadException += (_, e) => Log.Write("Unhandled UI exception: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Unhandled exception: " + e.ExceptionObject);

        StartupRegistration.MigrateLegacyEntry();
        var settings = SettingsStore.Load();
        using var organizer = new Organizer(settings);
        try
        {
            organizer.Start();
        }
        catch (Exception ex)
        {
            Log.Write("Startup failed: " + ex);
            MessageBox.Show("DesktopSort could not connect to the Windows desktop:\n\n" + ex.Message,
                "DesktopSort", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }

        var tray = new TrayIcon(organizer);
        if (Has("--settings"))
            tray.ShowSettings();
        var ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        var settingsWait = ThreadPool.RegisterWaitForSingleObject(showSettings,
            (_, _) => ui.Post(_ => tray.ShowSettings(), null), null, Timeout.Infinite, false);
        var exitWait = ThreadPool.RegisterWaitForSingleObject(exitRequested,
            (_, _) => ui.Post(_ => tray.ExitThread(), null), null, Timeout.Infinite, true);
        // Leave quietly when Windows (or Restart Manager during an upgrade) asks applications to close.
        Microsoft.Win32.SystemEvents.SessionEnded += (_, _) => tray.ExitThread();
        Application.Run(tray);
        settingsWait.Unregister(null);
        exitWait.Unregister(null);
        mutex.ReleaseMutex();
        return 0;
    }

    /// <summary>Signals a running copy to exit and waits until it has.</summary>
    private static bool StopRunningInstance(TimeSpan timeout)
    {
        if (!Mutex.TryOpenExisting(MutexName, out var mutex)) return false; // not running
        using (mutex)
        {
            if (EventWaitHandle.TryOpenExisting(ExitEventName, out var exit))
                using (exit) exit.Set();
            try
            {
                if (!mutex.WaitOne(timeout)) return true;
            mutex.ReleaseMutex();
            }
            catch (AbandonedMutexException)
            {
                // The other process ended without releasing the mutex: it is gone either way.
            }
        }
        return true;
    }
}
