namespace Skimmer;

/// <summary>
/// Walks the folders chosen in Settings and builds their thumbnail cache while the app is running.
/// One low-priority thread; steps aside whenever the folder the user is looking at is still busy.
/// </summary>
sealed class BackgroundIndexer
{
    readonly Func<bool> activeFolderBusy;
    readonly AppSettings settings;
    readonly Action afterBatch;
    readonly AutoResetEvent wake = new(false);
    readonly object gate = new();
    readonly Thread thread;
    volatile bool stop;
    bool restart = true;
    volatile ArchivePass current;
    ArchivePass running;
    bool Interrupted => stop || running.Cancelled;
    public ArchivePass Current => current;

    public sealed class ArchivePass(string root, bool recurse = true, bool scheduled = false)
    {
        public readonly string Root = root;
        public readonly bool Recurse = recurse;
        public readonly bool Scheduled = scheduled;
        public readonly CancellationTokenSource Cancel = new();
        public bool Cancelled => Cancel.IsCancellationRequested;
        public volatile int Folders, Made, Failed;
        public volatile bool Finished;
    }

    public bool StartFolder(string folder, bool recurse)
    {
        lock (gate)
        {
            if (stop || current is { Finished: false }) return false;
            current = new ArchivePass(folder, recurse);
            wake.Set();
            return true;
        }
    }

    public volatile string CurrentFolder = "";
    public long ThumbsMade;

    public BackgroundIndexer(Func<bool> activeFolderBusy, AppSettings settings = null, Action afterBatch = null)
    {
        this.activeFolderBusy = activeFolderBusy;
        this.settings = settings ?? AppSettings.Current;
        this.afterBatch = afterBatch ?? (() => CacheCleaner.Clean(this.settings));
        thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "Skimmer-indexer" };
    }

    public void Start() => thread.Start();

    /// <summary>Settings changed: begin a fresh pass.</summary>
    public void Reconfigure()
    {
        lock (gate)
        {
            restart = true;
            if (current is { Scheduled: true, Finished: false }) current.Cancel.Cancel();
            wake.Set();
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            stop = true;
            current?.Cancel.Cancel();
            wake.Set();
        }
        try { thread.Join(3000); } catch { }
    }

    void Run()
    {
        var queue = new Queue<string>();
        long nextScan = 0;
        while (!stop)
        {
            ArchivePass pass;
            int wait;
            var s = settings;
            lock (gate)
            {
                if (stop) return;
                if (restart)
                {
                    queue.Clear();
                    nextScan = 0;
                    restart = false;
                }
                // An explicit run takes priority without changing the schedule.
                pass = current is { Finished: false } ? current : null;
                if (pass == null && s.BackgroundIndexing)
                {
                    if (queue.Count == 0 && Environment.TickCount64 >= nextScan)
                        foreach (string root in s.IndexFolders) queue.Enqueue(root);
                    if (queue.TryDequeue(out var rootPath))
                        current = pass = new ArchivePass(rootPath, s.IndexSubfolders, scheduled: true);
                }
                wait = !s.BackgroundIndexing || s.IndexFolders.Count == 0
                    ? Timeout.Infinite : (int)Math.Clamp(nextScan - Environment.TickCount64, 0, int.MaxValue);
            }
            if (pass == null)
            {
                wake.WaitOne(wait);
                continue;
            }
            RunOnce(pass);
            if (pass.Scheduled)
            {
                if (pass.Cancelled) queue.Clear();
                if (queue.Count == 0)
                    nextScan = Environment.TickCount64 + Math.Clamp(s.RescanMinutes, 1, 24 * 60) * 60000L;
            }
            if (!stop && queue.Count == 0) afterBatch();
        }
    }

    internal void RunOnce(ArchivePass pass)
    {
        running = pass;
        try { ScanRoot(pass.Root, pass.Recurse); }
        catch (OperationCanceledException) { }
        catch { pass.Failed++; }
        finally
        {
            CurrentFolder = "";
            running = null;
            pass.Finished = true;
        }
    }

    void ScanRoot(string root, bool recurse)
    {
        if (Interrupted) return;
        if (!Directory.Exists(root)) { running.Failed++; return; }
        var stack = new Stack<string>();
        stack.Push(root);
        var dirOpts = new EnumerationOptions
        {
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System
        };

        while (stack.Count > 0 && !Interrupted)
        {
            string dir = stack.Pop();
            CurrentFolder = dir;
            try { IndexFolder(dir); }
            catch (OperationCanceledException) { return; }
            catch { running.Failed++; }
            if (!Interrupted) running.Folders++;

            if (!recurse || Interrupted) continue;
            try
            {
                foreach (var sub in new DirectoryInfo(dir).EnumerateDirectories("*", dirOpts))
                {
                    if (Interrupted) return;
                    // skip junctions / symlinks to avoid loops
                    if ((sub.Attributes & FileAttributes.ReparsePoint) != 0 && sub.LinkTarget != null) continue;
                    stack.Push(sub.FullName);
                }
            }
            catch { running.Failed++; }
        }
    }

    void WaitWhileUserBusy()
    {
        while (!Interrupted && activeFolderBusy())
            Thread.Sleep(250);
    }

    void IndexFolder(string dir)
    {
        WaitWhileUserBusy();
        if (Interrupted) return;

        var files = FolderSession.ListFiles(dir, running.Cancel.Token, strict: true);
        if (files.Length == 0) return;

        var store = StoreManager.Acquire(dir);
        try
        {
            if (!store.Writable) { running.Failed++; return; }
            StoreManager.TryCompact(store, files);

            foreach (var f in files)
            {
                if (Interrupted || !store.Writable) break;
                WaitWhileUserBusy();
                if (Interrupted) break;
                if (store.Has(f.Name, f.Mtime, f.Size)) continue;

                try
                {
                    var data = ImageLoader.CreateThumbJpeg(f.FullPath);
                    if (store.Put(f.Name, f.Mtime, f.Size, data))
                    {
                        Interlocked.Increment(ref ThumbsMade);
                        running.Made++;
                    }
                }
                catch { running.Failed++; }
            }
            store.Flush();
        }
        finally
        {
            StoreManager.Release(store);
        }
    }
}
