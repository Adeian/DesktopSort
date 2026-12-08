using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace DesktopSort.Native;

// COM interop declarations used to talk to the Explorer desktop folder view.
// Method order matters (vtable layout); unused methods are declared with simplified signatures.

[ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IShellWindows
{
    int Count { get; }
    [return: MarshalAs(UnmanagedType.IDispatch)] object Item([In] object index);
    [return: MarshalAs(UnmanagedType.IUnknown)] object _NewEnum();
    void Register();
    void RegisterPending();
    void Revoke();
    void OnNavigate();
    void OnActivated();
    [return: MarshalAs(UnmanagedType.IDispatch)]
    object FindWindowSW([In] ref object pvarLoc, [In] ref object pvarLocRoot, int swClass, out int phwnd, int swfwOptions);
    void OnCreated();
    void ProcessAttachDetach();
}

[ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IServiceProvider
{
    [return: MarshalAs(UnmanagedType.IUnknown)]
    object QueryService(ref Guid guidService, ref Guid riid);
}

[ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellBrowser
{
    // IOleWindow
    void GetWindow(out IntPtr phwnd);
    void ContextSensitiveHelp(int fEnterMode);
    // IShellBrowser
    void InsertMenusSB();
    void SetMenuSB();
    void RemoveMenusSB();
    void SetStatusTextSB();
    void EnableModelessSB();
    void TranslateAcceleratorSB();
    void BrowseObject();
    void GetViewStateStream();
    void GetControlWindow();
    void SendControlMsg();
    [return: MarshalAs(UnmanagedType.IUnknown)]
    object QueryActiveShellView();
}

[ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellView
{
    void GetWindow(out IntPtr phwnd);
}

[ComImport, Guid("1AF3A467-214F-4298-908E-06B03E0B39F9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFolderView2
{
    // ---- IFolderView ----
    void GetCurrentViewMode(out uint pViewMode);
    void SetCurrentViewMode(uint viewMode);
    void GetFolder(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    void Item(int iItemIndex, out IntPtr ppidl);
    void ItemCount(uint uFlags, out int pcItems);
    void Items(uint uFlags, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    void GetSelectionMarkedItem(out int piItem);
    void GetFocusedItem(out int piItem);
    void GetItemPosition(IntPtr pidl, out POINT ppt);
    void GetSpacing(ref POINT ppt);
    void GetDefaultSpacing(out POINT ppt);
    [PreserveSig] int GetAutoArrange();
    void SelectItem(int iItem, uint dwFlags);
    void SelectAndPositionItems(uint cidl, [In, MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl,
        [In, MarshalAs(UnmanagedType.LPArray)] POINT[] apt, uint dwFlags);
    // ---- IFolderView2 ----
    void SetGroupBy();
    void GetGroupBy();
    void SetViewProperty();
    void GetViewProperty();
    void SetTileViewProperties();
    void SetExtendedTileViewProperties();
    void SetText();
    void SetCurrentFolderFlags(uint dwMask, uint dwFlags);
    void GetCurrentFolderFlags(out uint pdwFlags);
}

[ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellLinkW
{
    void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
    void GetIDList(out IntPtr ppidl);
    void SetIDList(IntPtr pidl);
    void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
    void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
    void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
    void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
    void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
    void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
    void GetHotkey(out short pwHotkey);
    void SetHotkey(short wHotkey);
    void GetShowCmd(out int piShowCmd);
    void SetShowCmd(int iShowCmd);
    void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
    void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
    void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
    void Resolve(IntPtr hwnd, uint fFlags);
    void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
}

[ComImport, Guid("00021401-0000-0000-C000-000000000046")]
internal class ShellLinkCoClass { }

internal static class ShellGuids
{
    public static readonly Guid CLSID_ShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    public static readonly Guid SID_STopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    public static readonly Guid IID_IShellBrowser = new("000214E2-0000-0000-C000-000000000046");

    public const int CSIDL_DESKTOP = 0;
    public const int SWC_DESKTOP = 8;
    public const int SWFO_NEEDDISPATCH = 1;

    public const uint SVGIO_ALLVIEW = 0x2;
    public const uint SVSI_POSITIONITEM = 0x80;

    public const uint FWF_AUTOARRANGE = 0x1;
    public const uint FWF_SNAPTOGRID = 0x4;
}

internal static class ShortcutReader
{
    /// <summary>Reads the target of a .lnk file. Returns the file-system path if it has one,
    /// otherwise the desktop-absolute parsing name of the target (e.g. "::{CLSID}\..." for shell items).</summary>
    public static (string? path, string? parsingName, string? arguments) Read(string lnkPath)
    {
        object? obj = null;
        try
        {
            obj = new ShellLinkCoClass();
            ((IPersistFile)obj).Load(lnkPath, 0 /* STGM_READ */);
            var link = (IShellLinkW)obj;

            var sb = new StringBuilder(1024);
            string? path = null;
            try
            {
                link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
                path = sb.ToString();
            }
            catch (COMException) { }
            if (string.IsNullOrWhiteSpace(path)) path = null;
            else path = Environment.ExpandEnvironmentVariables(path);

            string? args = null;
            try
            {
                var ab = new StringBuilder(2048);
                link.GetArguments(ab, ab.Capacity);
                args = ab.ToString();
            }
            catch (COMException) { }

            string? parsing = null;
            if (path == null)
            {
                try
                {
                    link.GetIDList(out var pidl);
                    if (pidl != IntPtr.Zero)
                    {
                        try { parsing = NativeMethods.GetNameFromIdList(pidl, SIGDN.DESKTOPABSOLUTEPARSING); }
                        finally { Marshal.FreeCoTaskMem(pidl); }
                    }
                }
                catch (COMException) { }
            }
            return (path, parsing, args);
        }
        catch (Exception)
        {
            return (null, null, null);
        }
        finally
        {
            if (obj != null) Marshal.FinalReleaseComObject(obj);
        }
    }
}
