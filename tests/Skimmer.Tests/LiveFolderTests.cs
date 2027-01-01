using Xunit;

namespace Skimmer.Tests;

public sealed class LiveFolderTests
{
    static FileEntry[] Files(params string[] names) => names.Select(n => new FileEntry { Name = n }).ToArray();

    [Fact]
    public void NewSettingsAreOptIn()
    {
        var settings = new AppSettings();
        Assert.False(settings.AppendNewPhotos);
        Assert.False(settings.ShowNewPhotoCount);
    }

    [Fact]
    public void LateArrivalsRespectSortByDefault()
    {
        var before = Files("12.jpg", "14.jpg");
        var after = Files("11.jpg", "12.jpg", "13.jpg", "14.jpg", "15.jpg");
        var delta = new FolderChanges(before, after, false, true, []);
        Assert.Equal(1, delta.Map(0));
        Assert.Equal(3, delta.Map(1));
        Assert.Equal(new[] { 0, 2, 4 }, delta.Arrivals([]));
        Assert.Equal("11.jpg", after[0].Name);
    }

    [Fact]
    public void AppendRetainsPriorBatchesAndSurvivesFullScan()
    {
        var before = Files("12.jpg", "14.jpg", "10.jpg");
        var after = Files("01.jpg", "10.jpg", "11.jpg", "12.jpg", "14.jpg");
        var delta = new FolderChanges(before, after, true, true, []);
        Assert.Equal(new[] { "12.jpg", "14.jpg", "10.jpg", "01.jpg", "11.jpg" }, after.Select(f => f.Name));
        Assert.Equal(new[] { 2, 3, 4 }, delta.Arrivals([2]));
        Assert.Equal(2, delta.Map(2));
    }

    [Fact]
    public void RenameAndRewriteDoNotIncrementCountAndRemovedItemsDropOut()
    {
        var before = Files("a.jpg", "b.jpg", "c.jpg");
        var after = Files("a.jpg", "d.jpg");
        after[0].Size = 900;
        var delta = new FolderChanges(before, after, false, true, [("b.jpg","tmp"), ("tmp","d.jpg")]);
        Assert.Equal(new[] { 1 }, delta.Arrivals([1, 2]));
        Assert.Equal(1, delta.Map(1));
        Assert.Equal(-1, delta.Map(2));
        Assert.False(before[0].SameVersion(after[0]));
    }

    [Fact]
    public void NeighbourPrefersNextSurvivorThenPrevious()
    {
        var old = Files("1", "2", "3", "4", "5");
        var delta = new FolderChanges(old, Files("1", "4"), false, false, []);
        Assert.Equal(1, delta.Neighbour(1, 2));
        Assert.Equal(1, delta.Neighbour(4, 2));
        Assert.Equal(-1, new FolderChanges(old, [], false, false, []).Neighbour(0, 0));
    }

    [Theory]
    [InlineData(107, 20, 2400)]
    [InlineData(107, 3, 2100)]
    [InlineData(0, 20, 2400)]
    [InlineData(-1, 20, 2400)]
    public void GridKeepsVisibleRow(int focus, int inserted, int expected)
    {
        Assert.Equal(expected, ThumbGrid.AnchoredScroll(2000, 400, 5, 100, focus, 200, i => i + inserted));
    }

    [Fact]
    public void DeletedAnchorUsesClosestSurvivingItem()
    {
        Assert.Equal(2407, ThumbGrid.AnchoredScroll(2007, 400, 5, 100, 107, 200, i => i == 107 ? -1 : i + 20));
    }

    [Fact]
    public void CameraBurstPreservesFiftyThousandExistingFrames()
    {
        var all = Enumerable.Range(0, 60000).Select(i => new FileEntry { Name = $"{i:D6}.jpg" }).ToArray();
        var delta = new FolderChanges(all[10000..], all, false, true, []);
        Assert.Equal(10000, delta.Arrivals([]).Count);
        Assert.Equal(59999, delta.Map(49999));
        Assert.Equal(Enumerable.Range(11000, 150), Enumerable.Range(1000, 150).Select(delta.Map));
    }

    [Fact]
    public void DeleteValidationRejectsMissingAndReplacedFiles()
    {
        var root = Directory.CreateTempSubdirectory("SkimmerGuard-");
        try
        {
            var path = Path.Combine(root.FullName, "a.jpg");
            File.WriteAllText(path, "a");
            var file = Assert.Single(FolderSession.ListFiles(root.FullName));
            Assert.True(file.MatchesDisk());
            File.WriteAllText(path, "changed");
            Assert.False(file.MatchesDisk());
            File.Delete(path);
            Assert.False(file.MatchesDisk());
        }
        finally { root.Delete(true); }
    }
}
