using System.Runtime.InteropServices;
using DesktopSort.Native;

namespace DesktopSort.Desktop;

/// <summary>One icon on the desktop.</summary>
internal sealed class DesktopItem
{
    public required string Key { get; init; }          // desktop-absolute parsing name (stable id)
    public required string DisplayName { get; init; }
    public string? FileSystemPath { get; init; }
    public Point ScreenPosition { get; set; }           // top-left of the item, in screen pixels
}

/// <summary>
/// Wraps the Explorer desktop folder view (IFolderView2) so icons can be enumerated and positioned.
/// All positions exposed by this class are in physical screen coordinates.
/// </summary>
internal sealed class DesktopView : IDisposable
{
    private IFolderView2? _view;
    private IntPtr _listView;

    /// <summary>Raised (on the calling thread) whenever the view had to be re-acquired, e.g. after Explorer restarted.</summary>
    public event EventHandler? Reconnected;

    public bool IsConnected => _view != null && NativeMethods.IsWindow(_listView);

    private IFolderView2 View
    {
        get
        {
            if (!IsConnected) Connect();
            return _view ?? throw new InvalidOperationException("The desktop folder view is not available.");
        }
    }

    public void Connect()
    {
        Release();
        var type = Type.GetTypeFromCLSID(ShellGuids.CLSID_ShellWindows, true)!;
        var shellWindows = (IShellWindows)Activator.CreateInstance(type)!;
        try
        {
            object loc = ShellGuids.CSIDL_DESKTOP;
            object root = null!;
            object disp = shellWindows.FindWindowSW(ref loc, ref root, ShellGuids.SWC_DESKTOP, out _, ShellGuids.SWFO_NEEDDISPATCH);
            try
            {
                var sp = (Native.IServiceProvider)disp;
                var sid = ShellGuids.SID_STopLevelBrowser;
                var iid = ShellGuids.IID_IShellBrowser;
                var browser = (IShellBrowser)sp.QueryService(ref sid, ref iid);
                var shellView = browser.QueryActiveShellView();
                _view = (IFolderView2)shellView;
                ((IShellView)shellView).GetWindow(out var defView);
                _listView = NativeMethods.FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
                if (_listView == IntPtr.Zero) _listView = defView;
                Marshal.ReleaseComObject(browser);
            }
            finally
            {
                Marshal.ReleaseComObject(disp);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(shellWindows);
        }
        Reconnected?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Runs an operation against the view, reconnecting once if Explorer went away.</summary>
    private T Run<T>(Func<IFolderView2, T> op)
    {
        try
        {
            return op(View);
        }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException or InvalidCastException)
        {
            Connect();
            return op(View);
        }
    }

    /// <summary>Grid cell size Explorer uses for desktop icons (screen pixels).</summary>
    public Size GetSpacing() => Run(v =>
    {
        var pt = new POINT();
        v.GetSpacing(ref pt);
        if (pt.X <= 0 || pt.Y <= 0) v.GetDefaultSpacing(out pt);
        return new Size(Math.Max(pt.X, 40), Math.Max(pt.Y, 40));
    });

    public uint GetFolderFlags() => Run(v => { v.GetCurrentFolderFlags(out var f); return f; });

    public void SetFolderFlags(uint mask, uint flags) => Run(v => { v.SetCurrentFolderFlags(mask, flags); return 0; });

    public List<DesktopItem> GetItems() => Run(v =>
    {
        var result = new List<DesktopItem>();
        v.ItemCount(ShellGuids.SVGIO_ALLVIEW, out int count);
        for (int i = 0; i < count; i++)
        {
            IntPtr pidl = IntPtr.Zero;
            try
            {
                v.Item(i, out pidl);
                if (pidl == IntPtr.Zero) continue;
                var key = NativeMethods.GetNameFromIdList(pidl, SIGDN.DESKTOPABSOLUTEPARSING);
                if (string.IsNullOrEmpty(key)) continue;
                var name = NativeMethods.GetNameFromIdList(pidl, SIGDN.NORMALDISPLAY) ?? key;
                var fsPath = NativeMethods.GetNameFromIdList(pidl, SIGDN.FILESYSPATH);
                v.GetItemPosition(pidl, out var pt);
                result.Add(new DesktopItem
                {
                    Key = key,
                    DisplayName = name,
                    FileSystemPath = fsPath,
                    ScreenPosition = ViewToScreen(pt),
                });
            }
            catch (COMException) { }
            finally
            {
                if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl);
            }
        }
        return result;
    });

    /// <summary>Moves the given items (by key) to the given screen positions. Returns how many were moved.</summary>
    public int SetPositions(IReadOnlyDictionary<string, Point> targets)
    {
        if (targets.Count == 0) return 0;
        return Run(v =>
        {
            var pidls = new List<IntPtr>();
            var points = new List<POINT>();
            try
            {
                v.ItemCount(ShellGuids.SVGIO_ALLVIEW, out int count);
                for (int i = 0; i < count; i++)
                {
                    v.Item(i, out var pidl);
                    if (pidl == IntPtr.Zero) continue;
                    var key = NativeMethods.GetNameFromIdList(pidl, SIGDN.DESKTOPABSOLUTEPARSING);
                    if (key != null && targets.TryGetValue(key, out var target))
                    {
                        v.GetItemPosition(pidl, out var current);
                        var wanted = ScreenToView(target);
                        if (current.X != wanted.X || current.Y != wanted.Y)
                        {
                            pidls.Add(pidl);
                            points.Add(wanted);
                            continue;
                        }
                    }
                    Marshal.FreeCoTaskMem(pidl);
                }
                if (pidls.Count > 0)
                    v.SelectAndPositionItems((uint)pidls.Count, pidls.ToArray(), points.ToArray(), ShellGuids.SVSI_POSITIONITEM);
                return pidls.Count;
            }
            finally
            {
                foreach (var p in pidls) Marshal.FreeCoTaskMem(p);
            }
        });
    }

    // The desktop list view's client coordinates are what IFolderView uses for item positions.
    private Point ViewToScreen(POINT pt)
    {
        var p = pt;
        NativeMethods.ClientToScreen(_listView, ref p);
        return new Point(p.X, p.Y);
    }

    private POINT ScreenToView(Point pt)
    {
        var p = new POINT(pt.X, pt.Y);
        NativeMethods.ScreenToClient(_listView, ref p);
        return p;
    }

    private void Release()
    {
        if (_view != null)
        {
            try { Marshal.ReleaseComObject(_view); } catch { }
            _view = null;
        }
        _listView = IntPtr.Zero;
    }

    public void Dispose() => Release();
}
