using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Skimmer;

/// <summary>
/// Settings dialog by the brand book ("Окно настроек"): fixed 560 px wide, built on layout panels,
/// groups in the standard order (program-specific, data and cache, updates, appearance),
/// small muted hints under fields, OK / Cancel at the bottom right (Enter / Esc).
/// Theme, accent and density apply immediately and are rolled back on Cancel;
/// the language changes on the next start.
/// The height follows the content but never exceeds the screen's working area: on a short screen
/// (laptop, 125-150 % scaling) the groups scroll while OK / Cancel stay at the bottom.
/// </summary>
sealed class SettingsForm : Form, IThemeAware
{
    const int ContentWidth = 532;   // 560 - 2 x 14 padding
    const int WindowWidth = ContentWidth + 2 * EdgePadding;
    const int EdgePadding = 14;
    const int ScreenMargin = 16;    // minimal gap between the window and the screen edges
    const int InitialHeight = 640;  // replaced by the real height in OnLoad

    readonly Func<IReadOnlyList<CacheRow>, Task> clearCache;
    readonly Func<Task<UpdateInfo>> checkUpdates;
    readonly ThemeSettings originalTheme = ThemeService.Settings;
    readonly ThemeSettingsStore themeStore = new();

    readonly CheckBox chkBg = new();
    readonly ListView lstFolders = new()
    {
        View = View.Details, MultiSelect = false, FullRowSelect = true, HideSelection = false,
        ShowItemToolTips = true, HeaderStyle = ColumnHeaderStyle.Nonclickable,
        BorderStyle = BorderStyle.FixedSingle, Dock = DockStyle.Fill, Height = 122
    };
    readonly CheckBox chkSub = new();
    readonly NumericUpDown numRescan = new();
    readonly NumericUpDown numAge = new();
    readonly NumericUpDown numSize = new();
    readonly Label lblUsed = new();
    readonly CheckBox chkUpd = new();
    readonly CheckBox chkAppend = new();
    readonly CheckBox chkNewCount = new();
    readonly CheckBox chkPosition = new(), chkFolderView = new();
    readonly TextBox archive1 = new(), archive2 = new();
    readonly ComboBox cmbTheme = new();
    readonly ComboBox cmbDensity = new();
    readonly ComboBox cmbLang = new();
    readonly FlowLayoutPanel swatches = new();
    readonly ToolTip tips = new();

