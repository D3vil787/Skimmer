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
    const int MinWindowWidth = 320;
    const int MinWindowHeight = 240;
    const int InitialHeight = 640;  // replaced by the real height in OnLoad

    readonly Func<IReadOnlyList<CacheRow>, Task> clearCache;
    readonly Func<Task<UpdateInfo>> checkUpdates;
    readonly ThemeSettings originalTheme = ThemeService.Settings;
    readonly ThemeSettingsStore themeStore = new();

    readonly CheckBox chkBg = new();
    readonly ListBox lstFolders = new();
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
        chkBg.Text = Lang.Get("set.bg.enable");
        chkBg.AutoSize = true;
        chkBg.Checked = s.BackgroundIndexing;
        Span(gIdx, chkBg);

        lstFolders.Height = 96;
        lstFolders.Dock = DockStyle.Fill;
        lstFolders.BorderStyle = BorderStyle.FixedSingle;
        lstFolders.IntegralHeight = false;
        foreach (var f in s.IndexFolders) lstFolders.Items.Add(f);
        var folderButtons = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        var btnAdd = UiStyle.Button(Lang.Get("set.add"), (_, _) => AddFolder());
        var btnRemove = UiStyle.Button(Lang.Get("set.remove"), (_, _) =>
        {
            if (lstFolders.SelectedIndex >= 0) lstFolders.Items.RemoveAt(lstFolders.SelectedIndex);
        });
        btnAdd.Margin = new Padding(8, 0, 0, 8);
        btnRemove.Margin = new Padding(8, 0, 0, 0);
        folderButtons.Controls.AddRange(new Control[] { btnAdd, btnRemove });
        var folderRow = Row(lstFolders, folderButtons);
        Span(gIdx, folderRow);

        chkSub.Text = Lang.Get("set.sub");
        chkSub.AutoSize = true;
        chkSub.Checked = s.IndexSubfolders;
        Span(gIdx, chkSub);
        Field(gIdx, Lang.Get("set.rescan"), Num(numRescan, 1, 24 * 60, s.RescanMinutes));
        Span(gIdx, UiStyle.Hint(Lang.Get("set.bg.hint"), ContentWidth));
        var prepare = UiStyle.Button(Lang.Get("cache.prepare"), (_, _) =>
        {
            using var picker = new FolderBrowserDialog { Description = Lang.Get("cache.prepare"), UseDescriptionForTitle = true };
            if (lstFolders.SelectedItem is string root) picker.SelectedPath = root;
            if (picker.ShowDialog(this) == DialogResult.OK) indexer.Prepare(picker.SelectedPath);
        });
        var stop = UiStyle.Button(Lang.Get("cache.stop"), (_, _) => indexer.Manual?.Cancel.Cancel());
        var passButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        passButtons.Controls.AddRange([prepare, stop]);
        Span(gIdx, passButtons);
        var progress = UiStyle.Hint(Lang.Get("cache.prepareHint"), ContentWidth);
        Span(gIdx, progress);
        var poll = new System.Windows.Forms.Timer { Interval = 400 };
        var lastFinished = indexer.Manual is { Finished: true } initial ? initial : null;
        void UpdatePass()
        {
            var pass = indexer.Manual;
            prepare.Enabled = pass == null || pass.Finished;
            stop.Enabled = !prepare.Enabled && !pass.Cancelled;
            if (pass == null) return;
            if (pass.Finished && pass != lastFinished)
            {
                lastFinished = pass;
                RefreshSummary();
            }
            string state = pass.Cancelled ? "cache.cancelled" : pass.Finished ? "cache.done" : "cache.running";
            progress.Text = Lang.Get(state) + " " + Lang.Format("cache.progress", pass.Folders, pass.Made, pass.Failed)
                + Environment.NewLine + pass.Root;
        }
        poll.Tick += (_, _) => UpdatePass();
        Shown += (_, _) => { UpdatePass(); poll.Start(); RefreshSummary(); };
        Disposed += (_, _) => poll.Dispose();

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
        FitToWorkingArea(Screen.FromControl(Owner ?? this).WorkingArea);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        // the suggested rectangle is already on the monitor the dialog is moving to
        FitToWorkingArea(Screen.FromRectangle(e.SuggestedRectangle).WorkingArea);
    }

    /// <summary>
    /// The panel scrolls on the wheel only when it has the focus, and the pointer usually rests on
    /// a label or a group. Fields that use the wheel themselves (list, numbers, list boxes) are skipped.
    /// </summary>
    void HookWheel(Control root)
    {
        foreach (Control c in root.Controls)
        {
            if (c is ListBox or NumericUpDown or ComboBox or TextBoxBase) continue;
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
        int maxW = Math.Max(LogicalToDeviceUnits(MinWindowWidth), workingArea.Width - frameW - 2 * margin);
        int maxH = Math.Max(LogicalToDeviceUnits(MinWindowHeight), workingArea.Height - frameH - 2 * margin);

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
        string p = dlg.SelectedPath;
        foreach (var it in lstFolders.Items)
            if (string.Equals((string)it, p, StringComparison.OrdinalIgnoreCase)) return;
        lstFolders.Items.Add(p);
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
        s.IndexFolders = lstFolders.Items.Cast<string>().ToList();
        s.Save();

        var theme = Chosen();
        ThemeService.Apply(theme);
        themeStore.Save(theme);
    }
}
