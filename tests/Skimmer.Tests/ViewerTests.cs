using System.Diagnostics;
using System.Drawing.Imaging;
using System.Reflection;
using Xunit;

namespace Skimmer.Tests;

public class ViewerTests
{
    [Fact]
    public async Task ZoomFollowsLatestFrameAndReleasesBitmapOnClose()
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sta = new Thread(() =>
        {
            try { CheckZoom(); finished.SetResult(); }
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
                viewer.Dispose();
                Assert.Throws<ArgumentException>(() => loaded.Bmp.Width);
            }
            finally { session.DisposeSync(); }
        }
        finally { root.Delete(true); }
    }
}
