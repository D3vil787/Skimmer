using System.Diagnostics;
using System.Drawing.Imaging;
using System.Reflection;
using Xunit;

namespace Skimmer.Tests;

public class ViewerTests
{
    [Fact]
    public Task ZoomFollowsLatestFrameAndReleasesBitmapOnClose() => RunSta(CheckZoom);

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
