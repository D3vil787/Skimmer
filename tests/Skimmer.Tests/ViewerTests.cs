using System.Diagnostics;
using System.Drawing.Imaging;
using System.Reflection;
using Xunit;

namespace Skimmer.Tests;

public class ViewerTests
{
    [Fact]
    public Task ClipboardTransferOnIsolatedRunner() => RunSta(() =>
    {
        // Do not overwrite a developer's desktop clipboard.
        if (Environment.GetEnvironmentVariable("SKIMMER_ISOLATED_CLIPBOARD") != "1") return;
        var dir = Directory.CreateTempSubdirectory("SkimmerClipboard-");
        try
        {
            var source = Path.Combine(dir.FullName, "sample.jpg");
            var copy = dir.CreateSubdirectory("copy").FullName;
            var cut = dir.CreateSubdirectory("cut").FullName;
            File.WriteAllText(source, "temporary photo");
            ShellOps.ToClipboard([source], false);
            Assert.True(ShellOps.Paste(null, copy));
            Assert.True(File.Exists(source));
            Assert.True(File.Exists(Path.Combine(copy, "sample.jpg")));
            ShellOps.ToClipboard([source], true);
            Assert.True(ShellOps.Paste(null, cut));
            Assert.False(File.Exists(source));
            Assert.True(File.Exists(Path.Combine(cut, "sample.jpg")));
        }
        finally
        {
            Clipboard.Clear();
            dir.Delete(true);
        }
    });

    [Fact]
    public Task ZoomFollowsLatestFrameAndReleasesBitmapOnClose() => RunSta(CheckZoom);

    [Fact]
    public Task ShellTransfersOnlySelectedTemporaryFiles() => RunSta(() =>
    {
        var root = Directory.CreateTempSubdirectory("SkimmerTransfer-");
        try
        {
            var first = root.CreateSubdirectory("first").FullName;
            var second = root.CreateSubdirectory("second").FullName;
            var one = Path.Combine(root.FullName, "1.jpg");
            var two = Path.Combine(root.FullName, "2.jpg");
            File.WriteAllText(one, "one");
            File.WriteAllText(two, "two");
            Assert.Throws<IOException>(() => ShellOps.Transfer(null, [one], root.FullName, true));
            Assert.Throws<IOException>(() => ShellOps.Transfer(null, [one], Path.Combine(root.FullName, "missing"), true));
            Assert.True(ShellOps.Transfer(null, [one], first, false));
            Assert.True(File.Exists(one));
            Assert.Equal("one", File.ReadAllText(Path.Combine(first, "1.jpg")));
            Assert.True(ShellOps.Transfer(null, [one, two], second, true));
            Assert.False(File.Exists(one));
            Assert.False(File.Exists(two));
            Assert.Equal("one", File.ReadAllText(Path.Combine(second, "1.jpg")));
            Assert.Equal("two", File.ReadAllText(Path.Combine(second, "2.jpg")));
        }
        finally { root.Delete(true); }
    });

    [Fact]
    public Task LiveGridKeepsOnlyPreviouslySelectedPhotos() => RunSta(() =>
    {
        var root = Directory.CreateTempSubdirectory("SkimmerGrid-");
        var sessions = new List<FolderSession>();
        try
        {
            for (int i = 0; i < 150; i++)
                File.WriteAllText(Path.Combine(root.FullName, $"B{i}.jpg"), "test");
            var initial = FolderSession.Open(root.FullName, 0, false, default);
            sessions.Add(initial);
            using var grid = new ThumbGrid { Size = new Size(800, 600) };
            grid.SetSession(initial);
            grid.SelectIndex(90);
            var position = grid.CapturePosition();
            grid.SetSession(initial);
            grid.RestorePosition(position);
            Assert.Equal(90, grid.FocusedIndex);
            Assert.Equal(position, grid.CapturePosition());
            grid.InvertSelection();
            Assert.Equal(149, grid.SelectedCount);
            Assert.DoesNotContain(90, grid.SelectedIndices);
            grid.SelectAll();
            for (int i = 0; i < 500; i++)
                File.WriteAllText(Path.Combine(root.FullName, $"A{i}.jpg"), "test");
            var next = initial.Refresh(null, 0, false, default);
            sessions.Add(next);
            grid.SwapSession(next, new FolderChanges(initial.Files, next.Files, false, false, []));
            Assert.Equal(150, grid.SelectedCount);
            Assert.Equal(Enumerable.Range(500, 150), grid.SelectedIndices);
        }
        finally
        {
            foreach (var session in sessions) session.DisposeSync();
            root.Delete(true);
        }
    });

