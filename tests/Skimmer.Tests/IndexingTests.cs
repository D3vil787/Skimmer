using System.Text.Json;
using Xunit;

namespace Skimmer.Tests;

public sealed class IndexingTests : IDisposable
{
    readonly DirectoryInfo root = Directory.CreateTempSubdirectory("SkimmerIndex-");
    public void Dispose() => root.Delete(true);

    [Fact]
    public void LegacySettingsKeepExistingScheduleAndNewModesRoundTrip()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(
            """{"IndexFolders":["C:\\Photos"],"IndexSubfolders":false,"RescanMinutes":17,"BackgroundIndexing":false}""")!;
        Assert.Equal(@"C:\Photos", Assert.Single(settings.IndexFolders));
        Assert.Empty(settings.OneTimeFolders);
        settings.OneTimeFolders.Add(@"C:\Once");
        var loaded = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
        Assert.Equal(settings.IndexFolders, loaded.IndexFolders);
        Assert.Equal(settings.OneTimeFolders, loaded.OneTimeFolders);
        Assert.False(loaded.IndexSubfolders);
        Assert.False(loaded.BackgroundIndexing);
        Assert.Equal(17, loaded.RescanMinutes);
    }

    [Fact]
    public void ScheduleAndImmediateRunsShareWorkerAndRespectSubfolderChoice()
    {
        string recurring = root.CreateSubdirectory("recurring").FullName;
        string once = root.CreateSubdirectory("once").FullName;
        Directory.CreateDirectory(Path.Combine(recurring, "child"));
        Directory.CreateDirectory(Path.Combine(once, "child"));
        var settings = new AppSettings { IndexFolders = [recurring], OneTimeFolders = [once], IndexSubfolders = false };
        using var batch = new AutoResetEvent(false);
        var indexer = new BackgroundIndexer(() => false, settings, () => batch.Set());
        indexer.Start();
        try
        {
            void Check(string path, bool scheduled, int count)
            {
                Assert.True(batch.WaitOne(5000));
                var pass = indexer.Current!;
                Assert.True(pass.Finished);
                Assert.Equal(path, pass.Root);
                Assert.Equal(scheduled, pass.Scheduled);
                Assert.Equal(count, pass.Folders);
                Assert.Equal(0, pass.Failed);
            }
            Check(recurring, true, 1);
            Assert.True(indexer.StartFolder(once, true));
            Check(once, false, 2);
            settings.BackgroundIndexing = false;
            indexer.Reconfigure();
            Assert.True(indexer.StartFolder(once, false));
            Check(once, false, 1);
            settings.BackgroundIndexing = true;
            settings.IndexSubfolders = true;
            indexer.Reconfigure();
            Check(recurring, true, 2);
        }
        finally { indexer.Stop(); }
    }

    [Fact]
    public void StopCancelsScheduledBatchAndAllowsExplicitRestart()
    {
        var settings = new AppSettings { IndexFolders = [root.FullName, root.CreateSubdirectory("other").FullName] };
        using var entered = new ManualResetEventSlim();
        using var batch = new AutoResetEvent(false);
        var indexer = new BackgroundIndexer(() => { entered.Set(); return true; }, settings, () => batch.Set());
        indexer.Start();
        try
        {
            Assert.True(entered.Wait(5000));
            var pass = indexer.Current!;
            Assert.True(pass.Scheduled);
            Assert.False(indexer.StartFolder(root.FullName, true));
            pass.Cancel.Cancel();
            Assert.True(batch.WaitOne(5000));
            Assert.True(pass.Cancelled && pass.Finished);
            Assert.True(indexer.StartFolder(root.FullName, true));
            indexer.Current!.Cancel.Cancel();
            Assert.True(batch.WaitOne(5000));
            Assert.False(indexer.Current.Scheduled);
        }
        finally { indexer.Stop(); }
    }
}
