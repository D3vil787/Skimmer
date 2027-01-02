namespace Skimmer;

sealed class CacheForm : Form
{
    readonly Func<IReadOnlyList<CacheRow>, Task> release;
    readonly ListView list = new()
    {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false,
        VirtualMode = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true
    };
    readonly Label summary = UiStyle.Label("", UiRole.GroupTitle);
    readonly Label status = UiStyle.Label("", UiRole.Muted);
    readonly FlowLayoutPanel actions = new() { AutoSize = true, Dock = DockStyle.Fill };
    readonly Button selected, close;
    List<CacheRow> rows = new();
    CancellationTokenSource operation;

    public CacheForm(Func<IReadOnlyList<CacheRow>, Task> release)
    {
        this.release = release;
        Text = Lang.Get("cache.manage");
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(860, 520);
        MinimumSize = new Size(580, 360);
        ShowInTaskbar = false;
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(14), RowCount = 6 };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 6; i++)
            body.RowStyles.Add(i == 2 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        body.Controls.Add(summary);
        body.Controls.Add(UiStyle.Hint(AppPaths.CacheDir, 800));
        list.Columns.Add(Lang.Get("cache.path"), 400);
        list.Columns.Add(Lang.Get("cache.thumbs"), 100, HorizontalAlignment.Right);
        list.Columns.Add(Lang.Get("cache.bytes"), 110, HorizontalAlignment.Right);
        list.Columns.Add(Lang.Get("cache.used"), 170, HorizontalAlignment.Right);
        list.Resize += (_, _) => list.Columns[0].Width = Math.Max(180,
            list.ClientSize.Width - list.Columns.Cast<ColumnHeader>().Skip(1).Sum(c => c.Width) - SystemInformation.VerticalScrollBarWidth - 4);
        list.RetrieveVirtualItem += (_, e) =>
        {
            var row = rows[e.ItemIndex];
            string path = row.Folder ?? Lang.Format("cache.unknown", row.Key);
            e.Item = new ListViewItem(new[] { path, row.Count.ToString("N0"), Fmt.Size(row.Bytes),
                row.Used.ToLocalTime().ToString("g") }) { ToolTipText = path };
        };
        body.Controls.Add(list);
        body.Controls.Add(UiStyle.Hint(Lang.Get("cache.hint"), 800));
        body.Controls.Add(status);
        var footer = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, AutoSize = true };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        selected = UiStyle.Button(Lang.Get("cache.selected"), (_, _) =>
            Run(list.SelectedIndices.Cast<int>().Select(i => rows[i]).ToList()));
        list.SelectedIndexChanged += (_, _) => selected.Enabled = list.SelectedIndices.Count > 0;
        actions.Controls.AddRange([UiStyle.Button(Lang.Get("cache.refresh"), (_, _) => Run()), selected,
            UiStyle.Button(Lang.Get("cache.stale"), (_, _) => Run(rows, true)),
            UiStyle.Button(Lang.Get("cache.all"), (_, _) => Run(rows))]);
        close = UiStyle.Button(Lang.Get("cache.close"), (_, _) => Close());
        CancelButton = close;
        footer.Controls.Add(actions);
        footer.Controls.Add(close);
        body.Controls.Add(footer);
        Controls.Add(body);
        UiStyle.Attach(this);
        Shown += (_, _) => Run();
        FormClosing += (_, e) =>
        {
            if (operation == null) return;
            operation.Cancel();
            e.Cancel = true;
        };
    }

    internal static string Summary(List<CacheRow> items) => Lang.Format("cache.summary",
        Fmt.Size(items.Sum(r => r.Bytes)), items.Sum(r => (long)r.Count).ToString("N0"), items.Count);

    async void Run(List<CacheRow> targets = null, bool stale = false)
    {
        if (operation != null || targets?.Count == 0) return;
        if (targets != null)
        {
            string description = targets == rows ? Lang.Get("cache.allFolders") :
                targets.Count == 1 ? targets[0].Folder ?? targets[0].Key : Lang.Format("cache.nFolders", targets.Count);
            if (MessageBox.Show(this, Lang.Format(stale ? "cache.confirmStale" : "cache.confirm", description), Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        }
        operation = new();
        var ct = operation.Token;
        actions.Enabled = list.Enabled = false;
        close.Text = Lang.Get("cancel");
        status.Text = Lang.Get(targets == null ? "cache.reading" : "cache.cleaning");
        try
        {
            string message = "";
            if (targets != null)
            {
                await release(targets);
                var result = await Task.Run(() => CacheCatalog.Clean(AppPaths.CacheDir, targets, stale, ct));
                message = Lang.Format("cache.result", result.Processed, result.Skipped, Fmt.Size(result.Freed));
            }
            var next = await Task.Run(() => CacheCatalog.Read(AppPaths.CacheDir, ct));
            list.SelectedIndices.Clear();
            list.VirtualListSize = 0;
            rows = next;
            list.VirtualListSize = rows.Count;
            summary.Text = Summary(rows);
            status.Text = message;
        }
        catch (OperationCanceledException) { status.Text = Lang.Get("cache.cancelled"); }
        catch (Exception ex) { status.Text = ex.Message; }
        finally
        {
            operation.Dispose();
            operation = null;
            actions.Enabled = list.Enabled = true;
            selected.Enabled = list.SelectedIndices.Count > 0;
            close.Text = Lang.Get("cache.close");
        }
    }
}
