using System.Text;
using System.Text.Json;

namespace Skimmer;

sealed record ViewOptions(int Sort, bool Descending, int Size)
{
    public static ViewOptions Global(AppSettings s) => new(s.SortMode, s.SortDescending, s.TileSize);
}

sealed record GridPosition(string Focus, string Anchor, int Offset)
{
    // A camera may have archived the previous frame. Look up the next
    // chronological filename independently of the current display order.
    public static int Resolve(FileEntry[] files, string name)
    {
        if (string.IsNullOrEmpty(name)) return -1;
        int exact = Array.FindIndex(files, f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (exact >= 0) return exact;
        int next = -1, last = -1;
        for (int i = 0; i < files.Length; i++)
        {
            string candidate = files[i].Name;
            if (Native.StrCmpLogicalW(candidate, name) > 0 &&
                (next < 0 || Native.StrCmpLogicalW(candidate, files[next].Name) < 0)) next = i;
            if (last < 0 || Native.StrCmpLogicalW(candidate, files[last].Name) > 0) last = i;
        }
        return next >= 0 ? next : last;
    }
}

sealed class FolderHistory
{
    sealed record Entry(GridPosition Position, ViewOptions View);
    readonly string file;
    readonly Dictionary<string, Entry> entries;

    public FolderHistory(string path = null)
    {
        file = path ?? Path.Combine(AppPaths.DataDir, "Skimmer.positions.json");
        try
        {
            if (File.Exists(file)) entries = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        entries ??= new();
    }

    public GridPosition Position(string path) => entries.GetValueOrDefault(FolderStore.KeyFor(path))?.Position;
    public ViewOptions View(string path) => entries.GetValueOrDefault(FolderStore.KeyFor(path))?.View;

    public void Remember(string path, GridPosition position, ViewOptions view)
    {
        string key = FolderStore.KeyFor(path);
        if (position == null && view == null) entries.Remove(key);
        else entries[key] = new(position, view);
    }

    public void ClearDisabled(AppSettings s)
    {
        foreach (var key in entries.Keys.ToArray())
        {
            var entry = entries[key];
            if (entry == null || (!s.RememberPosition && !s.FolderView)) entries.Remove(key);
            else entries[key] = new(s.RememberPosition ? entry.Position : null, s.FolderView ? entry.View : null);
        }
        Save();
    }

    public void Save()
    {
        try
        {
            if (entries.Count == 0) File.Delete(file);
            else AtomicFile.WriteAllText(file, JsonSerializer.Serialize(entries), Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
