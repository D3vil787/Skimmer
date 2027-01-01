namespace Skimmer;

// Built on the scanning thread before the new session is published. The viewer,
// grid and optional counter all follow the same file through a rename or reorder.
sealed class FolderChanges
{
    readonly int[] positions;
    readonly List<int> added = new();
    public int Map(int old) => (uint)old < (uint)positions.Length ? positions[old] : -1;

    public FolderChanges(FileEntry[] before, FileEntry[] after, bool append, bool count,
        IReadOnlyList<(string From, string To)> renames)
    {
        var names = new Dictionary<string, int>(before.Length, StringComparer.OrdinalIgnoreCase);
        positions = new int[before.Length];
        Array.Fill(positions, -1);
        for (int i = 0; i < before.Length; i++) names[before[i].Name] = i;
        foreach (var (from, to) in renames)
            if (names.Remove(from, out int i)) names[to] = i;

        for (int j = 0; j < after.Length; j++)
        {
            if (names.TryGetValue(after[j].Name, out int i)) positions[i] = j;
            else if (append || count) added.Add(j);
        }
        if (!append) return;

        // Even a full rescan must retain the order of all surviving batches.
        var ordered = new FileEntry[after.Length];
        int n = 0;
        for (int i = 0; i < positions.Length; i++)
        {
            int j = positions[i];
            if (j < 0) continue;
            ordered[n] = after[j];
            positions[i] = n++;
        }
        for (int k = 0; k < added.Count; k++)
        {
            ordered[n] = after[added[k]];
            added[k] = n++;
        }
        ordered.CopyTo(after, 0);
    }

    public List<int> Arrivals(IEnumerable<int> previous)
    {
        var indices = previous.Select(Map).Where(i => i >= 0).ToList();
        indices.AddRange(added);
        return indices;
    }

    public int Neighbour(int old, int count)
    {
        for (int i = old + 1; i < positions.Length; i++)
            if (positions[i] >= 0) return positions[i];
        for (int i = old - 1; i >= 0; i--)
            if (positions[i] >= 0) return positions[i];
        return count > 0 ? 0 : -1;
    }
}
