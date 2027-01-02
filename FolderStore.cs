using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Skimmer;

struct CacheEntry
{
    public long Mtime;
    public long Size;
    public long Offset;
    public int Length;
}

/// <summary>
/// Thumbnail cache for ONE folder: two files in the cache directory.
///   {key}.dat - concatenated JPEG thumbnails (append-only)
///   {key}.idx - append-only records: name, mtime, size, offset, length
/// The whole index is loaded into memory when the folder is opened, so a
/// lookup is a dictionary hit plus one positional read (thread-safe).
/// </summary>
sealed class FolderStore : IDisposable
{
    const int Magic = 0x314D4B53; // "SKM1"

    readonly object gate = new();
    readonly Dictionary<string, CacheEntry> map = new(StringComparer.OrdinalIgnoreCase);
    readonly string idxPath, datPath;

    SafeFileHandle dat;
    SafeFileHandle lease;

    // Held across both renames during compaction, including the interval
    // when neither cache file is open. Windows releases it on process exit.
    internal static SafeFileHandle TryLease(string dir, string key)
    {
        try
        {
            return File.OpenHandle(Path.Combine(dir, key + ".lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None, FileOptions.DeleteOnClose);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
    FileStream idx;
    BinaryWriter bw;
    long datEnd;
    long idxLen;      // length of the valid part of the idx file
    int records;      // records in idx file, including superseded ones
    int unflushed;

    public string FolderPath { get; }
    volatile bool writable;
    public bool Writable => writable;
    internal int Count => map.Count;
    public int RefCount;   // guarded by StoreManager

    public static string KeyFor(string folder)
    {
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(folder.TrimEnd('\\', '/').ToLowerInvariant()));
        return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    public FolderStore(string folder) : this(folder, AppPaths.CacheDir) { }

    internal FolderStore(string folder, string cacheDir)
    {
        FolderPath = folder;
        string key = KeyFor(folder);
        idxPath = Path.Combine(cacheDir, key + ".idx");
        datPath = Path.Combine(cacheDir, key + ".dat");
        LoadOrCreate();
        if (Writable)
            try { File.SetLastWriteTimeUtc(idxPath, DateTime.UtcNow); } catch { }   // last use
    }

    // Inspect without touching last-use time or creating/truncating any files.
    internal FolderStore(FileInfo index)
    {
        idxPath = index.FullName;
        datPath = Path.ChangeExtension(idxPath, ".dat");
        using var header = new BinaryReader(File.Open(idxPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        if (header.ReadInt32() != Magic) throw new InvalidDataException();
        FolderPath = header.ReadString();
        if (!Path.IsPathFullyQualified(FolderPath) ||
            !KeyFor(FolderPath).Equals(Path.GetFileNameWithoutExtension(idxPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        datEnd = new FileInfo(datPath).Length;
        if (!ReadIndex().ok) throw new InvalidDataException();
    }

    void LoadOrCreate()
    {
        map.Clear();
        records = 0;
        idxLen = 0;

        writable = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(datPath));
            lease ??= TryLease(Path.GetDirectoryName(datPath), Path.GetFileNameWithoutExtension(datPath))
                ?? throw new IOException("Cache is busy.");
            // Only one process may assign append offsets for a folder. Other
            // instances can still browse, decoding visible misses on demand.
            dat = File.OpenHandle(datPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            datEnd = RandomAccess.GetLength(dat);
            bool ok;
            try { (ok, idxLen) = ReadIndex(); }
            catch (Exception ex) when (ex is FileNotFoundException or EndOfStreamException or FormatException or InvalidDataException)
            {
                ok = false;
            }
            if (!ok)
            {
                map.Clear();
                records = 0;
                RandomAccess.SetLength(dat, 0);
                datEnd = idxLen = 0;
            }
            writable = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Access errors are not evidence of corruption. Never truncate
            // thumbnails when an index is temporarily locked or offline.
            dat?.Dispose();
            dat = null;
            lease?.Dispose();
            lease = null;
            map.Clear();
            records = 0;
            try
            {
                // Pin the index until its matching data handle is open. A later
                // compaction can then replace both files without disrupting us.
                using var snapshot = File.OpenHandle(idxPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                dat = File.OpenHandle(datPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                datEnd = RandomAccess.GetLength(dat);
                ReadIndex();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or FormatException)
            {
                dat?.Dispose();
                dat = null;
                map.Clear();
            }
        }
    }

    (bool ok, long good) ReadIndex()
    {
        using var fs = new FileStream(idxPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, FileOptions.SequentialScan);
        using var br = new BinaryReader(fs, Encoding.UTF8);
        if (fs.Length < 8 || br.ReadInt32() != Magic) return (false, 0);
        if (!string.Equals(Path.TrimEndingDirectorySeparator(br.ReadString()),
            Path.TrimEndingDirectorySeparator(FolderPath), StringComparison.OrdinalIgnoreCase)) return (false, 0);
        long good = fs.Position;
        while (fs.Position < fs.Length)
        {
            try
            {
                string name = br.ReadString();
                long m = br.ReadInt64();
                long s = br.ReadInt64();
                long off = br.ReadInt64();
                int len = br.ReadInt32();
                good = fs.Position;
                records++;
                if (off < 0 || len < 0 || len > 4 * 1024 * 1024 || off > datEnd - len) continue;
                if (len == 0) { map.Remove(name); continue; } // legacy decode failure: retry
                map[name] = new CacheEntry { Mtime = m, Size = s, Offset = off, Length = len };
            }
            catch (Exception ex) when (ex is EndOfStreamException or FormatException or InvalidDataException) { break; }
        }
        return (true, good);
    }

    void EnsureWriter()
    {
        if (idx != null) return;
        idx = new FileStream(idxPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite, 16384);
        idx.SetLength(idxLen);
        idx.Seek(idxLen, SeekOrigin.Begin);
        bw = new BinaryWriter(idx, Encoding.UTF8, leaveOpen: true);
        if (idxLen == 0)
        {
            bw.Write(Magic);
            bw.Write(FolderPath);
            bw.Flush();
        }
    }

    public bool Has(string name, long mtime, long size)
    {
        lock (gate)
            return map.TryGetValue(name, out var e) && e.Mtime == mtime && e.Size == size;
    }

    public int CountMissing(FileEntry[] files)
    {
        lock (gate)
        {
            if (map.Count == 0) return files.Length;
            int missing = 0;
            foreach (var f in files)
                if (!map.TryGetValue(f.Name, out var e) || e.Mtime != f.Mtime || e.Size != f.Size) missing++;
            return missing;
        }
    }

    /// <summary>Returns true for a cached thumbnail matching the file metadata.</summary>
    public bool TryGet(string name, long mtime, long size, out byte[] data)
    {
        CacheEntry e;
        lock (gate)
        {
            if (!map.TryGetValue(name, out e) || e.Mtime != mtime || e.Size != size)
            {
                data = null;
                return false;
            }
        }
        var buf = new byte[e.Length];
        try
        {
            if (RandomAccess.Read(dat, buf, e.Offset) != e.Length) { data = null; return false; }
        }
        catch (IOException) { data = null; return false; }
        data = buf;
        return true;
    }

    public void Remove(string name)
    {
        lock (gate) map.Remove(name);
    }

    /// <summary>Only successful decodes belong in the persistent cache.</summary>
    public bool Put(string name, long mtime, long size, byte[] data)
    {
        if (data.Length == 0) return false;
        lock (gate)
        {
            if (!Writable) return false;
            if (map.TryGetValue(name, out var old) && old.Mtime == mtime && old.Size == size) return false;
            try
            {
                EnsureWriter();
                long off = datEnd;
                RandomAccess.Write(dat, data, off);
                datEnd += data.Length;
                bw.Write(name);
                bw.Write(mtime);
                bw.Write(size);
                bw.Write(off);
                bw.Write(data.Length);
                records++;
                if (++unflushed >= 64) FlushLocked();
                map[name] = new CacheEntry { Mtime = mtime, Size = size, Offset = off, Length = data.Length };
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                writable = false;
                throw;
            }
        }
    }

    public void Flush()
    {
        lock (gate) FlushLocked();
    }

    void FlushLocked()
    {
        try { bw?.Flush(); idx?.Flush(); } catch (IOException) { writable = false; }
        unflushed = 0;
    }

    /// <summary>
    /// Drops thumbnails of deleted/replaced files when they make up a big part of the cache.
    /// Call only while nobody else uses this store.
    /// </summary>
    public void CompactIfNeeded(FileEntry[] files)
    {
        lock (gate)
        {
            if (!Writable || records < 200) return;
            int liveCount = 0;
            foreach (var file in files) if (map.ContainsKey(file.Name)) liveCount++;
            int garbage = records - liveCount;
            if (garbage < records * 0.3) return;
            try { CompactLocked(new HashSet<string>(files.Select(f => f.Name), StringComparer.OrdinalIgnoreCase)); } catch { }
        }
    }

    // Called only under exclusive maintenance. A failed/partial directory
    // listing must never be interpreted as an empty folder.
    internal void Prune(CancellationToken ct)
    {
        var files = FolderSession.ListFiles(FolderPath, ct, strict: true);
        var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
            if (map.TryGetValue(f.Name, out var e) && e.Size == f.Size && e.Mtime == f.Mtime) live.Add(f.Name);
        if (live.Count == records && datEnd == map.Values.Sum(e => (long)e.Length)) return;
        ct.ThrowIfCancellationRequested();
        var used = File.GetLastWriteTimeUtc(idxPath);
        dat = File.OpenHandle(datPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        CompactLocked(live, ct, reload: false);
        File.SetLastWriteTimeUtc(idxPath, used);
    }

    void CompactLocked(HashSet<string> live, CancellationToken ct = default, bool reload = true)
    {
        FlushLocked();
        string tmpDat = datPath + ".tmp", tmpIdx = idxPath + ".tmp";
        try
        {
            using (var nd = new FileStream(tmpDat, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536))
            using (var ni = new FileStream(tmpIdx, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536))
            using (var w = new BinaryWriter(ni, Encoding.UTF8))
            {
                w.Write(Magic);
                w.Write(FolderPath);
                long off = 0;
                var buf = new byte[65536];
                foreach (var kv in map)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!live.Contains(kv.Key)) continue;
                    var e = kv.Value;
                    if (e.Length > 0)
                    {
                        if (e.Length > buf.Length) buf = new byte[e.Length];
                        if (RandomAccess.Read(dat, buf.AsSpan(0, e.Length), e.Offset) != e.Length) throw new EndOfStreamException();
                        nd.Write(buf, 0, e.Length);
                    }
                    w.Write(kv.Key);
                    w.Write(e.Mtime);
                    w.Write(e.Size);
                    w.Write(off);
                    w.Write(e.Length);
                    off += e.Length;
                }
            }
        }
        catch
        {
            TryDelete(tmpDat);
            TryDelete(tmpIdx);
            throw;
        }

        // swap files, then reload state from disk (also recovers if a move fails)
        bw?.Dispose(); bw = null;
        idx?.Dispose(); idx = null;
        dat?.Dispose(); dat = null;
        try
        {
            // Never leave stale offsets pointing into a different data file.
            File.Delete(idxPath);
            File.Move(tmpDat, datPath, true);
            File.Move(tmpIdx, idxPath, true);
        }
        catch
        {
            TryDelete(tmpDat);
            TryDelete(tmpIdx);
            if (!reload) throw;
        }
        if (reload) LoadOrCreate();
    }

    static void TryDelete(string p)
    {
        try { File.Delete(p); } catch { }
    }

    public void Dispose()
    {
        lock (gate)
        {
            writable = false;
            try { bw?.Dispose(); } catch (IOException) { }
            bw = null;
            try { idx?.Dispose(); } catch (IOException) { }
            idx = null;
            dat?.Dispose(); dat = null;
            lease?.Dispose(); lease = null;
        }
    }
}

/// <summary>Shares one FolderStore between the open folder and the background indexer.</summary>
static class StoreManager
{
    static readonly Dictionary<string, FolderStore> open = new(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> maintaining = new(StringComparer.OrdinalIgnoreCase);

    static int released;
    public static bool TakeRelease() => Interlocked.Exchange(ref released, 0) != 0;

    public static FolderStore Acquire(string folder)
    {
        string k = FolderStore.KeyFor(folder);
        lock (open)
        {
            while (maintaining.Contains(k)) Monitor.Wait(open);
            if (open.TryGetValue(k, out var existing))
            {
                existing.RefCount++;
                return existing;
            }
            maintaining.Add(k);
        }
        try
        {
            var store = new FolderStore(folder) { RefCount = 1 };
            lock (open) open[k] = store;
            return store;
        }
        finally { EndMaintenance(k); }
    }

    static void EndMaintenance(string key)
    {
        lock (open) { maintaining.Remove(key); Monitor.PulseAll(open); }
    }

    // Don't hold the global dictionary lock while copying a large archive.
    internal static bool Exclusive(string key, Action work)
    {
        lock (open)
        {
            if (open.ContainsKey(key) || !maintaining.Add(key)) return false;
        }
        try { work(); return true; }
        finally { EndMaintenance(key); }
    }

    internal static void FlushOpen()
    {
        FolderStore[] active;
        lock (open) active = open.Values.ToArray();
        foreach (var store in active) store.Flush();
    }

    public static void Release(FolderStore s)
    {
        lock (open)
        {
            if (--s.RefCount <= 0)
            {
                open.Remove(FolderStore.KeyFor(s.FolderPath));
                s.Dispose();
                Interlocked.Exchange(ref released, 1);
            }
        }
    }

    /// <summary>Compacts only if the caller is the sole user of the store.</summary>
    public static void TryCompact(FolderStore s, FileEntry[] live)
    {
        string key = FolderStore.KeyFor(s.FolderPath);
        lock (open)
        {
            if (s.RefCount != 1 || !maintaining.Add(key)) return;
        }
        try { s.CompactIfNeeded(live); }
        finally { EndMaintenance(key); }
    }
}

/// <summary>Removes old cache folders: by age of last use, then by total size cap.</summary>
static class CacheCleaner
{
    internal static bool Owned(string path)
    {
        var name = Path.GetFileName(path);
        if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.Length == 20 && (name.EndsWith(".idx") || name.EndsWith(".dat"))
            && name.AsSpan(0, 16).IndexOfAnyExcept("0123456789abcdef") < 0;
    }

    public static (int files, long bytes) Clean(AppSettings s, string dir = null)
    {
        int count = 0;
        long freed = 0;
        dir ??= AppPaths.CacheDir;
        if (!Directory.Exists(dir)) return (0, 0);

        try
        {
            var sets = Directory.EnumerateFiles(dir, "*.idx")
                .Where(Owned)
                .Select(p => (idx: new FileInfo(p), dat: new FileInfo(Path.ChangeExtension(p, ".dat"))))
                .ToList();

            // 1) by age
            var cutoff = DateTime.UtcNow.AddDays(-Math.Clamp(s.CacheMaxAgeDays, 1, 3650));
            long total = 0;
            foreach (var g in sets)
            {
                if (g.idx.LastWriteTimeUtc < cutoff && TryDeletePair(g.idx, g.dat, ref count, ref freed)) continue;
                total += Len(g.idx) + Len(g.dat);
            }

            // 2) by total size
            long cap = Math.Max(64, s.CacheMaxSizeMB) * 1024L * 1024L;
            if (total > cap)
            {
                foreach (var g in sets.OrderBy(g => g.idx.LastWriteTimeUtc))
                {
                    if (total <= cap) break;
                    long sz = Len(g.idx) + Len(g.dat);
                    if (TryDeletePair(g.idx, g.dat, ref count, ref freed)) total -= sz;
                }
            }

            // 3) leftovers: .dat without .idx, interrupted compaction temp files
            foreach (var p in Directory.EnumerateFiles(dir))
            {
                if (!Owned(p)) continue;
                string ext = Path.GetExtension(p).ToLowerInvariant();
                bool orphanDat = ext == ".dat" && !File.Exists(Path.ChangeExtension(p, ".idx"));
                if (orphanDat || ext == ".tmp")
                    StoreManager.Exclusive(Path.GetFileName(p)[..16], () =>
                    {
                        using var lease = FolderStore.TryLease(dir, Path.GetFileName(p)[..16]);
                        if (lease == null) return;
                        if (ext == ".tmp" || !File.Exists(Path.ChangeExtension(p, ".idx")))
                            TryDeleteFile(new FileInfo(p), ref count, ref freed);
                    });
            }
        }
        catch { }
        return (count, freed);
    }

    static long Len(FileInfo f) => f.Exists ? f.Length : 0;

    // Files held open by a live FolderStore cannot be deleted (no FileShare.Delete), which protects the folder in use.
    static bool TryDeletePair(FileInfo idx, FileInfo dat, ref int count, ref long freed)
    {
        int removed = 0;
        long bytes = 0;
        bool done = false;
        StoreManager.Exclusive(idx.Name[..16], () =>
        {
            using var lease = FolderStore.TryLease(idx.DirectoryName, idx.Name[..16]);
            if (lease == null) return;
            if (File.GetLastWriteTimeUtc(idx.FullName) != idx.LastWriteTimeUtc) return;
            done = TryDeleteFile(dat, ref removed, ref bytes) && TryDeleteFile(idx, ref removed, ref bytes);
        });
        count += removed;
        freed += bytes;
        return done;
    }

    static bool TryDeleteFile(FileInfo f, ref int count, ref long freed)
    {
        try
        {
            if (!f.Exists) return true;
            long len = f.Length;
            f.Delete();
            count++;
            freed += len;
            return true;
        }
        catch { return false; }
    }
}