    /// <summary>The groups above the buttons; it scrolls when the screen is too short for all of them.</summary>
    readonly TableLayoutPanel content = new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        ColumnCount = 1,
        Padding = new Padding(EdgePadding),
        MinimumSize = new Size(WindowWidth, 0),
        MaximumSize = new Size(WindowWidth, 0),
        Location = Point.Empty
    };

    readonly Panel scroll = new() { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty };

    /// <summary>OK / Cancel: outside the scrolling area, so they stay visible on any screen.</summary>
    readonly FlowLayoutPanel footer = new()
    {
        FlowDirection = FlowDirection.RightToLeft,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Dock = DockStyle.Fill,
        WrapContents = false,
        Margin = Padding.Empty,
        Padding = new Padding(0, 8, EdgePadding, 10)
    };
    Button btnCheck;
    bool loading = true;

    /// <summary>Set when "Check now" found a newer version; the main window then offers it.</summary>
    public UpdateInfo FoundUpdate;

    public SettingsForm(Func<IReadOnlyList<CacheRow>, Task> clearCache, Func<Task<UpdateInfo>> checkUpdates, BackgroundIndexer indexer)
    {
        this.clearCache = clearCache;
        this.checkUpdates = checkUpdates;
        var s = AppSettings.Current;

        Text = Lang.Get("set.title");
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(WindowWidth, InitialHeight);   // fitted to the screen in OnLoad

        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        content.Controls.Add(UiStyle.Label(Lang.Get("set.title"), UiRole.Title));

        // ---------------- 1. program-specific: background indexing
        var gIdx = Section(content, Lang.Get("set.group.indexing"));
        lstFolders.Columns.Add(Lang.Get("cache.path"), 360);
        lstFolders.Columns.Add(Lang.Get("index.mode"), 135);
        lstFolders.Resize += (_, _) => lstFolders.Columns[0].Width = Math.Max(150,
            lstFolders.ClientSize.Width - lstFolders.Columns[1].Width - SystemInformation.VerticalScrollBarWidth - 4);
        foreach (var path in s.IndexFolders) AddIndexRow(path, true);
        foreach (var path in s.OneTimeFolders) AddIndexRow(path, false);
        Span(gIdx, lstFolders);
        ListViewItem Selected() => lstFolders.SelectedItems.Count == 0 ? null : lstFolders.SelectedItems[0];
        var mode = new ComboBox { AccessibleName = Lang.Get("index.mode") };
        Combo(mode, Lang.Get("index.recurring"), Lang.Get("index.once"));
        Field(gIdx, Lang.Get("index.mode"), mode);
        var add = UiStyle.Button(Lang.Get("set.add"), (_, _) => AddFolder());
        var remove = UiStyle.Button(Lang.Get("set.remove"), (_, _) =>
        {
            if (Selected() is not { } item) return;
            int i = item.Index;
            item.Remove();
            if (lstFolders.Items.Count > 0) lstFolders.Items[Math.Min(i, lstFolders.Items.Count - 1)].Selected = true;
        });
        var start = UiStyle.Button(Lang.Get("index.start"));
        var stop = UiStyle.Button(Lang.Get("cache.stop"));
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Fill };
        add.Margin = Padding.Empty;
        actions.Controls.AddRange([add, remove, start, stop]);
        Span(gIdx, actions);
        chkSub.Text = Lang.Get("set.sub");
        chkSub.AutoSize = true;
        chkSub.Checked = s.IndexSubfolders;
        Span(gIdx, chkSub);
        chkBg.Text = Lang.Get("set.bg.enable");
        chkBg.AutoSize = true;
        chkBg.Checked = s.BackgroundIndexing;
        Span(gIdx, chkBg);
        Field(gIdx, Lang.Get("set.rescan"), Num(numRescan, 1, 24 * 60, s.RescanMinutes));
        numRescan.Enabled = chkBg.Checked;
        chkBg.CheckedChanged += (_, _) => numRescan.Enabled = chkBg.Checked;
        Span(gIdx, UiStyle.Hint(Lang.Get("set.bg.hint"), ContentWidth));
        var progress = UiStyle.Hint("", ContentWidth);
        Span(gIdx, progress);
        var poll = new System.Windows.Forms.Timer { Interval = 400 };
        var lastFinished = indexer.Current is { Finished: true } initial ? initial : null;
        void UpdatePass()
        {
            var pass = indexer.Current;
            bool busy = pass is { Finished: false };
            start.Enabled = Selected() != null && !busy;
            stop.Enabled = busy && !pass.Cancelled;
            if (pass == null) return;
            if (pass.Finished && pass != lastFinished)
            {
                lastFinished = pass;
                RefreshSummary();
            }
            string state = pass.Cancelled ? (pass.Finished ? "cache.cancelled" : "index.stopping") :
                pass.Finished ? "cache.done" : "cache.running";
            progress.Text = Lang.Get(state) + " " + Lang.Format("cache.progress", pass.Folders, pass.Made, pass.Failed)
                + Environment.NewLine + pass.Root;
        }
        void UpdateSelection()
        {
            var row = Selected();
            mode.Enabled = remove.Enabled = row != null;
            mode.SelectedIndex = row == null ? -1 : (bool)row.Tag ? 0 : 1;
            UpdatePass();
        }
        lstFolders.SelectedIndexChanged += (_, _) => UpdateSelection();
        start.Click += (_, _) =>
        {
            if (Selected() is { } row) indexer.StartFolder(row.Text, chkSub.Checked);
            UpdatePass();
        };
        stop.Click += (_, _) =>
        {
            if (indexer.Current is { Finished: false } pass) pass.Cancel.Cancel();
            UpdatePass();
        };
        mode.SelectionChangeCommitted += (_, _) =>
        {
            if (Selected() is not { } row) return;
            row.Tag = mode.SelectedIndex == 0;
            row.SubItems[1].Text = mode.SelectedItem.ToString();
        };
        poll.Tick += (_, _) => UpdatePass();
        Shown += (_, _) =>
        {
            if (lstFolders.Items.Count > 0) lstFolders.Items[0].Selected = true;
            UpdateSelection();
            poll.Start();
            RefreshSummary();
        };
        Disposed += (_, _) => { poll.Dispose(); tips.Dispose(); };

        var live = Section(content, Lang.Get("set.live"));
        chkAppend.Text = Lang.Get("set.live.append");
        chkAppend.AutoSize = true;
        chkAppend.Checked = s.AppendNewPhotos;
        Span(live, chkAppend);
        Span(live, UiStyle.Hint(Lang.Get("set.live.hint"), ContentWidth));
        chkNewCount.Text = Lang.Get("set.live.count");
        chkNewCount.AutoSize = true;
        chkNewCount.Checked = s.ShowNewPhotoCount;
        Span(live, chkNewCount);

        var resume = Section(content, Lang.Get("set.resume"));
        chkPosition.Text = Lang.Get("set.position");
        chkPosition.Checked = s.RememberPosition;
        chkPosition.AutoSize = true;
        Span(resume, chkPosition);
        chkFolderView.Text = Lang.Get("set.folderView");
        chkFolderView.Checked = s.FolderView;
        chkFolderView.AutoSize = true;
        Span(resume, chkFolderView);

        var archives = Section(content, Lang.Get("archive.title"));
        void Destination(TextBox box, string shortcut, string path)
        {
            box.Text = path;
            box.Dock = DockStyle.Fill;
            box.AccessibleName = Lang.Format("archive.folder", shortcut);
            var browse = UiStyle.Button(Lang.Get("archive.browse"), (_, _) =>
            {
                using var picker = new FolderBrowserDialog { Description = box.AccessibleName, UseDescriptionForTitle = true };
                if (Directory.Exists(box.Text)) picker.SelectedPath = box.Text;
                if (picker.ShowDialog(this) == DialogResult.OK) box.Text = picker.SelectedPath;
            });
            Span(archives, UiStyle.Label(box.AccessibleName));
            Span(archives, Row(box, browse));
        }
        Destination(archive1, "M", s.Archive1);
        Destination(archive2, "Shift+M", s.Archive2);
        Span(archives, UiStyle.Hint(Lang.Get("archive.hint"), ContentWidth));

        // ---------------- 2. data and cache
        var gData = Section(content, Lang.Get("set.group.data"));
        var lblPath = UiStyle.Role(new Label
        {
            Text = AppPaths.CacheDir,
            AutoSize = true,
            MaximumSize = new Size(ContentWidth - 160, 0),
            Margin = new Padding(0, 6, 0, 0)
        }, UiRole.Mono);
        Field(gData, Lang.Get("set.cache.location"), lblPath);
        lblUsed.AutoSize = true;
        lblUsed.Margin = new Padding(0, 4, 0, 4);
        lblUsed.Text = Lang.Get("cache.reading");
        Span(gData, UiStyle.Role(lblUsed, UiRole.Muted));
        Field(gData, Lang.Get("set.cache.age"), Num(numAge, 1, 3650, s.CacheMaxAgeDays));
        Field(gData, Lang.Get("set.cache.size"), Num(numSize, 64, 1_000_000, s.CacheMaxSizeMB));
        Span(gData, UiStyle.Hint(Lang.Get("set.cache.hint"), ContentWidth));
        var cacheButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        var btnOpen = UiStyle.Button(Lang.Get("set.cache.open"), (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(AppPaths.CacheDir);
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.CacheDir}\"") { UseShellExecute = true });
            }
            catch { }
        });
        btnOpen.Margin = Padding.Empty;
        cacheButtons.Controls.Add(btnOpen);
        cacheButtons.Controls.Add(UiStyle.Button(Lang.Get("cache.manage"), (_, _) =>
        {
            using var manager = new CacheForm(this.clearCache);
            manager.ShowDialog(this);
            RefreshSummary();
        }));
        Span(gData, cacheButtons);

        // ---------------- 3. updates
        var gUpd = Section(content, Lang.Get("set.group.updates"));
        chkUpd.Text = Lang.Get("set.upd.auto");
        chkUpd.AutoSize = true;
        chkUpd.Checked = s.AutoUpdateCheck;
        Span(gUpd, chkUpd);
        btnCheck = UiStyle.Button(Lang.Get("set.upd.check"), (_, _) => OnCheckNow());
        btnCheck.Margin = Padding.Empty;
        var version = UiStyle.Label(Lang.Format("set.upd.version", UpdateService.CurrentText), UiRole.Muted);
        version.Anchor = AnchorStyles.Left;
        version.Margin = new Padding(0, 0, 12, 0);
        var updRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        updRow.Controls.Add(version);
        updRow.Controls.Add(btnCheck);
        Span(gUpd, updRow);
        Span(gUpd, UiStyle.Hint(Lang.Get("set.upd.hint"), ContentWidth));

        // ---------------- 4. appearance: theme, accent, density, language
        var gLook = Section(content, Lang.Get("set.group.appearance"));
        Combo(cmbTheme, Lang.Get(ThemeCatalog.Get(ThemeCatalog.FluentLightId).NameKey),
                        Lang.Get(ThemeCatalog.Get(ThemeCatalog.GraphiteDarkId).NameKey),
                        Lang.Get(ThemeCatalog.SystemNameKey));
        string id = ThemeService.Settings.ThemeId;
        cmbTheme.SelectedIndex = ThemeCatalog.IsSystem(id) ? 2 : ThemeCatalog.Get(id).IsDark ? 1 : 0;
        cmbTheme.SelectedIndexChanged += (_, _) => Preview();
        Field(gLook, Lang.Get("set.theme"), cmbTheme);

        swatches.AutoSize = true;
        swatches.WrapContents = false;
        swatches.Margin = new Padding(0, 4, 0, 4);
        AddSwatch(null, Lang.Get("theme.accent.default"));
        foreach (var opt in ThemeCatalog.AccentOptions) AddSwatch(ThemeService.ToHex(opt.Color), Lang.Get(opt.NameKey));
        Field(gLook, Lang.Get("set.accent"), swatches);

        Combo(cmbDensity, Lang.Get("density.compact") + " (24 px)", Lang.Get("density.normal") + " (28 px)", Lang.Get("density.spacious") + " (32 px)");
        cmbDensity.SelectedIndex = (int)ThemeService.Settings.Density;
        cmbDensity.SelectedIndexChanged += (_, _) => Preview();
        Field(gLook, Lang.Get("set.density"), cmbDensity);
        Span(gLook, UiStyle.Hint(Lang.Get("set.theme.hint"), ContentWidth));

        Combo(cmbLang, Lang.Get("set.lang.auto"), Lang.Get("lang.ru"), Lang.Get("lang.en"));
        cmbLang.SelectedIndex = s.Language == "ru" ? 1 : s.Language == "en" ? 2 : 0;
        Field(gLook, Lang.Get("set.lang"), cmbLang);
        Span(gLook, UiStyle.Hint(Lang.Get("set.lang.hint"), ContentWidth));

        // ---------------- OK / Cancel (bottom right, always visible)
        var ok = UiStyle.Button(Lang.Get("ok"), (_, _) => Apply(), primary: true);
        ok.DialogResult = DialogResult.OK;
        var cancel = UiStyle.Button(Lang.Get("cancel"));
        cancel.DialogResult = DialogResult.Cancel;
        footer.Controls.Add(cancel);
        footer.Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = cancel;

        // groups scroll, buttons are pinned below them
        scroll.Controls.Add(content);
        var shell = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        shell.Controls.Add(scroll, 0, 0);
        shell.Controls.Add(footer, 0, 1);

        Controls.Add(shell);
        loading = false;
        UiStyle.Attach(this);

        MouseWheel += ScrollGroups;
        HookWheel(this);
    }

    // ------------------------------------------------------------ size on this screen

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);   // the DPI scaling of the controls has already been applied
        var work = Screen.FromControl(Owner ?? this).WorkingArea;
        FitToWorkingArea(work);
        // CenterParent used the initial 640 px client height. Recenter the
        // final outer window, including caption, borders and scrollbar gutter.
        var anchor = Owner is { WindowState: FormWindowState.Normal } ? Owner.Bounds : work;
        Location = DialogLocation(work, Size, LogicalToDeviceUnits(ScreenMargin), anchor);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (!Visible || !IsHandleCreated) return;
        // WinForms applies the suggested bounds after this event. Keep the
        // user's new position, correcting only edges that would be off-screen.
        BeginInvoke(() =>
        {
            if (IsDisposed || !Visible) return;
            var work = Screen.FromControl(this).WorkingArea;
            var position = Location;
            FitToWorkingArea(work);
            Location = DialogLocation(work, Size, LogicalToDeviceUnits(ScreenMargin), new Rectangle(position, Size));
        });
    }

    internal static Point DialogLocation(Rectangle work, Size size, int margin, Rectangle anchor)
    {
        static int Place(int start, int available, int length, int pad, int desired)
        {
            int room = Math.Max(0, available - length);
            pad = Math.Min(pad, room / 2);
            return Math.Clamp(desired, start + pad, start + room - pad);
        }
        return new Point(
            Place(work.Left, work.Width, size.Width, margin, anchor.Left + (anchor.Width - size.Width) / 2),
            Place(work.Top, work.Height, size.Height, margin, anchor.Top + (anchor.Height - size.Height) / 2));
    }

    /// <summary>
    /// The panel scrolls on the wheel only when it has the focus, and the pointer usually rests on
    /// a label or a group. Fields that use the wheel themselves (list, numbers, list boxes) are skipped.
    /// </summary>
    void HookWheel(Control root)
    {
        foreach (Control c in root.Controls)
        {
            if (c is ListBox or ListView or NumericUpDown or ComboBox or TextBoxBase) continue;
            c.MouseWheel += ScrollGroups;
            HookWheel(c);
        }
    }

    void ScrollGroups(object sender, MouseEventArgs e)
    {
        if (e.Delta == 0 || !scroll.VerticalScroll.Visible) return;
        Point pos = scroll.AutoScrollPosition;
        int max = Math.Max(0, scroll.VerticalScroll.Maximum - scroll.VerticalScroll.LargeChange + 1);
        int y = Math.Clamp(-pos.Y - e.Delta, 0, max);
        scroll.AutoScrollPosition = new Point(-pos.X, y);
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
    }

    /// <summary>
    /// Window height follows the content, but never exceeds the screen's working area: on a short
    /// screen the groups scroll and OK / Cancel stay at the bottom. The dialog keeps the brand-book
    /// width plus a gutter for the scrollbar, so the groups are not squeezed by it.
    /// </summary>
    internal void FitToWorkingArea(Rectangle workingArea)
    {
        int margin = LogicalToDeviceUnits(ScreenMargin);
        int frameW = Math.Max(0, Width - ClientSize.Width);
        int frameH = Math.Max(0, Height - ClientSize.Height);
        int maxW = Math.Max(1, workingArea.Width - frameW - 2 * margin);
        int maxH = Math.Max(1, workingArea.Height - frameH - 2 * margin);

        content.PerformLayout();
        Size groups = content.GetPreferredSize(new Size(LogicalToDeviceUnits(WindowWidth), 0));
        int buttons = footer.GetPreferredSize(new Size(groups.Width, 0)).Height;

        int width = Math.Min(groups.Width, maxW);
        int height = Math.Min(groups.Height + buttons, maxH);
        ClientSize = new Size(width, height);
        scroll.PerformLayout();

        // the vertical scrollbar takes width from the viewport: give it its own gutter instead
        bool needsScroll = groups.Height + buttons > height || scroll.VerticalScroll.Visible;
        int gutter = needsScroll ? SystemInformation.VerticalScrollBarWidth : 0;
        if (width + gutter > maxW) gutter = 0;   // there is no room for the gutter: the groups scroll sideways
        if (gutter > 0)
        {
            ClientSize = new Size(width + gutter, height);
            scroll.PerformLayout();
        }
        footer.Padding = new Padding(0, footer.Padding.Top, LogicalToDeviceUnits(EdgePadding) + gutter, footer.Padding.Bottom);
    }

    // ------------------------------------------------------------ layout helpers

    /// <summary>A group: accent subtitle and a two-column table (label | field). Groups are 10 px apart.</summary>
    static TableLayoutPanel Section(TableLayoutPanel root, string title)
    {
        var t = UiStyle.Label(title, UiRole.GroupTitle);
        t.Margin = new Padding(0, root.Controls.Count > 1 ? 10 : 6, 0, 4);
        root.Controls.Add(t);

        var g = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.Controls.Add(g);
        return g;
    }

    static void Field(TableLayoutPanel g, string label, Control field)
    {
        var l = UiStyle.Label(label);
        l.Anchor = AnchorStyles.Left;
        l.Margin = new Padding(0, 4, 12, 4);
        field.Anchor = AnchorStyles.Left;
        if (field.Margin == Padding.Empty || field.Margin == new Padding(3)) field.Margin = new Padding(0, 4, 0, 4);
        int r = g.RowCount++;
        g.Controls.Add(l, 0, r);
        g.Controls.Add(field, 1, r);
    }

    static void Span(TableLayoutPanel g, Control c)
    {
        int r = g.RowCount++;
        if (c.Margin == new Padding(3)) c.Margin = new Padding(0, 4, 0, 4);
        g.Controls.Add(c, 0, r);
        g.SetColumnSpan(c, 2);
    }

    static TableLayoutPanel Row(Control fill, Control right)
    {
        var t = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fill.Margin = Padding.Empty;
        t.Controls.Add(fill, 0, 0);
        t.Controls.Add(right, 1, 0);
        return t;
    }

    static NumericUpDown Num(NumericUpDown n, int min, int max, int value)
    {
        n.Minimum = min;
        n.Maximum = max;
        n.Value = Math.Clamp(value, min, max);
        n.Width = 90;
        n.BorderStyle = BorderStyle.FixedSingle;
        return n;
    }

    static void Combo(ComboBox c, params string[] items)
    {
        c.DropDownStyle = ComboBoxStyle.DropDownList;
        c.FlatStyle = FlatStyle.Flat;
        c.Width = 220;
        c.Items.AddRange(items);
    }

    // ------------------------------------------------------------ accent swatches

    void AddSwatch(string hex, string name)
    {
        var b = new Button
        {
            Size = new Size(26, 26),
            Margin = new Padding(0, 0, 6, 0),
            FlatStyle = FlatStyle.Flat,
            UseVisualStyleBackColor = false,
            Tag = hex ?? "",
            TabStop = true,
            AccessibleName = name
        };
        tips.SetToolTip(b, name);
        b.Click += (_, _) =>
        {
            selectedAccent = hex;
            Preview();
        };
        swatches.Controls.Add(b);
    }

    string selectedAccent = ThemeService.Settings.AccentColor;

    /// <summary>Swatches show the accent as it will look in the current theme (already adjusted for contrast).</summary>
    void PaintSwatches()
    {
        var p = ThemeService.Palette;
        foreach (Button b in swatches.Controls)
        {
            string hex = (string)b.Tag;
            Color c = hex.Length == 0
                ? ThemeService.Current.DefaultAccent
                : ThemeService.ResolveAccent(ThemeService.Current, hex);
            bool selected = string.IsNullOrEmpty(selectedAccent)
                ? hex.Length == 0
                : string.Equals(hex, selectedAccent, StringComparison.OrdinalIgnoreCase);
            b.BackColor = c;
            b.FlatAppearance.MouseOverBackColor = c;
            b.FlatAppearance.MouseDownBackColor = c;
            b.FlatAppearance.BorderColor = selected ? p.Fore : p.Border;
            b.FlatAppearance.BorderSize = selected ? 2 : 1;
            b.Text = "";
        }
    }

    public void ApplyTheme() => PaintSwatches();

    // ------------------------------------------------------------ live theme preview

    ThemeSettings Chosen() => ThemeService.Settings with
    {
        ThemeId = cmbTheme.SelectedIndex switch
        {
            1 => ThemeCatalog.GraphiteDarkId,
            2 => ThemeCatalog.SystemId,
            _ => ThemeCatalog.FluentLightId
        },
        AccentColor = string.IsNullOrEmpty(selectedAccent) ? null : selectedAccent,
        Density = (ThemeDensity)Math.Clamp(cmbDensity.SelectedIndex, 0, 2)
    };

    void Preview()
    {
        if (loading) return;
        ThemeService.Apply(Chosen());
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (DialogResult != DialogResult.OK) ThemeService.Apply(originalTheme);   // Cancel / Esc / ×: roll back the preview
        base.OnFormClosed(e);
    }

    // ------------------------------------------------------------ actions

    void AddFolder()
    {
        using var dlg = new FolderBrowserDialog { Description = Lang.Get("set.folderdlg"), UseDescriptionForTitle = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var row = AddIndexRow(dlg.SelectedPath, false);
        if (row == null) return;
        row.Selected = row.Focused = true;
        row.EnsureVisible();
        lstFolders.Focus();
    }

    ListViewItem AddIndexRow(string path, bool recurring)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        foreach (ListViewItem row in lstFolders.Items)
            if (string.Equals(Path.TrimEndingDirectorySeparator(row.Text), Path.TrimEndingDirectorySeparator(path),
                StringComparison.OrdinalIgnoreCase)) return row;
        return lstFolders.Items.Add(new ListViewItem(new[] { path, Lang.Get(recurring ? "index.recurring" : "index.once") })
            { Tag = recurring, ToolTipText = path });
    }

    async void OnCheckNow()
    {
        btnCheck.Enabled = false;
        try
        {
            var info = await checkUpdates();
            if (IsDisposed) return;
            if (info == null)
            {
                MessageBox.Show(this, Lang.Format("upd.uptodate", UpdateService.CurrentText), Lang.Get("app.title"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                Apply();
                FoundUpdate = info;
                DialogResult = DialogResult.OK;
            }
        }
        catch (Exception ex)
        {
            // a manual check reports errors; the automatic one stays silent
            if (!IsDisposed)
                MessageBox.Show(this, Lang.Format("upd.checkfail", ex.Message), Lang.Get("app.title"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            if (!IsDisposed) btnCheck.Enabled = true;
        }
    }

    int summaryTicket;
    async void RefreshSummary()
    {
        int ticket = ++summaryTicket;
        try
        {
            var rows = await Task.Run(() => CacheCatalog.Read(AppPaths.CacheDir, default));
            if (!IsDisposed && ticket == summaryTicket) lblUsed.Text = CacheForm.Summary(rows);
        }
        catch (Exception ex) { if (!IsDisposed) lblUsed.Text = ex.Message; }
    }

    void Apply()
    {
        var s = AppSettings.Current;
        s.BackgroundIndexing = chkBg.Checked;
        s.AppendNewPhotos = chkAppend.Checked;
        s.ShowNewPhotoCount = chkNewCount.Checked;
        s.RememberPosition = chkPosition.Checked;
        s.FolderView = chkFolderView.Checked;
        s.Archive1 = archive1.Text.Trim().Trim('"');
        s.Archive2 = archive2.Text.Trim().Trim('"');
        s.AutoUpdateCheck = chkUpd.Checked;
        s.IndexSubfolders = chkSub.Checked;
        s.RescanMinutes = (int)numRescan.Value;
        s.CacheMaxAgeDays = (int)numAge.Value;
        s.CacheMaxSizeMB = (int)numSize.Value;
        s.Language = cmbLang.SelectedIndex == 1 ? "ru" : cmbLang.SelectedIndex == 2 ? "en" : "auto";
        var rows = lstFolders.Items.Cast<ListViewItem>();
        s.IndexFolders = rows.Where(row => (bool)row.Tag).Select(row => row.Text).ToList();
        s.OneTimeFolders = rows.Where(row => !(bool)row.Tag).Select(row => row.Text).ToList();
        s.Save();

        var theme = Chosen();
        ThemeService.Apply(theme);
        themeStore.Save(theme);
    }
}
