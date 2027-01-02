namespace Skimmer;

/// <summary>
/// Walks the folders chosen in Settings and builds their thumbnail cache while the app is running.
/// One low-priority thread; steps aside whenever the folder the user is looking at is still busy.
/// </summary>
sealed class BackgroundIndexer
{
    readonly Func<bool> activeFolderBusy;
    readonly ManualResetEventSlim wake = new(false);
    readonly Thread thread;
    volatile bool stop;
    volatile bool restart;
    volatile ArchivePass manual;
    ArchivePass running;
    bool Interrupted => stop || (running != null ? running.Cancelled : restart);
    public ArchivePass Manual => manual;

    public sealed class ArchivePass(string root)
    {
        public readonly string Root = root;
        public readonly CancellationTokenSource Cancel = new();
        public bool Cancelled => Cancel.IsCancellationRequested;
        public volatile int Folders, Made, Failed;
        public volatile bool Finished;
    }

    public void Prepare(string folder)
    {
        if (manual is { Finished: false }) return;
        manual = new ArchivePass(folder);
        Reconfigure();
    }

    public volatile string CurrentFolder = "";
    public volatile bool Active;
    public long ThumbsMade;

    public BackgroundIndexer(Func<bool> activeFolderBusy)
    {
        this.activeFolderBusy = activeFolderBusy;
        thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "Skimmer-indexer" };
    }

    public void Start() => thread.Start();

    /// <summary>Settings changed: begin a fresh pass.</summary>
    public void Reconfigure()
    {
        restart = true;
        wake.Set();
    }

    public void Stop()
    {
        stop = true;
        manual?.Cancel.Cancel();
        wake.Set();
        try { thread.Join(3000); } catch { }
    }

    void Run()
    {
        while (!stop)
        {
            restart = false;
            wake.Reset();
            if (manual is { Finished: false } pass)
            {
                RunOnce(pass);
                CacheCleaner.Clean(AppSettings.Current);
                continue;
            }
            var s = AppSettings.Current;
            var roots = s.IndexFolders.ToArray();

            if (s.BackgroundIndexing && roots.Length > 0)
            {
                foreach (var root in roots)
                {
                    if (stop || restart) break;
                    try { ScanRoot(root, s.IndexSubfolders); } catch { }
                }
                CacheCleaner.Clean(s);
            }
            Active = false;
            CurrentFolder = "";

            if (stop) break;
            if (restart) continue;

            int minutes = s.BackgroundIndexing && roots.Length > 0 ? Math.Clamp(s.RescanMinutes, 1, 24 * 60) : 1;
            wake.Wait(TimeSpan.FromMinutes(minutes));
        }
    }

    internal void RunOnce(ArchivePass pass)
    {
        running = pass;
        try { ScanRoot(pass.Root, true); }
        catch (OperationCanceledException) { }
        catch { pass.Failed++; }
        finally
        {
            Active = false;
            CurrentFolder = "";
            running = null;
            pass.Finished = true;
        }
    }

    void ScanRoot(string root, bool recurse)
    {
        if (Interrupted) return;
        if (!Directory.Exists(root)) { if (running != null) running.Failed++; return; }
        var stack = new Stack<string>();
        stack.Push(root);
        var dirOpts = new EnumerationOptions
        {
            IgnoreInaccessible = running == null,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System
        };

        while (stack.Count > 0 && !Interrupted)
        {
            string dir = stack.Pop();
            CurrentFolder = dir;
            try { IndexFolder(dir); }
            catch (OperationCanceledException) { return; }
            catch { if (running != null) running.Failed++; }
            if (running != null && !Interrupted) running.Folders++;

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
            catch { if (running != null) running.Failed++; }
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

        var files = FolderSession.ListFiles(dir, running?.Cancel.Token ?? default, running != null);
        if (files.Length == 0) return;

        var store = StoreManager.Acquire(dir);
        try
        {
            StoreManager.TryCompact(store, files);

            foreach (var f in files)
            {
                if (Interrupted) break;
                WaitWhileUserBusy();
                if (Interrupted) break;
                if (store.Has(f.Name, f.Mtime, f.Size)) continue;

                Active = true;
                CurrentFolder = dir;

                try
                {
                    var data = ImageLoader.CreateThumbJpeg(f.FullPath);
                    if (store.Put(f.Name, f.Mtime, f.Size, data))
                    {
                        Interlocked.Increment(ref ThumbsMade);
                        if (running != null) running.Made++;
                    }
                }
                catch { if (running != null) running.Failed++; }
            }
            store.Flush();
        }
        finally
        {
            StoreManager.Release(store);
        }
    }
}
