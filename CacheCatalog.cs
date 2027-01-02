namespace Skimmer;

sealed record CacheRow(string Key, string Folder, int Count, long Bytes, DateTime Used);
readonly record struct CleanupResult(int Processed, int Skipped, long Freed);

static class CacheCatalog
{
    public static List<CacheRow> Read(string dir, CancellationToken ct)
    {
        var rows = new List<CacheRow>();
        if (!Directory.Exists(dir)) return rows;
        StoreManager.FlushOpen();
        var groups = new DirectoryInfo(dir).EnumerateFiles().Where(f => CacheCleaner.Owned(f.Name))
            .GroupBy(f => f.Name[..16]);
        foreach (var group in groups)
        {
            ct.ThrowIfCancellationRequested();
            string folder = null;
            int count = 0;
            var index = group.FirstOrDefault(f => f.Name.EndsWith(".idx"));
            if (index != null)
            {
                try
                {
                    using var snapshot = new FolderStore(index);
                    folder = snapshot.FolderPath;
                    count = snapshot.Count;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or ArgumentException) { }
            }
            // Enumeration can report the pre-open length of a live data file on NTFS.
            long size = group.Sum(f => { f.Refresh(); return f.Exists ? f.Length : 0; });
            rows.Add(new(group.Key, folder, count, size,
                index?.LastWriteTimeUtc ?? group.Max(f => f.LastWriteTimeUtc)));
        }
        return rows.OrderByDescending(r => r.Bytes).ToList();
    }

    public static CleanupResult Clean(string dir, IEnumerable<CacheRow> rows, bool stale, CancellationToken ct)
    {
        int done = 0, skipped = 0;
        long freed = 0;
        foreach (var row in rows)
        {
            if (ct.IsCancellationRequested) break;
            if (row.Key.Length != 16 || !CacheCleaner.Owned(row.Key + ".idx")) { skipped++; continue; }
            try
            {
                if (!StoreManager.Exclusive(row.Key, () =>
                {
                    using var lease = FolderStore.TryLease(dir, row.Key);
                    if (lease == null) { skipped++; return; }
                    string prefix = Path.Combine(dir, row.Key);
                    string[] paths = [prefix + ".dat", prefix + ".idx", prefix + ".dat.tmp", prefix + ".idx.tmp"];
                    long Size() => paths.Sum(p => File.Exists(p) ? new FileInfo(p).Length : 0L);
                    long before = Size();
                    if (stale)
                    {
                        using var store = new FolderStore(new FileInfo(paths[1]));
                        store.Prune(ct);
                    }
                    else foreach (string p in paths) File.Delete(p);
                    freed += Math.Max(0, before - Size());
                    done++;
                })) skipped++;
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or ArgumentException)
            {
                skipped++;
            }
        }
        return new(done, skipped, freed);
    }
}
