using System.Text;
using Xunit;

namespace Skimmer.Tests;

public sealed class ReliabilityTests : IDisposable
{
    readonly DirectoryInfo root = Directory.CreateTempSubdirectory("SkimmerReliability-");
    public void Dispose() => root.Delete(true);
    FolderStore Open() => new(root.FullName, root.FullName);

    [Fact]
    public void SecondInstanceCanBrowseButCannotWriteOrPruneActiveCache()
    {
        using (var first = Open())
        {
            Assert.True(first.Put("a.jpg", 1, 2, [42]));
            first.Flush();
            using var second = Open();
            Assert.False(second.Writable);
            Assert.True(second.TryGet("a.jpg", 1, 2, out var data));
            Assert.Equal((byte)42, Assert.Single(data));
            Assert.False(second.Put("b.jpg", 2, 3, [43]));
            var rows = CacheCatalog.Read(root.FullName, default);
            Assert.Equal(1, CacheCatalog.Clean(root.FullName, rows, true, default).Skipped);
            Assert.Equal(1, CacheCatalog.Clean(root.FullName, rows, false, default).Skipped);
            Assert.True(first.Put("c.jpg", 3, 4, [44]));
        }
        using var next = Open();
        Assert.True(next.Writable);
        Assert.Equal(2, next.Count);
    }

    [Fact]
    public void LockedIndexDoesNotTruncateData()
    {
        using (var first = Open()) first.Put("a.jpg", 1, 2, [42]);
        using (File.Open(root.GetFiles("*.idx").Single().FullName, FileMode.Open, FileAccess.Read, FileShare.None))
        using (var blocked = Open())
        {
            Assert.False(blocked.Writable);
            Assert.False(blocked.Put("b.jpg", 3, 4, [8]));
        }
        using var next = Open();
        Assert.True(next.TryGet("a.jpg", 1, 2, out var data));
        Assert.Equal((byte)42, Assert.Single(data));
    }

    [Fact]
    public void InterruptedIndexAppendKeepsCompleteRecordsAndCanResume()
    {
        using (var store = Open()) store.Put("a.jpg", 1, 2, [42]);
        using (var tail = File.Open(root.GetFiles("*.idx").Single().FullName, FileMode.Append))
            tail.Write([255, 255, 255, 255, 255]);
        using (var store = Open()) Assert.True(store.Put("b.jpg", 3, 4, [24]));
        using var next = Open();
        Assert.True(next.Has("a.jpg", 1, 2));
        Assert.True(next.Has("b.jpg", 3, 4));
    }

    [Fact]
    public void FailedReplacementPreservesSettingsAndUnrelatedTemporaryFile()
    {
        string path = Path.Combine(root.FullName, "settings.json");
        File.WriteAllText(path, "old");
        File.WriteAllText(path + ".tmp", "keep");
        using (File.OpenRead(path))
            Assert.True(Record.Exception(() => AtomicFile.WriteAllText(path, "new", Encoding.UTF8))
                is IOException or UnauthorizedAccessException);
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal(2, root.GetFiles().Length);
        AtomicFile.WriteAllText(path, "new", Encoding.UTF8);
        Assert.Equal("new", File.ReadAllText(path));
        Assert.Equal("keep", File.ReadAllText(path + ".tmp"));
    }

    [Fact]
    public void DeleteIgnoresAutoRepeatAndRejectsNonPhotoTargets()
    {
        Message Key(Keys key, int flags) => Message.Create(0, 0x100, (nint)key, flags);
        Assert.False(ShellOps.IgnoreDelete(Key(Keys.Delete, 1)));
        Assert.True(ShellOps.IgnoreDelete(Key(Keys.Delete, 0x40000001)));
        Assert.False(ShellOps.IgnoreDelete(Key(Keys.Right, 0x40000001)));
        var path = Path.Combine(root.FullName, "frame.jpg");
        File.WriteAllText(path, "test");
        Assert.True(ShellOps.IsPhotoPath(path));
        Assert.False(ShellOps.IsPhotoPath(path + "\0" + path));
        Assert.False(ShellOps.IsPhotoPath(root.CreateSubdirectory("dir.png").FullName));
        Assert.False(ShellOps.IsPhotoPath("frame.jpg"));
        Assert.False(ShellOps.IsPhotoPath(Path.Combine(root.FullName, "*.jpg")));
    }

    [Fact]
    public void UpdateCleanupPreservesNamedBackupsAndActiveDownloads()
    {
        var age = TimeSpan.FromDays(2);
        string download = $".{Guid.NewGuid():N}.new";
        Assert.True(UpdateService.IsUpdateLeftover(".old123", age));
        Assert.False(UpdateService.IsUpdateLeftover(".old.backup", age));
        Assert.False(UpdateService.IsUpdateLeftover(".old2026.exe", age));
        Assert.False(UpdateService.IsUpdateLeftover(download, TimeSpan.Zero));
        Assert.True(UpdateService.IsUpdateLeftover(download, age));
    }
}
