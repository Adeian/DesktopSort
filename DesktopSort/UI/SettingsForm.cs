using DesktopSort.Desktop;
using DesktopSort.Settings;

namespace DesktopSort.UI;

/// <summary>The settings window: general behaviour, appearance, area rules and per-icon assignments.</summary>
internal sealed class SettingsForm : Form
{
    private readonly Organizer _org;
    private AppSettings _s;                                     // working copy
    private readonly Dictionary<string, Rectangle> _openedBounds = new();
    private readonly Dictionary<string, string?> _overrideEdits = new(StringComparer.OrdinalIgnoreCase);
    private bool _loading;

    // General
    private readonly CheckBox _startWithWindows = Check("Start DesktopSort when I sign in to Windows");
    private readonly CheckBox _keepOrganized = Check("Keep icons organized (put icons back if they are moved out of place)");
    private readonly NumericUpDown _interval = Num(1, 3600);
    private readonly CheckBox _rememberMoves = Check("When I drag an icon into a different area, keep it in that area");
    private readonly CheckBox _disableAutoArrange = Check("Turn off Windows \"Auto arrange icons\" and \"Align icons to grid\" (required)");
    private readonly CheckBox _autoSize = Check("Size each area's height to fit its icons");
    private readonly ComboBox _sort = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly CheckBox _showAreas = Check("Show areas on the desktop");
    private readonly CheckBox _lockAreas = Check("Lock areas (prevent moving and resizing)");
    private readonly CheckBox _showCount = Check("Show the number of icons in each header");
    private readonly CheckBox _snap = Check("Snap areas to screen edges and to other areas while dragging");
    private readonly NumericUpDown _snapDistance = Num(1, 100);

