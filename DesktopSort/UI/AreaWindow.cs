using System.Drawing.Drawing2D;
using System.Drawing.Text;
using DesktopSort.Native;
using DesktopSort.Settings;

namespace DesktopSort.UI;

/// <summary>
/// The visible frame of an area: a header the user drags to move the area, a thin border whose
/// edges can be dragged to resize it, and a transparent (click-through) interior where the icons sit.
/// A separate click-through <see cref="TintWindow"/> paints the translucent body background.
/// </summary>
internal sealed class AreaWindow : LayeredForm
{
    private enum Hit { None, Header, Left, Right, Bottom, BottomLeft, BottomRight }

    private static int _draggingCount;
    public static bool IsAnyDragging => _draggingCount > 0;

    private readonly Organizer _org;
    private readonly AreaConfig _area;
    private readonly TintWindow _tint;

    private Hit _dragHit = Hit.None;
    private Point _dragStartMouse;
    private Rectangle _dragStartBounds;
    private long _lastLiveUpdate;
    private bool _hover;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int ItemCount { get; set; }
    public AreaConfig Area => _area;

    public AreaWindow(Organizer org, AreaConfig area) : base(clickThrough: false)
    {
        _org = org;
        _area = area;
        _tint = new TintWindow();
        Text = "DesktopSort - " + area.Title;
    }

    protected override void OnBeforeFirstShow()
    {
        Bounds = _area.Bounds;
        Render();
    }

    public new void ShowOnDesktop()
    {
        _tint.ShowOnDesktop();
        base.ShowOnDesktop();
        RenderTint();
    }

    protected override void OnRestored() => Render();

    /// <summary>Call after the area's bounds changed in the settings.</summary>
    public void SyncBounds() => Render();

    // ------------------------------------------------------------------ painting

    private AppSettings S => _org.Settings;

    public void Render()
    {
        if (IsDisposed) return;
        var b = _area.Bounds;
        if (b.Width < 1 || b.Height < 1) return;

        float scale = NativeMethods.ScaleForRect(b);
        var (header, border, _) = _org.Metrics(b);
        int grab = Math.Max(4, (int)Math.Round(6 * scale));
        int radius = Math.Max(2, (int)Math.Round(6 * scale));
        var color = Color.FromArgb(_area.Color);

        using var bmp = NewCanvas(b.Width, b.Height);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            // Almost-invisible grab bands along the edges so the thin border is easy to hit.
            using (var band = new SolidBrush(Color.FromArgb(1, 0, 0, 0)))
            {
                g.FillRectangle(band, 0, header, grab, b.Height - header);
                g.FillRectangle(band, b.Width - grab, header, grab, b.Height - header);
                g.FillRectangle(band, 0, b.Height - grab, b.Width, grab);
            }

            // Border.
            int borderAlpha = Math.Clamp(S.BorderOpacity + (_hover ? 40 : 0), 0, 255);
            using (var pen = new Pen(Color.FromArgb(borderAlpha, color), border))
            using (var path = RoundedRect(new RectangleF(border / 2f, border / 2f, b.Width - border, b.Height - border), radius))
                g.DrawPath(pen, path);

            // Header.
            int headerAlpha = Math.Clamp(S.HeaderOpacity + (_hover ? 25 : 0), 0, 255);
            using (var brush = new SolidBrush(Color.FromArgb(headerAlpha, color)))
            using (var path = RoundedTop(new RectangleF(0, 0, b.Width, header), radius))
                g.FillPath(brush, path);

            // Title and item count.
            var textColor = Luminance(color) > 0.6 ? Color.FromArgb(255, 20, 20, 20) : Color.White;
            float fontPx = S.HeaderFontSize * scale * 96f / 72f;
            using var font = new Font(S.FontFamily, fontPx, FontStyle.Bold, GraphicsUnit.Pixel);
            using var countFont = new Font(S.FontFamily, fontPx * 0.9f, FontStyle.Regular, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(textColor);
            using var dimBrush = new SolidBrush(Color.FromArgb(200, textColor));
            int padX = (int)Math.Round(9 * scale);

            float countWidth = 0;
            if (S.ShowItemCount)
            {
                var countText = ItemCount.ToString();
                var size = g.MeasureString(countText, countFont);
                countWidth = size.Width + padX;
                g.DrawString(countText, countFont, dimBrush,
                    new RectangleF(b.Width - padX - size.Width, 0, size.Width + 2, header),
                    new StringFormat { LineAlignment = StringAlignment.Center });
            }

            var title = _area.Title + (S.LockAreas ? "  •" : "");
            using var fmt = new StringFormat(StringFormatFlags.NoWrap)
            {
                LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter,
            };
            g.DrawString(title, font, textBrush, new RectangleF(padX, 0, Math.Max(1, b.Width - padX * 2 - countWidth), header), fmt);

            // Resize grip (only when the area can be resized vertically).
            if (!S.LockAreas)
            {
                using var gripBrush = new SolidBrush(Color.FromArgb(Math.Clamp(borderAlpha + 40, 0, 255), color));
                int dot = Math.Max(2, (int)Math.Round(2 * scale));
                int step = dot * 2;
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j <= i; j++)
                    {
                        int x = b.Width - border - step * (j + 1);
                        int y = b.Height - border - step * (3 - i);
                        g.FillRectangle(gripBrush, x, y, dot, dot);
                    }
            }
        }

