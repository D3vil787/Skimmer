using Xunit;

namespace Skimmer.Tests;

public sealed class CacheTests : IDisposable
{
    readonly DirectoryInfo root = Directory.CreateTempSubdirectory("SkimmerCacheTest-");
    string Cache => Path.Combine(root.FullName, "cache");
    public void Dispose() => root.Delete(true);

    string Add(string name, int count = 1)
    {
        string folder = root.CreateSubdirectory(name).FullName;
        using var store = new FolderStore(folder, Cache);
        for (int i = 0; i < count; i++)
        {
            string file = Path.Combine(folder, i + ".jpg");
            File.WriteAllText(file, "image");
            store.Put(Path.GetFileName(file), File.GetLastWriteTimeUtc(file).Ticks, 5, [(byte)i]);
        }
        return folder;
    }

    [Fact]
    public void ScanCountsUniqueEntriesWithoutRefreshingAgeAndPruneKeepsCurrentBytes()
    {
        string folder = Add("camera", 4);
        using (var store = new FolderStore(folder, Cache)) store.Put("1.jpg", 123, 5, [99]);
        string index = Directory.GetFiles(Cache, "*.idx").Single();
        var used = DateTime.UtcNow.AddDays(-5);
        File.SetLastWriteTimeUtc(index, used);
        File.Delete(Path.Combine(folder, "0.jpg"));
        File.AppendAllText(Path.Combine(folder, "2.jpg"), "new");
        var row = Assert.Single(CacheCatalog.Read(Cache, default));
        Assert.Equal(folder, row.Folder);
        Assert.Equal(4, row.Count);
        Assert.Equal(used, File.GetLastWriteTimeUtc(index));
        var result = CacheCatalog.Clean(Cache, [row], true, default);
        var next = Assert.Single(CacheCatalog.Read(Cache, default));
        Assert.Equal(1, next.Count);
        Assert.Equal(row.Bytes - next.Bytes, result.Freed);
        Assert.True(result.Freed > 0);
        Assert.Equal(used, next.Used);
        using var opened = new FolderStore(folder, Cache);
        Assert.True(opened.TryGet("3.jpg", File.GetLastWriteTimeUtc(Path.Combine(folder, "3.jpg")).Ticks, 5, out var data));
        Assert.Equal(new byte[] { 3 }, data);
        Assert.Equal("imagenew", File.ReadAllText(Path.Combine(folder, "2.jpg")));
    }

    [Fact]
    public void OneTimePassReusesThumbnailsWithoutMergingFoldersAndHonoursCancellation()
    {
        string folder = root.CreateSubdirectory("archive").FullName;
        string sub = Directory.CreateDirectory(Path.Combine(folder, "sub")).FullName;
        try
        {
            using var picture = new Bitmap(40, 30);
            foreach (var dir in new[] { folder, sub })
                picture.Save(Path.Combine(dir, "photo.png"), System.Drawing.Imaging.ImageFormat.Png);
            var indexer = new BackgroundIndexer(() => false);
            var cancelled = new BackgroundIndexer.ArchivePass(folder);
            cancelled.Cancel.Cancel();
            indexer.RunOnce(cancelled);
            Assert.True(cancelled.Finished);
            Assert.Equal(0, cancelled.Made);
            foreach (int expected in new[] { 2, 0 })
            {
                var pass = new BackgroundIndexer.ArchivePass(folder);
                indexer.RunOnce(pass);
                Assert.True(pass.Finished);
                Assert.Equal(2, pass.Folders);
                Assert.Equal(expected, pass.Made);
                Assert.Equal(0, pass.Failed);
            }
            var session = FolderSession.Open(folder, 0, false, default);
            try
            {
                Assert.Single(session.Files);
                Assert.Single(session.Folders);
                Assert.Equal(0, session.MissingAtOpen);
            }
            finally { session.DisposeSync(); }
        }
        finally
        {
            foreach (var dir in new[] { folder, sub })
                foreach (var ext in new[] { ".idx", ".dat" })
                    File.Delete(Path.Combine(AppPaths.CacheDir, FolderStore.KeyFor(dir) + ext));
        }
    }