    static async Task RunSta(Action check)
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sta = new Thread(() =>
        {
            try { check(); finished.SetResult(); }
            catch (Exception ex) { finished.SetException(ex); }
        }) { IsBackground = true };
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    static void CheckZoom()
    {
        var root = Directory.CreateTempSubdirectory("SkimmerZoom-");
        try
        {
            for (int i = 0; i < 2; i++)
            {
                using var picture = new Bitmap(80 + i, 60);
                picture.Save(Path.Combine(root.FullName, $"{i}.png"), ImageFormat.Png);
            }
            var session = FolderSession.Open(root.FullName, 0, false, default);
            try
            {
                using var viewer = new ViewerForm(session, 0, Screen.PrimaryScreen!);
                _ = viewer.Handle;
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var key = typeof(ViewerForm).GetMethod("ProcessCmdKey", flags)!;
                var image = typeof(ViewerForm).GetField("full", flags)!;
                void Press(Keys k) => key.Invoke(viewer, [new Message(), k]);
                // No message pump between keystrokes: the first completion must be stale.
                Press(Keys.Z);
                Press(Keys.Right);
                Press(Keys.Z);
                var timer = Stopwatch.StartNew();
                while (image.GetValue(viewer) == null && timer.ElapsedMilliseconds < 5000)
                {
                    Application.DoEvents();
                    Thread.Sleep(1);
                }
                var loaded = Assert.IsType<LoadedImage>(image.GetValue(viewer));
                Assert.Equal(81, loaded.Bmp.Width);
                // Insert a photo before the displayed frame and rename the
                // displayed file while zoomed. Neither should reset the view.
                File.Copy(Path.Combine(root.FullName, "0.png"), Path.Combine(root.FullName, "00-new.png"));
                File.Move(Path.Combine(root.FullName, "1.png"), Path.Combine(root.FullName, "5.png"));
                var next = session.Refresh(null, 0, false, default);
                try
                {
                    var delta = new FolderChanges(session.Files, next.Files, false, true, [("1.png", "5.png")]);
                    var pan = typeof(ViewerForm).GetField("panX", flags)!;
                    pan.SetValue(viewer, 21);
                    viewer.SwapSession(next, delta);
                    Assert.Equal(2, viewer.CurrentIndex);
                    Assert.Same(loaded, image.GetValue(viewer));
                    Assert.Equal(21, pan.GetValue(viewer));
                    Assert.Equal(2, typeof(ViewerForm).GetField("fullIndex", flags)!.GetValue(viewer));
                    File.Copy(Path.Combine(root.FullName, "0.png"), Path.Combine(root.FullName, "6.png"));
                    var more = next.Refresh(null, 0, false, default);
                    try
                    {
                        viewer.SwapSession(more, new FolderChanges(next.Files, more.Files, false, true, []));
                        Assert.Equal(2, viewer.CurrentIndex);
                        Press(Keys.Right);
                        Assert.Equal("6.png", more.Files[viewer.CurrentIndex].Name);
                        File.Delete(Path.Combine(root.FullName, "6.png"));
                        viewer.SwapSession(next, new FolderChanges(more.Files, next.Files, false, true, []));
                        Assert.Equal("5.png", next.Files[viewer.CurrentIndex].Name);
                    }
                    finally { more.DisposeSync(); }
                }
                finally { next.DisposeSync(); }
                viewer.Dispose();
                Assert.Throws<ArgumentException>(() => loaded.Bmp.Width);
            }
            finally { session.DisposeSync(); }
        }
        finally { root.Delete(true); }
    }
}