    // Appearance
    private readonly NumericUpDown _headerHeight = Num(16, 80);
    private readonly NumericUpDown _fontSize = new() { Minimum = 6, Maximum = 30, DecimalPlaces = 1, Increment = 0.5m, Width = 80 };
    private readonly ComboBox _font = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 220 };
    private readonly TrackBar _headerOpacity = Track();
    private readonly TrackBar _borderOpacity = Track();
    private readonly TrackBar _bodyOpacity = Track();
    private readonly Button _bodyColor = new() { Text = "Body tint color…", AutoSize = true };
    private readonly NumericUpDown _padding = Num(0, 60);

    // Areas
    private readonly ListBox _areaList = new() { IntegralHeight = false, Dock = DockStyle.Fill };
    private readonly TextBox _areaTitle = new() { Width = 260 };
    private readonly CheckBox _areaEnabled = Check("Enabled");
    private readonly Button _areaColor = new() { Text = "Header color…", AutoSize = true };
    private readonly CheckedListBox _areaKinds = new() { CheckOnClick = true, Height = 150, Width = 320, IntegralHeight = false };
    private readonly TextBox _areaExtensions = new() { Width = 420 };
    private readonly TextBox _areaOpensWith = new() { Width = 420 };
    private readonly CheckBox _areaCatchAll = Check("Also collect every icon that no other area claims");
    private readonly NumericUpDown _areaX = Num(-100000, 100000);
    private readonly NumericUpDown _areaY = Num(-100000, 100000);
    private readonly NumericUpDown _areaW = Num(40, 20000);
    private readonly NumericUpDown _areaH = Num(40, 20000);
    private readonly Panel _areaEditor = new() { Dock = DockStyle.Fill, AutoScroll = true };

    // Icons
    private readonly ListView _icons = new()
    {
        View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, HideSelection = false,
    };
    private readonly ComboBox _pinTarget = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };

    private static readonly ActionKind[] KindOrder =
    {
        ActionKind.LaunchProgram, ActionKind.OpenFolder, ActionKind.OpenWebsite,
        ActionKind.OpenFile, ActionKind.SystemLocation, ActionKind.Unknown,
    };

    public SettingsForm(Organizer org)
    {
        _org = org;
        _s = org.Settings.Clone();
        foreach (var a in _s.Areas) _openedBounds[a.Id] = a.Bounds;

        Text = "DesktopSort Settings";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = false;
        Size = new Size(900, 760);
        MinimumSize = new Size(720, 560);
        ShowIcon = true;
        Icon = TrayIcon.CreateAppIcon();
        Font = SystemFonts.MessageBoxFont ?? Font;

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(BuildGeneralTab());
        tabs.TabPages.Add(BuildAreasTab());
        tabs.TabPages.Add(BuildIconsTab());
        tabs.SelectedIndexChanged += (_, _) => { if (tabs.SelectedIndex == 2) RefreshIcons(); };

        var ok = new Button { Text = "OK", AutoSize = true, MinimumSize = new Size(88, 0) };
        var cancel = new Button { Text = "Cancel", AutoSize = true, MinimumSize = new Size(88, 0), DialogResult = DialogResult.Cancel };
        var apply = new Button { Text = "Apply", AutoSize = true, MinimumSize = new Size(88, 0) };
        ok.Click += (_, _) => { if (ApplyChanges()) Close(); };
        apply.Click += (_, _) => ApplyChanges();
        cancel.Click += (_, _) => Close();
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8),
        };
        buttons.Controls.AddRange(new Control[] { apply, cancel, ok });
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.Add(tabs);
        Controls.Add(buttons);

        LoadGeneral();
        LoadAreaList(0);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // Size the window for the monitor's scaling, but keep it on screen.
        var wanted = LogicalToDeviceUnits(new Size(900, 760));
        var work = Screen.FromControl(this).WorkingArea;
        Size = new Size(Math.Min(wanted.Width, work.Width), Math.Min(wanted.Height, work.Height));
        Location = new Point(work.Left + (work.Width - Width) / 2, work.Top + (work.Height - Height) / 2);
    }

    // ================================================================== General tab

    private TabPage BuildGeneralTab()
    {
        var page = new TabPage("General") { AutoScroll = true, Padding = new Padding(10) };
        var root = Stack();

        foreach (var v in Enum.GetValues<IconSortOrder>())
            _sort.Items.Add(v switch
            {
                IconSortOrder.Name => "Name",
                IconSortOrder.Extension => "File type (extension)",
                IconSortOrder.OpensWith => "Program that opens it",
                _ => "Keep current order",
            });
        foreach (var f in FontFamily.Families) _font.Items.Add(f.Name);

        var behaviour = Group("Behavior", Stack(
            _startWithWindows,
            _keepOrganized,
            Row(Lbl("    Check the desktop every"), _interval, Lbl("seconds")),
            _rememberMoves,
            _disableAutoArrange,
            _autoSize,
            Row(Lbl("Sort icons inside an area by:"), _sort)));

        var areas = Group("Areas", Stack(
            _showAreas,
            _lockAreas,
            _showCount,
            _snap,
            Row(Lbl("    Snap distance:"), _snapDistance, Lbl("pixels"))));

        _bodyColor.Click += (_, _) =>
        {
            using var dlg = new ColorDialog { Color = Color.FromArgb(_s.BodyColor), FullOpen = true };
            if (dlg.ShowDialog(this) == DialogResult.OK) _s.BodyColor = Color.FromArgb(255, dlg.Color).ToArgb();
        };

        var appearance = Group("Appearance", Stack(
            Row(Lbl("Header height:"), _headerHeight, Lbl("px (at 100% scaling)")),
            Row(Lbl("Header font:"), _font, _fontSize, Lbl("pt")),
            Row(Lbl("Header opacity:"), _headerOpacity),
            Row(Lbl("Border opacity:"), _borderOpacity),
            Row(Lbl("Body tint opacity:"), _bodyOpacity, _bodyColor),
            Row(Lbl("Space around icons:"), _padding, Lbl("px"))));

        var reset = new Button { Text = "Re-arrange areas automatically", AutoSize = true };
        reset.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Move all areas back to their automatic positions on the primary screen?", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _org.ResetAreaPositions();
            ReloadFromOrganizer();
        };
        var restore = new Button { Text = "Restore original icon layout…", AutoSize = true };
        restore.Click += (_, _) =>
        {
            if (MessageBox.Show(this,
                    "Put every icon back where it was before DesktopSort first ran, and pause organizing?\n\n" +
                    "You can resume organizing from the tray menu.", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            if (!_org.RestoreOriginalLayout())
                MessageBox.Show(this, "No saved original layout was found.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        var openFolder = new Button { Text = "Open settings folder", AutoSize = true };
        openFolder.Click += (_, _) =>
        {
            Directory.CreateDirectory(SettingsStore.Folder);
            System.Diagnostics.Process.Start("explorer.exe", SettingsStore.Folder);
        };
        var maintenance = Group("Maintenance", Row(reset, restore, openFolder));

        root.Controls.AddRange(new Control[] { behaviour, areas, appearance, maintenance });
        page.Controls.Add(root);
        _keepOrganized.CheckedChanged += (_, _) => _interval.Enabled = _keepOrganized.Checked;
        _snap.CheckedChanged += (_, _) => _snapDistance.Enabled = _snap.Checked;
        return page;
    }

    private void LoadGeneral()
    {
        _startWithWindows.Checked = StartupRegistration.IsEnabled();
        _keepOrganized.Checked = _s.KeepOrganized;
        _interval.Value = Math.Clamp(_s.EnforceIntervalSeconds, 1, 3600);
        _interval.Enabled = _s.KeepOrganized;
        _rememberMoves.Checked = _s.RememberManualMoves;
        _disableAutoArrange.Checked = _s.DisableAutoArrange;
        _autoSize.Checked = _s.AutoSizeAreas;
        _sort.SelectedIndex = (int)_s.SortOrder;
        _showAreas.Checked = _s.ShowAreas;
        _lockAreas.Checked = _s.LockAreas;
        _showCount.Checked = _s.ShowItemCount;
        _snap.Checked = _s.SnapAreas;
        _snapDistance.Value = Math.Clamp(_s.SnapDistance, 1, 100);
        _snapDistance.Enabled = _s.SnapAreas;
        _headerHeight.Value = Math.Clamp(_s.HeaderHeight, 16, 80);
        _fontSize.Value = (decimal)Math.Clamp(_s.HeaderFontSize, 6f, 30f);
        _font.Text = _s.FontFamily;
        _headerOpacity.Value = Math.Clamp(_s.HeaderOpacity, 0, 255);
        _borderOpacity.Value = Math.Clamp(_s.BorderOpacity, 0, 255);
        _bodyOpacity.Value = Math.Clamp(_s.BodyOpacity, 0, 255);
        _padding.Value = Math.Clamp(_s.Padding, 0, 60);
    }

    private void SaveGeneral()
    {
        _s.StartWithWindows = _startWithWindows.Checked;
        _s.KeepOrganized = _keepOrganized.Checked;
        _s.EnforceIntervalSeconds = (int)_interval.Value;
        _s.RememberManualMoves = _rememberMoves.Checked;
        _s.DisableAutoArrange = _disableAutoArrange.Checked;
        _s.AutoSizeAreas = _autoSize.Checked;
        _s.SortOrder = (IconSortOrder)Math.Max(0, _sort.SelectedIndex);
        _s.ShowAreas = _showAreas.Checked;
        _s.LockAreas = _lockAreas.Checked;
        _s.ShowItemCount = _showCount.Checked;
        _s.SnapAreas = _snap.Checked;
        _s.SnapDistance = (int)_snapDistance.Value;
        _s.HeaderHeight = (int)_headerHeight.Value;
        _s.HeaderFontSize = (float)_fontSize.Value;
        var family = _font.Text.Trim();
        _s.FontFamily = FontFamily.Families.Any(f => f.Name.Equals(family, StringComparison.OrdinalIgnoreCase)) ? family : "Segoe UI";
        _s.HeaderOpacity = _headerOpacity.Value;
        _s.BorderOpacity = _borderOpacity.Value;
        _s.BodyOpacity = _bodyOpacity.Value;
        _s.Padding = (int)_padding.Value;
    }

    // ================================================================== Areas tab

    private TabPage BuildAreasTab()
    {
        var page = new TabPage("Areas") { Padding = new Padding(10) };
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // Left: list and list buttons.
        var left = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3 };
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.Controls.Add(new Label
        {
            Text = "Areas are checked from top to bottom. An icon goes to the first area whose rule matches.",
            AutoSize = true, MaximumSize = new Size(220, 0), Padding = new Padding(0, 0, 0, 6),
        });
        left.Controls.Add(_areaList);
        var add = new Button { Text = "Add", AutoSize = true };
        var remove = new Button { Text = "Remove", AutoSize = true };
        var up = new Button { Text = "Up", AutoSize = true };
        var down = new Button { Text = "Down", AutoSize = true };
        var defaults = new Button { Text = "Restore default areas", AutoSize = true };
        var listButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        listButtons.Controls.AddRange(new Control[] { add, remove, up, down, defaults });
        left.Controls.Add(listButtons);

        add.Click += (_, _) =>
        {
            var basis = SelectedArea?.Bounds ?? new Rectangle(100, 100, 300, 200);
            var area = new AreaConfig
            {
                Title = "New Area",
                Color = unchecked((int)0xFF00897B),
                Bounds = new Rectangle(basis.X + 40, basis.Y + 40, basis.Width, Math.Max(150, basis.Height)),
            };
            int index = Math.Max(0, _areaList.SelectedIndex);
            _s.Areas.Insert(index, area);
            LoadAreaList(index);
            _areaTitle.Focus();
            _areaTitle.SelectAll();
        };
        remove.Click += (_, _) =>
        {
            if (SelectedArea is not { } area) return;
            int index = _areaList.SelectedIndex;
            _s.Areas.Remove(area);
            LoadAreaList(Math.Min(index, _s.Areas.Count - 1));
        };
        up.Click += (_, _) => MoveArea(-1);
        down.Click += (_, _) => MoveArea(+1);
        defaults.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Replace all areas with the default set? Positions will be re-arranged automatically when you apply.",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _s.Areas = AppSettings.DefaultAreas().ToList();
            _s.Overrides.Clear();
            _s.FirstRunDone = false; // forces auto-placement
            LoadAreaList(0);
        };
        _areaList.SelectedIndexChanged += (_, _) => LoadAreaEditor();

        // Right: editor.
        foreach (var k in KindOrder) _areaKinds.Items.Add(ItemAction.KindLabel(k));
        _areaColor.Click += (_, _) =>
        {
            if (SelectedArea is not { } area) return;
            using var dlg = new ColorDialog { Color = Color.FromArgb(area.Color), FullOpen = true };
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                area.Color = Color.FromArgb(255, dlg.Color).ToArgb();
                _areaColor.BackColor = dlg.Color;
                _areaColor.ForeColor = dlg.Color.GetBrightness() > 0.6 ? Color.Black : Color.White;
            }
        };

        var editor = Stack(
            Row(Lbl("Name:"), _areaTitle, _areaEnabled, _areaColor),
            Lbl("Put icons here when clicking them would:"),
            _areaKinds,
            Lbl("…and (optional) the target's file extension is one of, e.g. .pdf, .docx:"),
            _areaExtensions,
            Lbl("…and (optional) it is opened by / is the program, e.g. Word, Chrome, Steam:"),
            _areaOpensWith,
            _areaCatchAll,
            Lbl("Position and size on screen (pixels). Tip: drag an area's header on the desktop to move it."),
            Row(Lbl("X"), _areaX, Lbl("Y"), _areaY, Lbl("Width"), _areaW, Lbl("Height"), _areaH));
        _areaEditor.Controls.Add(editor);

        _areaTitle.TextChanged += (_, _) => { if (!_loading && SelectedArea is { } a) { a.Title = _areaTitle.Text; RefreshListText(); } };
        _areaEnabled.CheckedChanged += (_, _) => { if (!_loading && SelectedArea is { } a) { a.Enabled = _areaEnabled.Checked; RefreshListText(); } };
        _areaKinds.ItemCheck += (_, e) =>
        {
            if (_loading || SelectedArea is not { } a) return;
            var kind = KindOrder[e.Index];
            a.Kinds.Remove(kind);
            if (e.NewValue == CheckState.Checked) a.Kinds.Add(kind);
        };
        _areaExtensions.TextChanged += (_, _) => { if (!_loading && SelectedArea is { } a) a.Extensions = SplitList(_areaExtensions.Text).Select(Organizer.NormalizeExt).ToList(); };
        _areaOpensWith.TextChanged += (_, _) => { if (!_loading && SelectedArea is { } a) a.OpensWith = SplitList(_areaOpensWith.Text).ToList(); };
        _areaCatchAll.CheckedChanged += (_, _) => { if (!_loading && SelectedArea is { } a) a.CatchAll = _areaCatchAll.Checked; };
        foreach (var n in new[] { _areaX, _areaY, _areaW, _areaH })
            n.ValueChanged += (_, _) =>
            {
                if (_loading || SelectedArea is not { } a) return;
                a.Bounds = new Rectangle((int)_areaX.Value, (int)_areaY.Value, (int)_areaW.Value, (int)_areaH.Value);
            };

        split.Controls.Add(left, 0, 0);
        split.Controls.Add(_areaEditor, 1, 0);
        page.Controls.Add(split);
        return page;
    }

    private AreaConfig? SelectedArea =>
        _areaList.SelectedIndex >= 0 && _areaList.SelectedIndex < _s.Areas.Count ? _s.Areas[_areaList.SelectedIndex] : null;

    private void LoadAreaList(int select)
    {
        _loading = true;
        _areaList.Items.Clear();
        foreach (var a in _s.Areas) _areaList.Items.Add(ListText(a));
        _loading = false;
        if (_s.Areas.Count > 0) _areaList.SelectedIndex = Math.Clamp(select, 0, _s.Areas.Count - 1);
        LoadAreaEditor();
    }

    private static string ListText(AreaConfig a) => (a.Enabled ? "" : "(off) ") + a.Title + (a.CatchAll ? "  [catch-all]" : "");

    private void RefreshListText()
    {
        int i = _areaList.SelectedIndex;
        if (i < 0) return;
        _loading = true;
        _areaList.Items[i] = ListText(_s.Areas[i]);
        _loading = false;
    }

    private void MoveArea(int delta)
    {
        int i = _areaList.SelectedIndex;
        int j = i + delta;
        if (i < 0 || j < 0 || j >= _s.Areas.Count) return;
        (_s.Areas[i], _s.Areas[j]) = (_s.Areas[j], _s.Areas[i]);
        LoadAreaList(j);
    }

    private void LoadAreaEditor()
    {
        var a = SelectedArea;
        _areaEditor.Enabled = a != null;
        if (a == null) return;
        _loading = true;
        _areaTitle.Text = a.Title;
        _areaEnabled.Checked = a.Enabled;
        var c = Color.FromArgb(a.Color);
        _areaColor.BackColor = c;
        _areaColor.ForeColor = c.GetBrightness() > 0.6 ? Color.Black : Color.White;
        for (int i = 0; i < KindOrder.Length; i++) _areaKinds.SetItemChecked(i, a.Kinds.Contains(KindOrder[i]));
        _areaExtensions.Text = string.Join(", ", a.Extensions);
        _areaOpensWith.Text = string.Join(", ", a.OpensWith);
        _areaCatchAll.Checked = a.CatchAll;
        _areaX.Value = Math.Clamp(a.X, (int)_areaX.Minimum, (int)_areaX.Maximum);
        _areaY.Value = Math.Clamp(a.Y, (int)_areaY.Minimum, (int)_areaY.Maximum);
        _areaW.Value = Math.Clamp(a.Width, (int)_areaW.Minimum, (int)_areaW.Maximum);
        _areaH.Value = Math.Clamp(a.Height, (int)_areaH.Minimum, (int)_areaH.Maximum);
        _areaH.Enabled = !_autoSize.Checked;
        _loading = false;
    }

    private static IEnumerable<string> SplitList(string text) =>
        text.Split(new[] { ',', ';', ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim()).Where(t => t.Length > 0);

    // ================================================================== Desktop icons tab

    private TabPage BuildIconsTab()
    {
        var page = new TabPage("Desktop icons") { Padding = new Padding(10) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label
        {
            Text = "What clicking each desktop icon does, and the area it is sorted into (using the rules on the Areas tab). " +
                   "Pin an icon to keep it in a specific area regardless of the rules.",
            AutoSize = true, MaximumSize = new Size(780, 0), Padding = new Padding(0, 0, 0, 6),
        });
        _icons.Columns.Add("Icon", 200);
        _icons.Columns.Add("Clicking it…", 200);
        _icons.Columns.Add("Target", 240);
        _icons.Columns.Add("Area", 140);
        layout.Controls.Add(_icons);

        var pin = new Button { Text = "Pin", AutoSize = true };
        var unpin = new Button { Text = "Use rules", AutoSize = true };
        var refresh = new Button { Text = "Refresh", AutoSize = true };
        pin.Click += (_, _) =>
        {
            if (_pinTarget.SelectedItem is not AreaChoice choice) return;
            foreach (ListViewItem lvi in _icons.SelectedItems)
            {
                var key = (string)lvi.Tag!;
                _s.Overrides[key] = choice.Area.Id;
                _overrideEdits[key] = choice.Area.Id;
            }
            RefreshIcons();
        };
        unpin.Click += (_, _) =>
        {
            foreach (ListViewItem lvi in _icons.SelectedItems)
            {
                var key = (string)lvi.Tag!;
                _s.Overrides.Remove(key);
                _overrideEdits[key] = null;
            }
            RefreshIcons();
        };
        refresh.Click += (_, _) => { _org.Organize(); RefreshIcons(); };
        layout.Controls.Add(Row(Lbl("Pin selected icons to:"), _pinTarget, pin, unpin, refresh));
        page.Controls.Add(layout);
        return page;
    }

    private sealed record AreaChoice(AreaConfig Area)
    {
        public override string ToString() => Area.Title;
    }

    private void RefreshIcons()
    {
        _pinTarget.Items.Clear();
        foreach (var a in _s.Areas.Where(a => a.Enabled)) _pinTarget.Items.Add(new AreaChoice(a));
        if (_pinTarget.Items.Count > 0) _pinTarget.SelectedIndex = 0;

        var enabled = _s.Areas.Where(a => a.Enabled).ToList();
        _icons.BeginUpdate();
        _icons.Items.Clear();
        foreach (var ci in _org.LastItems.OrderBy(i => i.Item.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            AreaConfig? area = null;
            bool pinned = false;
            if (_s.Overrides.TryGetValue(ci.Item.Key, out var id))
            {
                area = enabled.FirstOrDefault(a => a.Id == id);
                pinned = area != null;
            }
            area ??= Organizer.MatchArea(ci.Action, enabled);
            var lvi = new ListViewItem(ci.Item.DisplayName) { Tag = ci.Item.Key };
            lvi.SubItems.Add(ci.Action.Describe());
            lvi.SubItems.Add(ci.Action.Target);
            lvi.SubItems.Add(area == null ? "(not managed)" : area.Title + (pinned ? " (pinned)" : ""));
            _icons.Items.Add(lvi);
        }
        _icons.EndUpdate();
    }

    // ================================================================== apply

    private bool ApplyChanges()
    {
        SaveGeneral();
        if (_s.Areas.Count == 0)
        {
            MessageBox.Show(this, "Add at least one area.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        var live = _org.Settings;
        var result = _s.Clone();

        // The user may have dragged areas on the desktop while this window was open: keep those
        // positions unless the numbers were edited here.
        foreach (var a in result.Areas)
        {
            var liveArea = live.Areas.FirstOrDefault(l => l.Id == a.Id);
            if (liveArea != null && _openedBounds.TryGetValue(a.Id, out var opened) && opened == a.Bounds)
                a.Bounds = liveArea.Bounds;
        }
        // Same for icons dragged into other areas meanwhile.
        result.Overrides = new Dictionary<string, string>(live.Overrides, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, areaId) in _overrideEdits)
        {
            if (areaId == null) result.Overrides.Remove(key);
            else result.Overrides[key] = areaId;
        }
        if (_s.Overrides.Count == 0 && _s.FirstRunDone == false) result.Overrides.Clear();
        foreach (var key in result.Overrides.Where(kv => result.Areas.All(a => a.Id != kv.Value)).Select(kv => kv.Key).ToList())
            result.Overrides.Remove(key);

        bool replace = !result.FirstRunDone;
        _org.ApplySettings(result);
        if (replace)
        {
            _org.ResetAreaPositions();
            _org.Settings.FirstRunDone = true;
            _org.Save();
        }

        ReloadFromOrganizer();
        return true;
    }

    private void ReloadFromOrganizer()
    {
        int sel = _areaList.SelectedIndex;
        _s = _org.Settings.Clone();
        _openedBounds.Clear();
        foreach (var a in _s.Areas) _openedBounds[a.Id] = a.Bounds;
        _overrideEdits.Clear();
        LoadGeneral();
        LoadAreaList(Math.Max(0, sel));
        if (_icons.Items.Count > 0) RefreshIcons();
    }

    // ================================================================== helpers

    private static CheckBox Check(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 4, 3, 4) };
    private static NumericUpDown Num(int min, int max) => new() { Minimum = min, Maximum = max, Width = 80 };
    private static TrackBar Track() => new() { Minimum = 0, Maximum = 255, TickFrequency = 32, Width = 240, AutoSize = true };
    private static Label Lbl(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) };

    private static FlowLayoutPanel Stack(params Control[] controls)
    {
        var p = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top,
        };
        p.Controls.AddRange(controls);
        return p;
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var p = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0),
        };
        p.Controls.AddRange(controls);
        return p;
    }

    private static GroupBox Group(string title, Control content)
    {
        var g = new GroupBox
        {
            Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8), Margin = new Padding(0, 0, 0, 8), MinimumSize = new Size(780, 0),
        };
        content.Dock = DockStyle.Fill;
        g.Controls.Add(content);
        return g;
    }
}
