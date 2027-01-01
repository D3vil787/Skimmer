namespace Skimmer;

sealed partial class MainForm
{
    bool fullGrid, previousTreeHidden, previousBanner;
    Rectangle previousBounds;
    FormWindowState previousState;
    string search = "";

    void RememberFolder()
    {
        if (session == null) return;
        var s = AppSettings.Current;
        history.Remember(session.Path, s.RememberPosition ? grid.CapturePosition() : null,
            s.FolderView ? new ViewOptions(cmbSort.SelectedIndex, descending, trk.Value) : null);
        history.Save();
    }

    void ApplyView(ViewOptions options)
    {
        applyingView = true;
        try
        {
            cmbSort.SelectedIndex = Math.Clamp(options.Sort, 0, 2);
            descending = options.Descending;
            btnDesc.Text = descending ? "▼" : "▲";
            trk.Value = Math.Clamp(options.Size, trk.Minimum, trk.Maximum);
        }
        finally { applyingView = false; }
    }

    void ToggleFullGrid()
    {
        var screen = Screen.FromControl(this);
        var position = grid.CapturePosition();
        SuspendLayout();
        try
        {
            if (!fullGrid)
            {
                previousState = WindowState;
                previousBounds = previousState == FormWindowState.Normal ? Bounds : RestoreBounds;
                previousTreeHidden = split.Panel1Collapsed;
                previousBanner = banner.Visible;
                fullGrid = true;
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.None;
                toolbar.Visible = status.Visible = banner.Visible = false;
                split.Panel1Collapsed = true;
                Bounds = screen.Bounds;
            }
            else
            {
                fullGrid = false;
                FormBorderStyle = FormBorderStyle.Sizable;
                Bounds = previousBounds;
                split.Panel1Collapsed = previousTreeHidden;
                toolbar.Visible = status.Visible = true;
                banner.Visible = previousBanner;
                WindowState = previousState;
            }
        }
        finally { ResumeLayout(true); }
        grid.RestorePosition(position, false);
        grid.Focus();
    }

    bool HandleBrowserKey(Keys key, bool repeat)
    {
        if (key == Keys.F11 || (fullGrid && key == Keys.Escape))
        {
            if (!repeat) ToggleFullGrid();
            return true;
        }
        if (key == Keys.Tab && !fullGrid && (grid.ContainsFocus || tree.ContainsFocus))
        {
            if (!repeat)
            {
                var position = grid.CapturePosition();
                split.Panel1Collapsed = !split.Panel1Collapsed;
                grid.RestorePosition(position, false);
                grid.Focus();
            }
            return true;
        }
        if (session == null || gridOperation || viewerOpen) return false;
        if (key is Keys.F3 or (Keys.Control | Keys.G))
        {
            if (repeat) return true;
            gridOperation = true;
            try
            {
                if (key == Keys.F3)
                {
                    int match = -1;
                    var query = PhotoNavigation.Prompt(this, "nav.search", search, value =>
                    {
                        for (int i = 1; i <= session.ItemCount; i++)
                        {
                            int g = (grid.FocusedIndex + i) % session.ItemCount;
                            if (!session.ItemName(g).Contains(value, StringComparison.OrdinalIgnoreCase)) continue;
                            match = g;
                            return true;
                        }
                        return false;
                    });
                    if (query != null) { search = query; grid.SelectIndex(match); }
                }
                else
                {
                    int file = PhotoNavigation.Jump(this, session.Files, session.FileIndex(grid.FocusedIndex));
                    if (file >= 0) grid.SelectIndex(session.GridIndexOfFile(file));
                }
            }
            finally { gridOperation = false; grid.Focus(); }
            return true;
        }
        // Do not redirect clipboard operations from text fields or the folder tree.
        if (!grid.ContainsFocus) return false;
        if (key is not (Keys.F2 or Keys.M or (Keys.Shift | Keys.M) or (Keys.Control | Keys.C)
            or (Keys.Control | Keys.X) or (Keys.Control | Keys.V) or (Keys.Control | Keys.I)
            or (Keys.Control | Keys.Shift | Keys.C))) return false;
        if (repeat) return true;
        gridOperation = true;
        try
        {
            switch (key)
            {
                case Keys.Control | Keys.I: grid.InvertSelection(); break;
                case Keys.Control | Keys.Shift | Keys.C: CopyPaths(); break;
                case Keys.Control | Keys.C:
                case Keys.Control | Keys.X:
                    ShellOps.ToClipboard(SelectedPaths().ToArray(), key == (Keys.Control | Keys.X));
                    break;
                case Keys.Control | Keys.V:
                    ShellOps.Paste(this, session.Path);
                    RequestRescan();
                    break;
                case Keys.F2:
                    if (grid.SelectedCount == 1 && !session.IsFolder(grid.SelectedIndices[0]))
                    {
                        var file = session.Files[session.FileIndex(grid.SelectedIndices[0])];
                        if (ShellOps.Rename(this, file)) RequestRescan();
                    }
                    break;
                default:
                    var selected = grid.SelectedIndices.Where(g => !session.IsFolder(g))
                        .Select(g => session.Files[session.FileIndex(g)]).ToArray();
                    if (selected.Length > 0)
                    {
                        ShellOps.Archive(this, selected, key.HasFlag(Keys.Shift));
                        RequestRescan();
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            RequestRescan();
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { gridOperation = false; }
        return true;
    }
}
