using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Skimmer;

/// <summary>
/// Full-screen viewer. A cached thumbnail is shown instantly as a placeholder, the real
/// picture (decoded to screen size) replaces it as soon as it is ready, and the neighbours
/// are pre-decoded in the direction of travel so that paging feels immediate.
/// Keys: Right/Down/PageDown/Space = next, Left/Up/PageUp/Backspace = previous,
/// Home/End, Z = 100%, I = info bar, Del = to Recycle Bin, Shift+Del = delete permanently,
/// Esc/Enter/double click = close.
/// </summary>
sealed partial class ViewerForm : Form
{
    const int CacheSize = 9;
    const int PrefetchAhead = 3;
    const int PrefetchBehind = 1;

    FolderSession session;
    Dictionary<int, LoadedImage> cache = new();
    readonly Dictionary<FileEntry, int> loading = new();
    readonly HashSet<int> failed = new();
    readonly HashSet<int> removed = new();   // deleted while the viewer was open
    readonly Rectangle screen;

    int index;
    int direction = 1;
    Bitmap preview;
    int previewIndex = -1;

    double zoom; // 0 = fit; otherwise original-pixel scale
    readonly bool quick;
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);
    LoadedImage full;
    int fullIndex = -1;
    readonly SemaphoreSlim zoomGate = new(1);
    int zoomRequest;
    double panX, panY;
    Point dragStart;
    bool dragging;
    double dragPanX, dragPanY;

    bool overlay;
    volatile bool closing;

    public int CurrentIndex => index;
    public bool AnyDeleted => removed.Count > 0;
    public bool FileOperation { get; private set; }
    public event Action RefreshRequested;
    public int NewCount;

    public ViewerForm(FolderSession session, int startIndex, Screen onScreen, bool quick = false)
    {
        this.quick = quick;
        if (quick) Opacity = 0;
        this.session = session;
        screen = onScreen.Bounds;
        index = Math.Clamp(startIndex, 0, session.Files.Length - 1);
        overlay = AppSettings.Current.ShowOverlay;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = screen;
        BackColor = ViewerColors.Back;
        ShowInTaskbar = false;
        KeyPreview = true;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        Text = Lang.Get("app.title");
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (quick && GetAsyncKeyState((int)Keys.Space) >= 0) { Close(); return; }
        Activate();
        if (quick)
        {
            FillSlots();
            StartAnimation();
        }
        else ShowImage(index, force: true);
    }

    // ------------------------------------------------------------ navigation

    public void SwapSession(FolderSession next, FolderChanges changes)
    {
        if (closing) return;
        var previous = session;
        int current = changes.Map(index);
        int Valid(int old)
        {
            int j = changes.Map(old);
            return j >= 0 && !removed.Contains(old) && previous.Files[old].SameVersion(next.Files[j]) ? j : -1;
        }

        var retained = new Dictionary<int, LoadedImage>();
        foreach (var (old, image) in cache)
        {
            int j = Valid(old);
            if (j >= 0) retained[j] = image;
            else image.Bmp.Dispose();
        }
        cache = retained;
        foreach (var (file, old) in loading.ToArray())
        {
            int j = Valid(old);
            loading[file] = j >= 0 && file.FullPath == next.Files[j].FullPath ? j : -1;
        }
        bool unchanged = Valid(index) >= 0;
        bool renamed = current >= 0 && previous.Files[index].FullPath != next.Files[current].FullPath;
        session = next;
        failed.Clear();
        removed.Clear();
        if (next.Files.Length == 0) { closing = true; Close(); return; }
        if (!unchanged)
        {
            ShowImage(current >= 0 ? current : changes.Neighbour(index, next.Files.Length), force: true);
            return;
        }

        index = current;
        if (preview != null) previewIndex = index;
        if (full != null) fullIndex = index;
        if (renamed && targetZoom > 0 && full == null) LoadZoom();
        FillSlots();
        Invalidate();
    }

    void ShowImage(int i, bool force = false)
    {
        i = Math.Clamp(i, 0, session.Files.Length - 1);
        if (i == index && !force) return;

        if (!force) direction = i >= index ? 1 : -1;
        index = i;
        zoom = targetZoom = 0;
        wheel.Reset();
        zooming = false;
        dragging = false;
        zoomRequest++;
        panX = panY = 0;
        DisposeFull();

        DisposePreview();
        FillSlots();
        if (quick && reveal < 1) StartAnimation();
        if (!cache.ContainsKey(i))
        {
            preview = session.LoadThumbBitmap(i);
            previewIndex = preview != null ? i : -1;
        }

        Invalidate();
    }

    // Rebuild priorities on every navigation/completion. Never queue stale
    // prefetch work, and leave one of three decoders available for navigation.
    void FillSlots()
    {
        if (closing) return;
        if (loading.Count < 3) RequestLoad(index);
        int limit = loading.ContainsValue(index) ? 3 : 2;
        for (int k = 1; k <= PrefetchAhead && loading.Count < limit; k++)
            RequestLoad(index + direction * k);
        for (int k = 1; k <= PrefetchBehind && loading.Count < limit; k++)
            RequestLoad(index - direction * k);
    }

    async void RequestLoad(int i)
    {
        if (i < 0 || i >= session.Files.Length) return;
        if (cache.ContainsKey(i) || loading.ContainsValue(i) || failed.Contains(i) || removed.Contains(i)) return;
        var file = session.Files[i];
        if (!loading.TryAdd(file, i)) return;
        string path = file.FullPath;
        int w = screen.Width, h = screen.Height;

        LoadedImage img = null;
        try { img = await Task.Run(() => ImageLoader.LoadFull(path, w, h)); }
        catch { }
        loading.Remove(file, out int destination);
        if (destination < 0) img?.Bmp.Dispose();
        else OnLoaded(destination, img);
        FillSlots();
    }

    void OnLoaded(int i, LoadedImage img)
    {
        if (closing || removed.Contains(i)) { img?.Bmp.Dispose(); return; }
        if (quick && i == index && reveal < 1) StartAnimation();

        if (img == null)
        {
            failed.Add(i);
            if (i == index) Invalidate();
            return;
        }

        cache[i] = img;
        TrimCache();
        if (i == index)
        {
            DisposePreview();
            Invalidate();
        }
    }

    void TrimCache()
    {
        while (cache.Count > CacheSize)
        {
            int victim = cache.Keys.OrderByDescending(k => Math.Abs(k - index)).First();
            if (victim == index) break;
            cache[victim].Bmp.Dispose();
            cache.Remove(victim);
        }
    }

    void DisposePreview()
    {
        preview?.Dispose();
        preview = null;
        previewIndex = -1;
    }

    void DisposeFull()
    {
        full?.Bmp.Dispose();
        full = null;
        fullIndex = -1;
    }

    /// <summary>Next index in the given direction that was not deleted, or -1.</summary>
    int Step(int from, int dir)
    {
        for (int j = from + dir; j >= 0 && j < session.Files.Length; j += dir)
            if (!removed.Contains(j)) return j;
        return -1;
    }

    void Go(int from, int dir)
    {
        int j = Step(from, dir);
        if (j >= 0) ShowImage(j);
    }

    void DeleteCurrent(bool permanent)
    {
        var file = session.Files[index];
        string path = file.FullPath;
        FileOperation = true;
        try
        {
            if (!ShellOps.Delete(this, new[] { path }, permanent, () =>
            {
                if (file.MatchesDisk()) return true;
                MessageBox.Show(this, Lang.Get("viewer.changed"), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                RefreshRequested?.Invoke();
                return false;
            })) return;
        }
        finally { FileOperation = false; }
        if (File.Exists(path)) return;   // cancelled or failed

        AdvanceAfterRemoval();
    }

    void AdvanceAfterRemoval()
    {
        removed.Add(index);
        RefreshRequested?.Invoke();
        if (cache.Remove(index, out var li)) li.Bmp.Dispose();
        DisposePreview();
        DisposeFull();

        int dir = direction >= 0 ? 1 : -1;
        int j = Step(index, dir);
        if (j < 0) j = Step(index, -dir);
        if (j < 0) { Close(); return; }
        ShowImage(j);
    }

    // ------------------------------------------------------------ zoom 100%

    void ToggleZoom()
    {
        if (targetZoom == 1) { Fit(); return; }
        bool load = targetZoom == 0 && full == null;
        AnimateZoom(1, 0, 0);
        if (load) LoadZoom();
    }

    void Fit()
    {
        zoomRequest++;
        AnimateZoom(0, 0, 0);
        dragging = false;
    }

    internal static double AnchorPan(double pan, double cursorFromCenter, double ratio, double scaledSize, int view)
    {
        double bound = Math.Max(0, (scaledSize - view) / 2);
        return Math.Clamp(cursorFromCenter - (cursorFromCenter - pan) * ratio, -bound, bound);
    }

    void ZoomAt(Point point, int delta)
    {
        var picture = full ?? cache.GetValueOrDefault(index);
        if (picture == null || delta == 0) return;
        int w = ClientSize.Width, h = ClientSize.Height;
        double fit = FitScale(picture);
        double old = zoom > 0 ? zoom : fit;
        if (old > 8 && delta > 0 && !wheel.Active) return;
        double basis = targetZoom > 0 ? targetZoom : fit;
        bool continuing = wheel.Active;
        double target = wheel.Push(old, basis, Math.Min(1, fit), delta);
        if (target == basis && (continuing || !zooming)) return;
        bool fitting = Math.Abs(target - fit) < 1e-10;
        bool start = !fitting && targetZoom == 0 && full == null;
        if (fitting) zoomRequest++;
        AnimateZoom(fitting ? 0 : target,
            AnchorPan(panX, point.X - w / 2.0, target / old, picture.OrigW * target, w),
            AnchorPan(panY, point.Y - h / 2.0, target / old, picture.OrigH * target, h), fromWheel: true);
        if (start) LoadZoom();
    }

    async void LoadZoom()
    {
        int request = ++zoomRequest;
        string path = session.Files[index].FullPath;
        LoadedImage img = null;
        await zoomGate.WaitAsync();
        try
        {
            if (closing || request != zoomRequest) return;
            img = await Task.Run(() => ImageLoader.LoadFull(path, 0, 0));
        }
        catch { }
        finally { zoomGate.Release(); }
        if (closing || request != zoomRequest) { img?.Bmp.Dispose(); return; }
        DisposeFull();
        full = img;
        fullIndex = img != null ? index : -1;
        if (img == null) Fit();
        Invalidate();
    }

    // ------------------------------------------------------------ painting

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ViewerColors.Back);
        PaintPhoto(g);
    }

    bool PaintPhoto(Graphics g)
    {
        int ow = 0, oh = 0;
        bool shown = false;

        // Resample the screen copy during motion. Uploading a freshly decoded
        // camera original mid-flight would block presentation for several frames.
        var scaled = animating && !useOriginal ? cache.GetValueOrDefault(index) ?? full : full ?? cache.GetValueOrDefault(index);
        if (zoom > 0 && scaled != null)
        {
            var bmp = scaled.Bmp;
            ow = scaled.OrigW; oh = scaled.OrigH;
            float width = (float)(ow * zoom), height = (float)(oh * zoom);
            double maxX = Math.Max(0, (width - ClientSize.Width) / 2);
            double maxY = Math.Max(0, (height - ClientSize.Height) / 2);
            panX = Math.Clamp(panX, -maxX, maxX);
            panY = Math.Clamp(panY, -maxY, maxY);
            DrawFrame(g, bmp, new RectangleF((ClientSize.Width - width) / 2 + (float)panX,
                (ClientSize.Height - height) / 2 + (float)panY, width, height), zoom >= 1);
            shown = true;
        }
        else if (cache.TryGetValue(index, out var li))
        {
            DrawFit(g, li.Bmp);
            ow = li.OrigW; oh = li.OrigH;
            shown = true;
        }
        else if (preview != null && previewIndex == index)
        {
            DrawFit(g, preview);
            shown = true;
        }

        if (g == null) return shown;
        if (!shown && failed.Contains(index))
        {
            TextRenderer.DrawText(g, Lang.Get("viewer.error"), UiTheme.Subtitle, ClientRectangle, ViewerColors.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        if (overlay && (!quick || reveal == 1)) DrawOverlay(g, ow, oh);
        return shown;
    }

    void DrawFit(Graphics g, Bitmap bmp)
    {
        float k = Math.Min((float)ClientSize.Width / bmp.Width, (float)ClientSize.Height / bmp.Height);
        int w = Math.Max(1, (int)Math.Round(bmp.Width * k));
        int h = Math.Max(1, (int)Math.Round(bmp.Height * k));
        DrawFrame(g, bmp, new RectangleF((ClientSize.Width - w) / 2, (ClientSize.Height - h) / 2, w, h),
            Math.Abs(k - 1f) < 0.02f);
    }

    string OverlayText(int ow, int oh)
    {
        var f = session.Files[index];
        string dims = ow > 0 ? $"   {ow}×{oh}" : "";
        int pos = index + 1 - removed.Count(r => r < index);
        int total = session.Files.Length - removed.Count;
        string text = $"{pos} / {total}   {f.Name}{dims}   {Fmt.Size(f.Size)}   {Fmt.Date(f.Modified)}";
        if (zoom > 0) text += $"   {zoom * 100:0}%";
        if (NewCount > 0) text += "   " + Lang.Format("status.new", NewCount);
        return text;
    }

    Bitmap MotionOverlay()
    {
        var image = full ?? cache.GetValueOrDefault(index);
        string text = OverlayText(image?.OrigW ?? 0, image?.OrigH ?? 0);
        var font = UiTheme.Default;
        var bar = new Bitmap(ClientSize.Width, font.Height + 14, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bar);
        g.Clear(ViewerColors.InfoBar);
        using var brush = new SolidBrush(ViewerColors.InfoText);
        g.DrawString(text, font, brush, 14, 7, StringFormat.GenericTypographic);
        return bar;
    }

    void DrawOverlay(Graphics g, int ow, int oh)
    {
        string text = OverlayText(ow, oh);
        var font = UiTheme.Default;
        var size = TextRenderer.MeasureText(g, text, font);
        var bar = new Rectangle(0, ClientSize.Height - size.Height - 14, ClientSize.Width, size.Height + 14);
        using var br = new SolidBrush(ViewerColors.InfoBar);
        g.FillRectangle(br, bar);
        TextRenderer.DrawText(g, text, font, new Rectangle(bar.X + 14, bar.Y, bar.Width - 28, bar.Height), ViewerColors.InfoText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    // ------------------------------------------------------------ input

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if ((keyData & Keys.KeyCode) == Keys.Delete && (FileOperation || ShellOps.IgnoreDelete(msg))) return true;
        if (quick && keyData == Keys.Space && retracting) { SetRetracting(false); return true; }
        if (quick && keyData is not (Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Escape)) return true;
        if (keyData is Keys.M or (Keys.Shift | Keys.M) or Keys.F2 or (Keys.Control | Keys.G)
            or (Keys.Control | Keys.C) or (Keys.Control | Keys.X) or (Keys.Control | Keys.Shift | Keys.C))
        {
            if ((msg.LParam.ToInt64() & (1L << 30)) == 0 && !FileOperation) FileCommand(keyData);
            return true;
        }
        switch (keyData)
        {
            case Keys.Right: case Keys.Down: case Keys.PageDown: case Keys.Space:
                Go(index, 1); return true;
            case Keys.Left: case Keys.Up: case Keys.PageUp: case Keys.Back:
                Go(index, -1); return true;
            case Keys.Home: Go(-1, 1); return true;
            case Keys.End: Go(session.Files.Length, -1); return true;
            case Keys.Delete: DeleteCurrent(false); return true;
            case Keys.Apps:
            case Keys.Shift | Keys.F10:
                ShowShellMenu(PointToScreen(new Point(ClientSize.Width / 2, ClientSize.Height / 2)));
                return true;
            case Keys.Shift | Keys.Delete: DeleteCurrent(true); return true;
            case Keys.Z: ToggleZoom(); return true;
            case Keys.I:
                overlay = !overlay;
                AppSettings.Current.ShowOverlay = overlay;
                Invalidate();
                return true;
            case Keys.Escape: case Keys.Enter:
                Close(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void FileCommand(Keys key)
    {
        FileOperation = true;
        try
        {
            var file = session.Files[index];
            switch (key)
            {
                case Keys.Control | Keys.G:
                    var available = Enumerable.Range(0, session.Files.Length).Where(i => !removed.Contains(i)).ToArray();
                    var files = removed.Count == 0 ? session.Files : available.Select(i => session.Files[i]).ToArray();
                    int pos = PhotoNavigation.Jump(this, files, Array.IndexOf(available, index));
                    if (pos >= 0) ShowImage(available[pos]);
                    break;
                case Keys.Control | Keys.Shift | Keys.C: Clipboard.SetText(file.FullPath); break;
                case Keys.Control | Keys.C:
                case Keys.Control | Keys.X: ShellOps.ToClipboard([file.FullPath], key == (Keys.Control | Keys.X)); break;
                case Keys.F2:
                    if (ShellOps.Rename(this, file)) RefreshRequested?.Invoke();
                    break;
                default:
                    if (ShellOps.Archive(this, [file], key.HasFlag(Keys.Shift)) && !File.Exists(file.FullPath))
                        AdvanceAfterRemoval();
                    else RefreshRequested?.Invoke();
                    break;
            }
        }
        catch (Exception ex)
        {
            RefreshRequested?.Invoke();
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { FileOperation = false; }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (quick && e.KeyCode == Keys.Space) SetRetracting(true);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (quick && !closing && IsHandleCreated) BeginInvoke(() => { if (!closing) Close(); });
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if ((ModifierKeys & Keys.Control) != 0) { ZoomAt(e.Location, e.Delta); return; }
        if (e.Delta > 0) Go(index, -1);
        else if (e.Delta < 0) Go(index, 1);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left) Close();
    }

    /// <summary>Right click: the Explorer menu for the photo on screen (Open with, Print, Properties...).</summary>
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        dragging = false;
        if (quick || e.Button != MouseButtons.Right) return;
        ShowShellMenu(PointToScreen(e.Location));
    }

    void ShowShellMenu(Point screen)
    {
        if (index < 0 || index >= session.Files.Length || removed.Contains(index)) return;
        string path = session.Files[index].FullPath;
        var own = new List<ShellContextMenu.Item>
        {
            new(Lang.Get("viewer.close"), Close, Bold: true),
            new(Lang.Get("ctx.copypath"), () => { try { Clipboard.SetText(path); } catch { } }),
        };
        FileOperation = true;
        try { ShellContextMenu.Show(this, new[] { path }, screen, own); }
        finally { FileOperation = false; }
        // A rename and a deletion both remove the original path. Let the
        // watcher resolve the operation before deciding whether to move.
        if (!closing && !File.Exists(path)) RefreshRequested?.Invoke();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool ValidateRect(IntPtr hwnd, IntPtr rect);

    protected override void WndProc(ref Message m)
    {
        // Present directly to the HWND during motion, bypassing the full-size
        // WinForms software back buffer. PrintWindow still uses OnPaint.
        if (m.Msg == 0x000F && animating && gpu != null && !closing)
        {
            try
            {
                if (PaintPhoto(null) && ValidateRect(m.HWnd, IntPtr.Zero)) return;
            }
            catch (Exception)
            {
                // Device lost, unsupported texture size or a remote session.
                gpu.Dispose();
                gpu = null;
                software = true;
            }
        }
        if (ShellContextMenu.HandleMenuMessage(ref m)) return;
        base.WndProc(ref m);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Middle) { ToggleZoom(); return; }
        if (e.Button == MouseButtons.Left && zoom > 0)
        {
            wheel.Reset();
            zooming = false;
            targetZoom = zoom;
            dragging = true;
            dragStart = e.Location;
            dragPanX = panX;
            dragPanY = panY;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!dragging) return;
        panX = dragPanX + e.X - dragStart.X;
        panY = dragPanY + e.Y - dragStart.Y;
        Invalidate();
    }


    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        closing = true;
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            closing = true;
            foreach (var li in cache.Values) li.Bmp.Dispose();
            cache.Clear();
            DisposePreview();
            DisposeFull();
        }
        base.Dispose(disposing);
    }
}

/// <summary>
/// The full-screen viewer stays black in both themes: a photo is judged against a neutral dark surround.
/// Not in BRANDBOOK.md yet - proposed as an addition ("Полноэкранный просмотр"); kept in one place until agreed.
/// </summary>
static class ViewerColors
{
    public static readonly Color Back = Color.Black;
    public static readonly Color InfoBar = Color.FromArgb(150, 0, 0, 0);
    public static readonly Color InfoText = ColorTranslator.FromHtml("#E6E6E6");
    public static readonly Color Muted = ColorTranslator.FromHtml("#8791A3");   // Graphite Dark "muted"
}
