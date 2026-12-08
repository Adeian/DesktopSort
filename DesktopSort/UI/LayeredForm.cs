using System.Drawing.Imaging;
using DesktopSort.Native;

namespace DesktopSort.UI;

/// <summary>
/// A borderless, per-pixel-alpha window that lives on the desktop layer: it is owned by the
/// Explorer desktop window (so it stays visible on "Show desktop" and sits below normal
/// application windows), never takes focus and never shows in the taskbar or Alt+Tab.
/// Pixels with zero alpha are click-through.
/// </summary>
internal class LayeredForm : Form
{
    private readonly bool _clickThrough;

    public LayeredForm(bool clickThrough)
    {
        _clickThrough = clickThrough;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        MinimumSize = Size.Empty;
        MinimizeBox = false;
        MaximizeBox = false;
        ControlBox = false;
        Text = "DesktopSort area";
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
            if (_clickThrough) cp.ExStyle |= NativeMethods.WS_EX_TRANSPARENT;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case NativeMethods.WM_MOUSEACTIVATE:
                m.Result = NativeMethods.MA_NOACTIVATE;
                return;
            case NativeMethods.WM_DPICHANGED:
                // We size and scale ourselves; don't let WinForms rescale the window.
                m.Result = IntPtr.Zero;
                return;
            case NativeMethods.WM_SYSCOMMAND when ((long)m.WParam & 0xFFF0) is NativeMethods.SC_MINIMIZE or NativeMethods.SC_MAXIMIZE:
                // Areas are part of the desktop: they are never minimized or maximized.
                m.Result = IntPtr.Zero;
                return;
            case NativeMethods.WM_SIZE when (long)m.WParam is NativeMethods.SIZE_MINIMIZED or NativeMethods.SIZE_MAXIMIZED:
                base.WndProc(ref m);
                // Something minimized us anyway (e.g. a "minimize all" tool): come straight back.
                if (!_restorePending)
                {
                    _restorePending = true;
                    BeginInvoke(() =>
                    {
                        _restorePending = false;
                        if (IsDisposed || !IsHandleCreated) return;
                        NativeMethods.ShowWindow(Handle, NativeMethods.SW_SHOWNOACTIVATE);
                        OnRestored();
                        SendToDesktopLayer();
                    });
                }
                return;
        }
        base.WndProc(ref m);
    }

    private bool _restorePending;

    /// <summary>Called after the window was forced back from a minimized/maximized state; repaint here.</summary>
    protected virtual void OnRestored() { }

    /// <summary>Shows the window and attaches it to the desktop layer.</summary>
    public void ShowOnDesktop()
    {
        CreateHandle();
        AttachToDesktop();
        OnBeforeFirstShow();
        Show();
        SendToDesktopLayer();
    }

    protected virtual void OnBeforeFirstShow() { }

    private void AttachToDesktop()
    {
        var host = NativeMethods.GetDesktopHost();
        if (host != IntPtr.Zero)
            NativeMethods.SetWindowLongPtr(Handle, NativeMethods.GWLP_HWNDPARENT, host);
    }

    public void SendToDesktopLayer()
    {
        if (!IsHandleCreated) return;
        NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_BOTTOM, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    /// <summary>Pushes a 32-bpp ARGB bitmap to the screen at the given bounds.</summary>
    public void SetBitmap(Bitmap bitmap, Point location)
    {
        if (!IsHandleCreated || IsDisposed) return;
        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
        IntPtr hBitmap = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
            old = NativeMethods.SelectObject(memDc, hBitmap);
            var size = new SIZE(bitmap.Width, bitmap.Height);
            var src = new POINT(0, 0);
            var dst = new POINT(location.X, location.Y);
            var blend = new BLENDFUNCTION
            {
                BlendOp = NativeMethods.AC_SRC_OVER,
                SourceConstantAlpha = 255,
                AlphaFormat = NativeMethods.AC_SRC_ALPHA,
            };
            NativeMethods.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, NativeMethods.ULW_ALPHA);
        }
        finally
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            if (hBitmap != IntPtr.Zero)
            {
                NativeMethods.SelectObject(memDc, old);
                NativeMethods.DeleteObject(hBitmap);
            }
            NativeMethods.DeleteDC(memDc);
        }
    }

    protected static Bitmap NewCanvas(int width, int height) =>
        new(Math.Max(1, width), Math.Max(1, height), PixelFormat.Format32bppArgb);
}