    [Fact]
    public void InvalidCacheIsReportedAndSkippedByPrune()
    {
        Add("damaged");
        File.WriteAllText(Directory.GetFiles(Cache, "*.idx").Single(), "broken cache");
        var rows = CacheCatalog.Read(Cache, default);
        Assert.Null(Assert.Single(rows).Folder);
        Assert.Equal(1, CacheCatalog.Clean(Cache, rows, true, default).Skipped);
        Assert.Equal(1, CacheCatalog.Clean(Cache, rows, false, default).Processed);
    }

    [Fact]
    public void UnavailableFolderAndCancelledCleanupKeepCache()
    {
        string folder = Add("offline");
        Directory.Move(folder, folder + "-other");
        var rows = CacheCatalog.Read(Cache, default);
        Assert.Equal(1, CacheCatalog.Clean(Cache, rows, true, default).Skipped);
        Assert.Equal(0, CacheCatalog.Clean(Cache, rows, false, new CancellationToken(true)).Processed);
        Assert.Equal(rows.Single(), CacheCatalog.Read(Cache, default).Single());
    }

    [Fact]
    public void ClearSelectedAndClearAllOnlyAffectManagedFiles()
    {
        var a = Add("a");
        var b = Add("b");
        foreach (string name in new[] { "note.tmp", "photo.jpg", "other.dat", "other.idx" })
            File.WriteAllText(Path.Combine(Cache, name), "keep");
        var rows = CacheCatalog.Read(Cache, default);
        Assert.Equal(2, rows.Count);
        var selected = rows.Single(r => r.Folder == a);
        Assert.Equal(selected.Bytes, CacheCatalog.Clean(Cache, [selected], false, default).Freed);
        Assert.Equal(b, Assert.Single(CacheCatalog.Read(Cache, default)).Folder);
        CacheCatalog.Clean(Cache, CacheCatalog.Read(Cache, default), false, default);
        Assert.Empty(CacheCatalog.Read(Cache, default));
        Assert.Equal(4, Directory.GetFiles(Cache).Length);
        Assert.True(File.Exists(Path.Combine(a, "0.jpg")));
        Assert.True(File.Exists(Path.Combine(b, "0.jpg")));
    }

    [Fact]
    public void AutomaticLimitEvictsOldestClosedFoldersAndPreservesUnknownFiles()
    {
        string old = Add("old"), recent = Add("recent");
        string expired = Add("expired");
        foreach (var dir in new[] { old, recent, expired })
        {
            string prefix = Path.Combine(Cache, FolderStore.KeyFor(dir));
            using var data = File.OpenWrite(prefix + ".dat");
            data.SetLength(34L << 20);
            File.SetLastWriteTimeUtc(prefix + ".idx", DateTime.UtcNow.AddDays(dir == expired ? -40 : dir == old ? -5 : -1));
        }
        File.WriteAllText(Path.Combine(Cache, "other.tmp"), "keep");
        CacheCleaner.Clean(new AppSettings { CacheMaxSizeMB = 64, CacheMaxAgeDays = 30 }, Cache);
        Assert.Equal(recent, Assert.Single(CacheCatalog.Read(Cache, default)).Folder);
        Assert.True(File.Exists(Path.Combine(Cache, "other.tmp")));
    }

    [Fact]
    public void MaintenanceDoesNotRaceAnOpenFolderOrAnotherCleanup()
    {
        string folder = Add("active");
        var row = Assert.Single(CacheCatalog.Read(Cache, default));
        var store = StoreManager.Acquire(folder);
        try { Assert.Equal(1, CacheCatalog.Clean(Cache, [row], false, default).Skipped); }
        finally { StoreManager.Release(store); }
        Assert.True(StoreManager.Exclusive(row.Key, () =>
            Assert.Equal(1, CacheCatalog.Clean(Cache, [row], false, default).Skipped)));
        Assert.Equal(row, Assert.Single(CacheCatalog.Read(Cache, default)));
        Assert.Equal(1, CacheCatalog.Clean(Cache, [row], false, default).Processed);
        File.Delete(Path.Combine(AppPaths.CacheDir, row.Key + ".dat"));
    }
}