        SetBitmap(bmp, b.Location);
        RenderTint();
    }

    private void RenderTint()
    {
        var b = _area.Bounds;
        var (header, border, _) = _org.Metrics(b);
        var body = new Rectangle(b.X + border, b.Y + header, b.Width - border * 2, b.Height - header - border);
        if (!S.ShowAreas || S.BodyOpacity <= 0 || body.Width < 1 || body.Height < 1)
        {
            if (_tint.Visible) _tint.Hide();
            return;
        }
        if (!_tint.Visible && _tint.IsHandleCreated)
        {
            _tint.Show();
            _tint.SendToDesktopLayer();
        }
        var bodyColor = Blend(Color.FromArgb(S.BodyColor), Color.FromArgb(_area.Color), 0.25f);
        _tint.PaintTint(body, Color.FromArgb(Math.Clamp(S.BodyOpacity, 0, 255), bodyColor),
            Math.Max(2, (int)Math.Round(5 * NativeMethods.ScaleForRect(b))));
    }

    private static double Luminance(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;

    private static Color Blend(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    internal static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static GraphicsPath RoundedTop(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddLine(r.Right, r.Bottom, r.Left, r.Bottom);
        p.CloseFigure();
        return p;
    }

    // ------------------------------------------------------------------ mouse

    private Hit HitTest(Point p)
    {
        var b = _area.Bounds;
        float scale = NativeMethods.ScaleForRect(b);
        var (header, _, _) = _org.Metrics(b);
        int grab = Math.Max(4, (int)Math.Round(6 * scale));
        int corner = Math.Max(10, (int)Math.Round(16 * scale));

        if (p.Y < header) return Hit.Header;
        bool bottom = p.Y >= b.Height - grab;
        bool cornerZone = p.Y >= b.Height - corner;
        Hit hit;
        if (cornerZone && p.X >= b.Width - corner) hit = Hit.BottomRight;
        else if (cornerZone && p.X < corner) hit = Hit.BottomLeft;
        else if (bottom) hit = Hit.Bottom;
        else if (p.X < grab) hit = Hit.Left;
        else if (p.X >= b.Width - grab) hit = Hit.Right;
        else hit = Hit.None;

        if (S.AutoSizeAreas) // height follows the content, only width can change
        {
            hit = hit switch
            {
                Hit.BottomRight => Hit.Right,
                Hit.BottomLeft => Hit.Left,
                Hit.Bottom => Hit.None,
                _ => hit,
            };
        }
        return hit;
    }

    private static Cursor CursorFor(Hit hit) => hit switch
    {
        Hit.Header => Cursors.SizeAll,
        Hit.Left or Hit.Right => Cursors.SizeWE,
        Hit.Bottom => Cursors.SizeNS,
        Hit.BottomRight => Cursors.SizeNWSE,
        Hit.BottomLeft => Cursors.SizeNESW,
        _ => Cursors.Default,
    };

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Render();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragHit != Hit.None) return;
        _hover = false;
        Render();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Right)
        {
            ShowMenu();
            return;
        }
        if (e.Button != MouseButtons.Left || S.LockAreas) return;
        var hit = HitTest(e.Location);
        if (hit == Hit.None) return;
        _dragHit = hit;
        _dragStartMouse = Cursor.Position;
        _dragStartBounds = _area.Bounds;
        _draggingCount++;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragHit == Hit.None)
        {
            Cursor = S.LockAreas ? Cursors.Default : CursorFor(HitTest(e.Location));
            return;
        }

        var mouse = Cursor.Position;
        int dx = mouse.X - _dragStartMouse.X, dy = mouse.Y - _dragStartMouse.Y;
        var r = _dragStartBounds;
        int minW = _org.MinimumWidth(r);
        var (header, _, _) = _org.Metrics(r);
        int minH = header + _org.Spacing.Height;

        switch (_dragHit)
        {
            case Hit.Header:
                r.Offset(dx, dy);
                r = Snap(r, mouse);
                r = KeepOnScreen(r, header);
                break;
            case Hit.Right:
                r.Width = Math.Max(minW, r.Width + dx);
                break;
            case Hit.Left:
                int newW = Math.Max(minW, r.Width - dx);
                r.X = r.Right - newW;
                r.Width = newW;
                break;
            case Hit.Bottom:
                r.Height = Math.Max(minH, r.Height + dy);
                break;
            case Hit.BottomRight:
                r.Width = Math.Max(minW, r.Width + dx);
                r.Height = Math.Max(minH, r.Height + dy);
                break;
            case Hit.BottomLeft:
                int w2 = Math.Max(minW, r.Width - dx);
                r.X = r.Right - w2;
                r.Width = w2;
                r.Height = Math.Max(minH, r.Height + dy);
                break;
        }

        if (r == _area.Bounds) return;
        _area.Bounds = r;
        Render();

        // Let the icons follow the area while it moves (throttled).
        long now = Environment.TickCount64;
        if (now - _lastLiveUpdate > 60)
        {
            _lastLiveUpdate = now;
            _org.OnAreaDragging(_area);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragHit == Hit.None) return;
        EndDrag();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (_dragHit != Hit.None && !Capture) EndDrag();
    }

    private void EndDrag()
    {
        if (_dragHit == Hit.None) return;
        _dragHit = Hit.None;
        _draggingCount = Math.Max(0, _draggingCount - 1);
        Capture = false;
        _org.OnAreaBoundsCommitted(_area);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && HitTest(e.Location) == Hit.Header)
            PromptRename();
    }

    /// <summary>Snaps the moving rectangle to monitor work-area edges and to other areas.</summary>
    private Rectangle Snap(Rectangle r, Point mouse)
    {
        if (!S.SnapAreas) return r;
        int dist = (int)Math.Round(S.SnapDistance * NativeMethods.ScaleForRect(r));
        var work = Screen.FromPoint(mouse).WorkingArea;
        float scale = NativeMethods.ScaleForRect(r);
        int gap = (int)Math.Round(8 * scale);

        var xs = new List<int> { work.Left + gap, work.Right - gap };
        var ys = new List<int> { work.Top + gap, work.Bottom - gap };
        foreach (var o in _org.OtherAreaBounds(_area))
        {
            xs.AddRange(new[] { o.Left, o.Right, o.Left - gap, o.Right + gap });
            ys.AddRange(new[] { o.Top, o.Bottom, o.Top - gap, o.Bottom + gap });
        }

        int bestDx = int.MaxValue;
        foreach (var x in xs)
        {
            foreach (var edge in new[] { r.Left, r.Right })
            {
                int d = x - edge;
                if (Math.Abs(d) <= dist && Math.Abs(d) < Math.Abs(bestDx)) bestDx = d;
            }
        }
        int bestDy = int.MaxValue;
        foreach (var y in ys)
        {
            foreach (var edge in new[] { r.Top, r.Bottom })
            {
                int d = y - edge;
                if (Math.Abs(d) <= dist && Math.Abs(d) < Math.Abs(bestDy)) bestDy = d;
            }
        }
        if (bestDx != int.MaxValue) r.X += bestDx;
        if (bestDy != int.MaxValue) r.Y += bestDy;
        return r;
    }

    private static Rectangle KeepOnScreen(Rectangle r, int header)
    {
        var v = SystemInformation.VirtualScreen;
        int keep = Math.Min(r.Width, 60);
        r.X = Math.Clamp(r.X, v.Left - r.Width + keep, v.Right - keep);
        r.Y = Math.Clamp(r.Y, v.Top, v.Bottom - header);
        return r;
    }

    // ------------------------------------------------------------------ menu

    private void ShowMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Rename area…", null, (_, _) => PromptRename());
        menu.Items.Add("Change color…", null, (_, _) => PickColor());
        menu.Items.Add(new ToolStripSeparator());
        var location = Cursor.Position;
        menu.Items.Add("Add a new area here", null, (_, _) => _org.AddArea(location));
        menu.Items.Add("Remove this area…", null, (_, _) =>
        {
            if (MessageBox.Show($"Remove the area \"{_area.Title}\"? Its icons will be re-sorted into the other areas.",
                    "DesktopSort", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                _org.RemoveArea(_area);
        });
        menu.Items.Add(new ToolStripSeparator());
        var lockItem = new ToolStripMenuItem("Lock areas") { Checked = S.LockAreas };
        lockItem.Click += (_, _) => _org.SetLocked(!S.LockAreas);
        menu.Items.Add(lockItem);
        menu.Items.Add("Organize now", null, (_, _) => _org.Organize());
        menu.Items.Add("Settings…", null, (_, _) => _org.RequestSettings());
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(location);
        NativeMethods.SetForegroundWindow(menu.Handle);
    }

    private void PromptRename()
    {
        var name = InputDialog.Ask("Rename area", "Area name:", _area.Title);
        if (!string.IsNullOrWhiteSpace(name)) _org.RenameArea(_area, name.Trim());
    }

    private void PickColor()
    {
        using var dlg = new ColorDialog { Color = Color.FromArgb(_area.Color), FullOpen = true };
        if (dlg.ShowDialog() == DialogResult.OK)
            _org.SetAreaColor(_area, Color.FromArgb(255, dlg.Color));
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        if (_dragHit != Hit.None) _draggingCount = Math.Max(0, _draggingCount - 1);
        _tint.Close();
        _tint.Dispose();
    }

    /// <summary>Click-through translucent fill for the body of an area.</summary>
    private sealed class TintWindow : LayeredForm
    {
        public TintWindow() : base(clickThrough: true) { Text = "DesktopSort area body"; }

        private (Rectangle bounds, Color color, int radius)? _last;

        protected override void OnRestored()
        {
            if (_last is { } l) PaintTint(l.bounds, l.color, l.radius);
        }

        public void PaintTint(Rectangle bounds, Color color, int radius)
        {
            _last = (bounds, color, radius);
            using var bmp = NewCanvas(bounds.Width, bounds.Height);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var brush = new SolidBrush(color);
                using var path = new GraphicsPath();
                float d = radius * 2;
                var r = new RectangleF(0, 0, bounds.Width, bounds.Height);
                path.AddLine(r.Left, r.Top, r.Right, r.Top);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(brush, path);
            }
            SetBitmap(bmp, bounds.Location);
        }
    }
}
