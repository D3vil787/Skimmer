using Xunit;

namespace Skimmer.Tests;

public sealed class FolderTests : IDisposable
{
    readonly DirectoryInfo root = Directory.CreateTempSubdirectory("SkimmerTests-");
    FolderStore Open() => new(root.FullName, Path.Combine(root.FullName, "cache"));
    string FilePath(string name) => Path.Combine(root.FullName, name);
    public void Dispose() => root.Delete(true);

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void IncrementalRefreshMatchesDiskAndPreservesOrder(int mode, bool desc)
    {
        string[] names = ["img1.jpg", "img2.jpg", "img10.jpg", "img20.jpg", "img30.jpg"];
        for (int i = 0; i < names.Length; i++)
        {
            File.WriteAllText(FilePath(names[i]), new string('a', i + 1));
            File.SetLastWriteTimeUtc(FilePath(names[i]), DateTime.UnixEpoch.AddDays(i));
        }
        var previous = FolderSession.MergeChanges([], names.Select(FilePath).ToArray(), mode, desc);
        File.Delete(FilePath(names[0]));
        File.Move(FilePath(names[1]), FilePath("img3.jpg"));
        File.WriteAllText(FilePath("img11.jpg"), "new");
        File.WriteAllText(FilePath(names[2]), "overwritten");
        var changed = new[] { names[0], names[1], names[2], "img3.jpg", "img11.jpg" };
        var actual = FolderSession.MergeChanges(previous, changed.Select(FilePath).ToArray(), mode, desc);
        var all = FolderSession.ListFiles(root.FullName);
        var expected = all.OrderBy(f => mode == 1 ? f.Mtime : mode == 2 ? f.Size : 0)
            .ThenBy(f => int.Parse(f.Name[3..^4])).ToArray();
        if (desc) Array.Reverse(expected);
        Assert.Equal(expected.Select(f => (f.Name, f.Size, f.Mtime)), actual.Select(f => (f.Name, f.Size, f.Mtime)));
        Assert.Same(previous.Single(f => f.Name == names[4]), actual.Single(f => f.Name == names[4]));
    }

    [Fact]
    public void AmbiguousEventsRequestFullScan()
    {
        root.CreateSubdirectory("folder.jpg");
        Assert.Null(FolderSession.MergeChanges([], [FilePath("folder.jpg")], 0, false));
        Assert.Null(FolderSession.MergeChanges([], [FilePath("folder")], 0, false));
        Assert.Null(FolderSession.MergeChanges([], [FilePath("a.jpg"), FilePath("A.jpg")], 0, false));
    }

    [Fact]
    public void FailureDoesNotBlockRecoveryWithUnchangedMetadata()
    {
        using var store = Open();
        Assert.False(store.Put("a.jpg", 10, 12, []));
        Assert.False(store.Has("a.jpg", 10, 12));
        Assert.True(store.Put("a.jpg", 10, 12, [1]));
        Assert.True(store.TryGet("a.jpg", 10, 12, out _));
    }

    [Fact]
    public void LegacyFailureIsForgottenOnOpen()
    {
        using (var store = Open()) store.Put("legacy.jpg", 10, 12, [1]);
        var path = Directory.GetFiles(FilePath("cache"), "*.idx").Single();
        using (var stream = File.OpenWrite(path))
        {
            stream.Seek(-sizeof(int), SeekOrigin.End);
            stream.Write(new byte[sizeof(int)]);
        }
        using var reopened = Open();
        Assert.False(reopened.Has("legacy.jpg", 10, 12));
        Assert.True(reopened.Put("legacy.jpg", 10, 12, [42]));
    }

    [Fact]
    public void TemporaryErrorsRetryThreeTimesWithoutBusyLoop()
    {
        var retries = new ThumbnailRetries();
        long now = 10;
        foreach (int delay in new[] { 2000, 10000, 60000 })
        {
            Assert.False(retries.Fail(5, now));
            now += delay;
            Assert.True(retries.Waiting(5));
            Assert.False(retries.TryTake(now - 1, out _));
            Assert.True(retries.TryTake(now, out int item));
            Assert.Equal(5, item);
            Assert.False(retries.Waiting(5));
        }
        Assert.True(retries.Fail(5, now));
        Assert.False(retries.TryTake(long.MaxValue, out _));
    }

    [Fact]
    public void ScanSkipsSidecarsAndNestedFiles()
    {
        foreach (string name in new[] { "Фото 1.JPG", "._Photo.jpg", "notes.txt" })
            File.WriteAllText(FilePath(name), "sample");
        root.CreateSubdirectory("sub");
        File.WriteAllText(FilePath(@"sub\2.png"), "hidden from parent");
        var file = Assert.Single(FolderSession.ListFiles(root.FullName));
        Assert.Equal("Фото 1.JPG", file.Name);
        Assert.Equal(6, file.Size);
    }

    [Fact]
    public void RescanReflectsRenameAndDeletion()
    {
        File.WriteAllText(FilePath("1.jpg"), "sample");
        Assert.Single(FolderSession.ListFiles(root.FullName));
        File.Move(FilePath("1.jpg"), FilePath("2.jpg"));
        Assert.Equal("2.jpg", Assert.Single(FolderSession.ListFiles(root.FullName)).Name);
        File.Delete(FilePath("2.jpg"));
        Assert.Empty(FolderSession.ListFiles(root.FullName));
    }

    [Fact]
    public void CancelledScanStops()
    {
        File.WriteAllText(FilePath("test.jpg"), "sample");
        Assert.Throws<OperationCanceledException>(() =>
            FolderSession.ListFiles(root.FullName, new CancellationToken(true)));
    }

    [Fact]
    public void ReopenedCacheUsesLatestVersionAndIgnoresDuplicates()
    {
        using (var store = Open())
        {
            Assert.True(store.Put("a.jpg", 1, 5, [1]));
            Assert.True(store.Put("a.jpg", 2, 5, [2]));
            Assert.False(store.Put("a.jpg", 2, 5, [3]));
        }
        using var reopened = Open();
        Assert.False(reopened.Has("a.jpg", 1, 5));
        Assert.False(reopened.TryGet("a.jpg", 2, 6, out _));
        Assert.True(reopened.TryGet("A.JPG", 2, 5, out var bytes));
        Assert.Equal(new byte[] { 2 }, bytes);
    }

    [Fact]
    public void IncompleteIndexTailIsReplacedOnNextWrite()
    {
        using (var store = Open()) store.Put("a.jpg", 1, 1, [1]);
        var index = Directory.GetFiles(FilePath("cache"), "*.idx").Single();
        using (var stream = File.Open(index, FileMode.Append)) stream.Write([4, 65]);
        using (var store = Open()) store.Put("b.jpg", 2, 2, [2]);
        using var reopened = Open();
        Assert.True(reopened.Has("a.jpg", 1, 1));
        Assert.True(reopened.Has("b.jpg", 2, 2));
    }

    [Fact]
    public void TruncatedDataInvalidatesOnlyMissingEntries()
    {
        using (var store = Open())
        {
            store.Put("a.jpg", 1, 1, [1]);
            store.Put("b.jpg", 2, 2, [2]);
        }
        var data = Directory.GetFiles(FilePath("cache"), "*.dat").Single();
        using (var stream = File.OpenWrite(data)) stream.SetLength(1);
        using var reopened = Open();
        Assert.True(reopened.Has("a.jpg", 1, 1));
        Assert.False(reopened.Has("b.jpg", 2, 2));
    }
}
