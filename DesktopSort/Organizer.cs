using DesktopSort.Desktop;
using DesktopSort.Native;
using DesktopSort.Settings;
using DesktopSort.UI;

namespace DesktopSort;

/// <summary>A classified desktop item together with the area it belongs to.</summary>
internal sealed class ClassifiedItem
{
    public required DesktopItem Item { get; init; }
    public required ItemAction Action { get; init; }
    public AreaConfig? Area { get; set; }
    public bool IsOverride { get; set; }
}

/// <summary>
/// The engine: classifies desktop icons, assigns them to areas, positions them,
/// owns the area windows and keeps everything in order over time.
/// </summary>
internal sealed class Organizer : IDisposable
{
    private readonly DesktopView _view = new();
    private readonly Dictionary<string, AreaWindow> _windows = new();
    private readonly Dictionary<string, (DateTime stamp, ItemAction action)> _classCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Windows.Forms.Timer _enforceTimer = new();
    private readonly System.Windows.Forms.Timer _debounceTimer = new() { Interval = 800 };
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly SynchronizationContext _ui;
    private Dictionary<string, Point> _lastTargets = new(StringComparer.OrdinalIgnoreCase);
    private IntPtr _desktopHost;
    private bool _busy;

    public AppSettings Settings { get; private set; }
    public bool Paused { get; private set; }
    public IReadOnlyList<ClassifiedItem> LastItems { get; private set; } = Array.Empty<ClassifiedItem>();
    public Size Spacing { get; private set; } = new(75, 100);

    public event EventHandler? StateChanged;
    public event EventHandler? SettingsRequested;

    public Organizer(AppSettings settings)
    {
        Settings = settings;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _enforceTimer.Tick += (_, _) => EnforceTick();
        _debounceTimer.Tick += (_, _) => { _debounceTimer.Stop(); Organize(); };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    // ------------------------------------------------------------------ lifecycle

    public void Start()
    {
        _view.Connect();
        _desktopHost = NativeMethods.GetDesktopHost();
        TakeBackupIfNeeded();
        ApplyFolderFlags();
        Spacing = _view.GetSpacing();

        if (!Settings.FirstRunDone)
        {
            // Measure the contents first so the areas can be auto-placed without overlapping.
            Classify();
            AutoPlaceAreas();
            Settings.FirstRunDone = true;
            Save();
        }

        RebuildWindows();
        StartWatchers();
        Organize();
        UpdateTimer();
    }

    private void UpdateTimer()
    {
        _enforceTimer.Interval = Math.Max(1, Settings.EnforceIntervalSeconds) * 1000;
        _enforceTimer.Enabled = true; // also used to detect Explorer restarts
    }

    private void StartWatchers()
    {
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
        foreach (var folder in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                     Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                 }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) continue;
            try
            {
                var w = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                };
                w.Created += OnDesktopChanged;
                w.Deleted += OnDesktopChanged;
                w.Renamed += OnDesktopChanged;
                w.Changed += OnDesktopChanged;
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception ex) { Log.Write("Watcher failed for " + folder + ": " + ex.Message); }
        }
    }

    private void OnDesktopChanged(object sender, FileSystemEventArgs e) =>
        _ui.Post(_ => { _debounceTimer.Stop(); _debounceTimer.Start(); }, null);

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        _ui.Post(_ =>
        {
            foreach (var w in _windows.Values) w.Render();
            _debounceTimer.Stop();
            _debounceTimer.Start();
        }, null);

    // ------------------------------------------------------------------ settings

    public void ApplySettings(AppSettings newSettings)
    {
        Settings = newSettings;
        Save();
        StartupRegistration.Set(Settings.StartWithWindows);
        ApplyFolderFlags();
        RebuildWindows();
        Organize();
        UpdateTimer();
    }

    public void Save()
    {
        try { SettingsStore.Save(Settings); }
        catch (Exception ex) { Log.Write("Save failed: " + ex.Message); }
    }

    public void SetPaused(bool paused)
    {
        Paused = paused;
        if (!paused) Organize();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetLocked(bool locked)
    {
        Settings.LockAreas = locked;
        Save();
        foreach (var w in _windows.Values) w.Render();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetShowAreas(bool show)
    {
        Settings.ShowAreas = show;
        Save();
        RebuildWindows();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RequestSettings() => SettingsRequested?.Invoke(this, EventArgs.Empty);

    private void ApplyFolderFlags()
    {
        if (!Settings.DisableAutoArrange) return;
        try
        {
            const uint mask = ShellGuids.FWF_AUTOARRANGE | ShellGuids.FWF_SNAPTOGRID;
            if ((_view.GetFolderFlags() & mask) != 0)
                _view.SetFolderFlags(mask, 0);
        }
        catch (Exception ex) { Log.Write("Could not change folder flags: " + ex.Message); }
    }

    // ------------------------------------------------------------------ backup / restore

    private void TakeBackupIfNeeded()
    {
        if (File.Exists(SettingsStore.BackupPath)) return;
        try
        {
            var backup = new LayoutBackup { Taken = DateTime.Now, FolderFlags = _view.GetFolderFlags() };
            foreach (var item in _view.GetItems())
                backup.Positions[item.Key] = new[] { item.ScreenPosition.X, item.ScreenPosition.Y };
            backup.Save();
        }
        catch (Exception ex) { Log.Write("Backup failed: " + ex.Message); }
    }

    /// <summary>Puts every icon back where it was before DesktopSort first ran and pauses organizing.</summary>
    public bool RestoreOriginalLayout()
    {
        var backup = LayoutBackup.Load();
        if (backup == null) return false;
        SetPaused(true);
        try
        {
            const uint mask = ShellGuids.FWF_AUTOARRANGE | ShellGuids.FWF_SNAPTOGRID;
            var targets = backup.Positions.ToDictionary(kv => kv.Key, kv => new Point(kv.Value[0], kv.Value[1]), StringComparer.OrdinalIgnoreCase);
            _view.SetPositions(targets);
            _view.SetFolderFlags(mask, backup.FolderFlags & mask);
            _lastTargets.Clear();
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("Restore failed: " + ex.Message);
            return false;
        }
    }

    // ------------------------------------------------------------------ classification

    private List<ClassifiedItem> Classify()
    {
        var items = _view.GetItems();
        var result = new List<ClassifiedItem>(items.Count);
        var enabledAreas = Settings.Areas.Where(a => a.Enabled).ToList();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            seen.Add(item.Key);
            var stamp = Stamp(item.FileSystemPath);
            if (!_classCache.TryGetValue(item.Key, out var cached) || cached.stamp != stamp)
            {
                cached = (stamp, IconClassifier.Classify(item));
                _classCache[item.Key] = cached;
            }
            var ci = new ClassifiedItem { Item = item, Action = cached.action };

            if (Settings.Overrides.TryGetValue(item.Key, out var areaId))
            {
                ci.Area = enabledAreas.FirstOrDefault(a => a.Id == areaId);
                ci.IsOverride = ci.Area != null;
            }
            ci.Area ??= MatchArea(ci.Action, enabledAreas);
            result.Add(ci);
        }

        foreach (var stale in _classCache.Keys.Where(k => !seen.Contains(k)).ToList())
            _classCache.Remove(stale);

        // Forget pins for files that were deleted (keep pins for things that are merely not visible right now).
        var gone = Settings.Overrides.Keys
            .Where(k => !seen.Contains(k) && k.Length > 2 && k[1] == ':' && !File.Exists(k) && !Directory.Exists(k))
            .ToList();
        if (gone.Count > 0)
        {
            foreach (var k in gone) Settings.Overrides.Remove(k);
            Save();
        }

        LastItems = result;
        return result;
    }

    private static DateTime Stamp(string? path)
    {
        if (string.IsNullOrEmpty(path)) return DateTime.MinValue;
        try { return File.GetLastWriteTimeUtc(path); } catch { return DateTime.MinValue; }
    }

    public static AreaConfig? MatchArea(ItemAction action, IReadOnlyList<AreaConfig> areas)
    {
        foreach (var area in areas)
            if (!area.CatchAll && Matches(area, action)) return area;
        foreach (var area in areas)
            if (Matches(area, action)) return area;
        return areas.FirstOrDefault(a => a.CatchAll);
    }

    public static bool Matches(AreaConfig area, ItemAction action)
    {
        if (!area.Kinds.Contains(action.Kind)) return false;
        if (area.Extensions.Count > 0 &&
            !area.Extensions.Any(e => NormalizeExt(e).Equals(action.Extension, StringComparison.OrdinalIgnoreCase)))
            return false;
        if (area.OpensWith.Count > 0 &&
            !area.OpensWith.Any(o => !string.IsNullOrWhiteSpace(o) &&
                                     action.OpensWith.Contains(o.Trim(), StringComparison.OrdinalIgnoreCase)))
            return false;
        return true;
    }

    public static string NormalizeExt(string e)
    {
        e = e.Trim().ToLowerInvariant();
        if (e.StartsWith("*")) e = e[1..];
        return e.StartsWith('.') ? e : "." + e;
    }

    // ------------------------------------------------------------------ layout

    /// <summary>Scale-dependent metrics for an area.</summary>
    public (int header, int border, int pad) Metrics(Rectangle bounds)
    {
        float s = NativeMethods.ScaleForRect(bounds);
        return ((int)Math.Round(Settings.HeaderHeight * s), Math.Max(1, (int)Math.Round(2 * s)), (int)Math.Round(Settings.Padding * s));
    }

    /// <summary>Height an area needs to show <paramref name="count"/> icons at its current width.</summary>
    private int RequiredHeight(AreaConfig area, int count)
    {
        var (header, border, pad) = Metrics(area.Bounds);
        int cols = Columns(area);
        int rows = Math.Max(1, (count + cols - 1) / cols);
        return header + border + pad * 2 + rows * Spacing.Height;
    }

    private int Columns(AreaConfig area)
    {
        var (_, border, pad) = Metrics(area.Bounds);
        return Math.Max(1, (area.Width - border * 2 - pad * 2) / Spacing.Width);
    }

    public int MinimumWidth(Rectangle bounds)
    {
        var (_, border, pad) = Metrics(bounds);
        return Spacing.Width + border * 2 + pad * 2;
    }

    private IEnumerable<ClassifiedItem> Sort(IEnumerable<ClassifiedItem> items) => Settings.SortOrder switch
    {
        IconSortOrder.Extension => items.OrderBy(i => i.Action.Extension, StringComparer.OrdinalIgnoreCase)
                                    .ThenBy(i => i.Item.DisplayName, StringComparer.CurrentCultureIgnoreCase),
        IconSortOrder.OpensWith => items.OrderBy(i => i.Action.OpensWith, StringComparer.OrdinalIgnoreCase)
                                    .ThenBy(i => i.Item.DisplayName, StringComparer.CurrentCultureIgnoreCase),
        IconSortOrder.None => items.OrderBy(i => i.Item.ScreenPosition.Y).ThenBy(i => i.Item.ScreenPosition.X),
        _ => items.OrderBy(i => i.Item.DisplayName, StringComparer.CurrentCultureIgnoreCase),
    };

    /// <summary>Re-reads the desktop, assigns icons to areas and moves them into place.</summary>
    public void Organize()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var items = Classify();
            Spacing = _view.GetSpacing();
            if (!Paused) LayoutAndApply(items);
            UpdateWindowCounts(items);
        }
        catch (Exception ex)
        {
            Log.Write("Organize failed: " + ex);
        }
        finally
        {
            _busy = false;
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void LayoutAndApply(List<ClassifiedItem> items)
    {
        var targets = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);
        bool boundsChanged = false;

        foreach (var area in Settings.Areas.Where(a => a.Enabled))
        {
            var members = Sort(items.Where(i => i.Area == area)).ToList();

            if (Settings.AutoSizeAreas)
            {
                int h = RequiredHeight(area, members.Count);
                if (h != area.Height)
                {
                    area.Height = h;
                    boundsChanged = true;
                    if (_windows.TryGetValue(area.Id, out var w)) w.SyncBounds();
                }
            }

            var (header, border, pad) = Metrics(area.Bounds);
            int cols = Columns(area);
            int gridWidth = cols * Spacing.Width;
            int left = area.X + border + pad + Math.Max(0, (area.Width - border * 2 - pad * 2 - gridWidth) / 2);
            int top = area.Y + header + pad;

            for (int i = 0; i < members.Count; i++)
            {
                int col = i % cols, row = i / cols;
                targets[members[i].Item.Key] = new Point(left + col * Spacing.Width, top + row * Spacing.Height);
            }
        }

        if (boundsChanged) Save();
        _lastTargets = targets;
        _view.SetPositions(targets);
    }

    private void UpdateWindowCounts(List<ClassifiedItem> items)
    {
        foreach (var (id, w) in _windows)
        {
            w.ItemCount = items.Count(i => i.Area?.Id == id);
            w.Render();
        }
    }

    /// <summary>Periodic check: puts back icons that were moved, and remembers icons dragged into another area.</summary>
    private void EnforceTick()
    {
        // Explorer restarted? Our windows were owned by the old desktop window and the COM view is stale.
        var host = NativeMethods.GetDesktopHost();
        if (host != _desktopHost && host != IntPtr.Zero)
        {
            Log.Write("Desktop host changed; reconnecting.");
            _desktopHost = host;
            try { _view.Connect(); ApplyFolderFlags(); } catch (Exception ex) { Log.Write("Reconnect failed: " + ex.Message); return; }
            RebuildWindows();
            Organize();
            return;
        }

        if (Paused || !Settings.KeepOrganized || _busy) return;
        if (AreaWindow.IsAnyDragging) return;

        try
        {
            var current = _view.GetItems();
            bool needsWork = false;
            bool overridesChanged = false;
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in current)
            {
                keys.Add(item.Key);
                if (!_lastTargets.TryGetValue(item.Key, out var target))
                {
                    // A new icon that has not been placed yet (if it belongs to an area).
                    if (LastItems.All(c => !c.Item.Key.Equals(item.Key, StringComparison.OrdinalIgnoreCase)))
                        needsWork = true;
                    continue;
                }
                if (item.ScreenPosition == target) continue;
                needsWork = true;

                if (Settings.RememberManualMoves)
                {
                    var centre = new Point(item.ScreenPosition.X + Spacing.Width / 2, item.ScreenPosition.Y + Spacing.Height / 3);
                    var dropArea = Settings.Areas.FirstOrDefault(a => a.Enabled && a.Bounds.Contains(centre));
                    var currentArea = LastItems.FirstOrDefault(c => c.Item.Key.Equals(item.Key, StringComparison.OrdinalIgnoreCase))?.Area;
                    if (dropArea != null && dropArea != currentArea)
                    {
                        var classified = LastItems.First(c => c.Item.Key.Equals(item.Key, StringComparison.OrdinalIgnoreCase));
                        var ruleArea = MatchArea(classified.Action, Settings.Areas.Where(a => a.Enabled).ToList());
                        if (ruleArea == dropArea) Settings.Overrides.Remove(item.Key);
                        else Settings.Overrides[item.Key] = dropArea.Id;
                        overridesChanged = true;
                    }
                }
            }
            if (_lastTargets.Keys.Any(k => !keys.Contains(k))) needsWork = true; // something was deleted

            if (overridesChanged) Save();
            if (needsWork) Organize();
        }
        catch (Exception ex)
        {
            Log.Write("Enforce failed: " + ex.Message);
        }
    }

    // ------------------------------------------------------------------ areas

    private void RebuildWindows()
    {
        foreach (var w in _windows.Values) { w.Close(); w.Dispose(); }
        _windows.Clear();
        if (!Settings.ShowAreas) return;

        foreach (var area in Settings.Areas.Where(a => a.Enabled))
        {
            var w = new AreaWindow(this, area);
            w.ItemCount = LastItems.Count(i => i.Area == area);
            _windows[area.Id] = w;
            w.ShowOnDesktop();
        }
    }

    /// <summary>Called by an area window when the user finished moving or resizing it.</summary>
    public void OnAreaBoundsCommitted(AreaConfig area)
    {
        Save();
        Organize();
    }

    /// <summary>Called continuously while an area is being dragged so its icons follow it.</summary>
    public void OnAreaDragging(AreaConfig area)
    {
        if (Paused) return;
        try
        {
            var members = Sort(LastItems.Where(i => i.Area == area)).ToList();
            var (header, border, pad) = Metrics(area.Bounds);
            int cols = Columns(area);
            int gridWidth = cols * Spacing.Width;
            int left = area.X + border + pad + Math.Max(0, (area.Width - border * 2 - pad * 2 - gridWidth) / 2);
            int top = area.Y + header + pad;
            var targets = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < members.Count; i++)
                targets[members[i].Item.Key] = new Point(left + (i % cols) * Spacing.Width, top + (i / cols) * Spacing.Height);
            foreach (var (k, p) in targets) _lastTargets[k] = p;
            _view.SetPositions(targets);
        }
        catch (Exception ex) { Log.Write("Drag move failed: " + ex.Message); }
    }

    /// <summary>Returns rectangles other areas occupy, for snapping.</summary>
    public IEnumerable<Rectangle> OtherAreaBounds(AreaConfig except) =>
        Settings.Areas.Where(a => a.Enabled && a != except).Select(a => a.Bounds);

    public void RenameArea(AreaConfig area, string title)
    {
        area.Title = title;
        Save();
        if (_windows.TryGetValue(area.Id, out var w)) w.Render();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetAreaColor(AreaConfig area, Color color)
    {
        area.Color = color.ToArgb();
        Save();
        if (_windows.TryGetValue(area.Id, out var w)) w.Render();
    }

    public void RemoveArea(AreaConfig area)
    {
        Settings.Areas.Remove(area);
        foreach (var k in Settings.Overrides.Where(kv => kv.Value == area.Id).Select(kv => kv.Key).ToList())
            Settings.Overrides.Remove(k);
        Save();
        RebuildWindows();
        Organize();
    }

    public void AddArea(Point screenLocation)
    {
        var bounds = new Rectangle(screenLocation, new Size(MinimumWidth(new Rectangle(screenLocation, new Size(1, 1))) + Spacing.Width * 2, 200));
        var area = new AreaConfig
        {
            Title = "New Area",
            Kinds = new List<ActionKind>(),
            Color = unchecked((int)0xFF00897B),
            Bounds = bounds,
        };
        Settings.Areas.Insert(0, area);
        Save();
        RebuildWindows();
        Organize();
    }

    /// <summary>Lays all enabled areas out in columns on the primary screen.</summary>
    public void AutoPlaceAreas()
    {
        var work = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1040);
        float s = NativeMethods.ScaleForRect(work);
        int margin = (int)(12 * s);
        int x = work.Left + margin, y = work.Top + margin;
        int colWidth = 0;
        var (header, _, _) = Metrics(work);
        int maxRows = Math.Max(3, (work.Height / 2 - header) / Spacing.Height);
        foreach (var area in Settings.Areas.Where(a => a.Enabled))
        {
            area.X = x; area.Y = y;
            int count = LastItems.Count(i => i.Area == area);
            int cols = Math.Clamp((count + maxRows - 1) / maxRows, 3, 12);
            area.Width = MinimumWidth(work) + Spacing.Width * (cols - 1);
            area.Height = Settings.AutoSizeAreas ? RequiredHeight(area, count) : Math.Max(area.Height, RequiredHeight(area, Math.Max(count, 3)));
            if (y + area.Height > work.Bottom - margin && y > work.Top + margin)
            {
                x += colWidth + margin;
                y = work.Top + margin;
                colWidth = 0;
                area.X = x; area.Y = y;
            }
            y += area.Height + margin;
            colWidth = Math.Max(colWidth, area.Width);
        }
    }

    public void ResetAreaPositions()
    {
        Classify();
        AutoPlaceAreas();
        Save();
        RebuildWindows();
        Organize();
    }

    public void Dispose()
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _enforceTimer.Dispose();
        _debounceTimer.Dispose();
        foreach (var w in _watchers) w.Dispose();
        foreach (var w in _windows.Values) { w.Close(); w.Dispose(); }
        _windows.Clear();
        _view.Dispose();
    }
}
