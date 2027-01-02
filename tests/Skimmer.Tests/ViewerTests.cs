using System.Diagnostics;
using System.Drawing.Imaging;
using System.Reflection;
using Xunit;

namespace Skimmer.Tests;

public class ViewerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RefreshLoopSettlesAndReleasesPendingFrames(bool software) => RunSta(() =>
    {
        var root = Directory.CreateTempSubdirectory("SkimmerRefresh-");
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "0.png"), "placeholder");
            var session = FolderSession.Open(root.FullName, 0, false, default);
            try
            {
                using var viewer = new ViewerForm(session, 0, Screen.PrimaryScreen!) { ClientSize = new Size(300, 200) };
                _ = viewer.Handle;
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var type = typeof(ViewerForm);
                var picture = new LoadedImage { Bmp = new Bitmap(600, 400), OrigW = 600, OrigH = 400 };
                type.GetField("full", flags)!.SetValue(viewer, picture);
                type.GetField("software", flags)!.SetValue(viewer, software);
                void Zoom() => type.GetMethod("ToggleZoom", flags)!.Invoke(viewer, []);
                bool Running() => (bool)type.GetField("animating", flags)!.GetValue(viewer)!;
                Zoom();
                Assert.True(Running());
                var timer = Stopwatch.StartNew();
                while (Running() && timer.ElapsedMilliseconds < 5000)
                {
                    Application.DoEvents();
                    Thread.Sleep(1);
                }
                Assert.False(Running());
                Assert.Equal(1d, type.GetField("zoom", flags)!.GetValue(viewer));
                if (software) Assert.Null(type.GetField("gpu", flags)!.GetValue(viewer));
                Zoom();
                Assert.True(Running());
                viewer.Dispose();
                Application.DoEvents();
                Assert.False(Running());
                Assert.Null(type.GetField("gpu", flags)!.GetValue(viewer));
            }
            finally { session.DisposeSync(); }
        }
        finally { root.Delete(true); }
    });

    [Fact]
    public Task QuickViewPaintsIntermediateFramesAndHandlesRepeatedSpace() => RunSta(() =>
    {
        var root = Directory.CreateTempSubdirectory("SkimmerMotion-");
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "0.png"), "placeholder");
            var session = FolderSession.Open(root.FullName, 0, false, default);
            try
            {
                var screen = Screen.PrimaryScreen!;
                using var viewer = new ViewerForm(session, 0, screen, true) { ClientSize = new Size(600, 400) };
                var preview = new Bitmap(90, 60);
                using (var g = Graphics.FromImage(preview)) g.Clear(Color.Red);
                viewer.SetQuickSource((new Rectangle(screen.Bounds.Left + 10, screen.Bounds.Top + 10, 90, 60), preview));
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var type = typeof(ViewerForm);
                var progress = type.GetField("reveal", flags)!;
                var back = type.GetField("retracting", flags)!;
                using var frame = new Bitmap(600, 400);
                using var graphics = Graphics.FromImage(frame);
                void Paint(double value)
                {
                    progress.SetValue(viewer, value);
                    using var args = new PaintEventArgs(graphics, viewer.ClientRectangle);
                    type.GetMethod("OnPaint", flags)!.Invoke(viewer, [args]);
                }
                Paint(0);
                Assert.Equal(Color.Red.ToArgb(), frame.GetPixel(55, 40).ToArgb());
                Assert.Equal(Color.Black.ToArgb(), frame.GetPixel(300, 200).ToArgb());
                Paint(.5);
                Assert.Equal(Color.Red.ToArgb(), frame.GetPixel(300, 200).ToArgb());
                Assert.Equal(Color.Black.ToArgb(), frame.GetPixel(500, 200).ToArgb());
                for (int i = 0; i < 4; i++)
                {
                    type.GetMethod("OnKeyUp", flags)!.Invoke(viewer, [new KeyEventArgs(Keys.Space)]);
                    Assert.Equal(true, back.GetValue(viewer));
                    type.GetMethod("ProcessCmdKey", flags)!.Invoke(viewer, [new Message(), Keys.Space]);
                    Assert.Equal(false, back.GetValue(viewer));
                    Assert.Equal(.5, progress.GetValue(viewer));
                }
                Paint(1);
                Assert.Equal(Color.Red.ToArgb(), frame.GetPixel(500, 200).ToArgb());
                viewer.Dispose();
                Assert.Throws<ArgumentException>(() => preview.Width);
            }
            finally { session.DisposeSync(); }
        }
        finally { root.Delete(true); }
    });

    [Fact]
    public Task WheelRetargetsAroundPointerAndStopsAtBounds() => RunSta(() =>
    {
        var root = Directory.CreateTempSubdirectory("SkimmerWheel-");
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "0.png"), "placeholder");
            var session = FolderSession.Open(root.FullName, 0, false, default);
            try
            {
                using var viewer = new ViewerForm(session, 0, Screen.PrimaryScreen!) { ClientSize = new Size(600, 400) };
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var type = typeof(ViewerForm);
                var picture = new LoadedImage { Bmp = new Bitmap(900, 600), OrigW = 900, OrigH = 600 };
                type.GetField("full", flags)!.SetValue(viewer, picture);
                void Wheel(int delta) => type.GetMethod("ZoomAt", flags)!.Invoke(viewer, [new Point(420, 200), delta]);
                void Tick(double seconds) => type.GetMethod("AdvanceZoom", flags)!.Invoke(viewer, [seconds]);
                double Read(string field) => (double)type.GetField(field, flags)!.GetValue(viewer)!;
                Wheel(120);
                Tick(.016);
                double first = Read("zoom");
                Assert.InRange(first, 2d / 3 + .00001, .67);
                Wheel(240);
                Assert.Equal(first, Read("zoom"));
                Assert.Equal(2d / 3 * Math.Pow(1.12, 3), Read("targetZoom"), 6);
                Tick(.03);
                Assert.Equal(180, (120 - Read("panX")) / Read("zoom"), 6);
                Wheel(12000);
                Tick(1);
                Assert.Equal(8, Read("zoom"));
                Wheel(-12000);
                Tick(1);
                Assert.Equal(0, Read("zoom"));
                Assert.Equal(0, Read("panX"));
            }
            finally { session.DisposeSync(); }
        }
        finally { root.Delete(true); }
    });

    [Fact]
    public void ToggleZoomReversesWithoutOvershoot()
    {
        double speed = 0;
        double first = ViewerForm.StepScale(0.95, 1.14, ref speed, .016);
        Assert.InRange(first, .951, .99);
        double resting = 0;
        double next = ViewerForm.StepScale(first, 1.4, ref speed, .016);
        Assert.True(next > ViewerForm.StepScale(first, 1.4, ref resting, .016));
        Assert.InRange(ViewerForm.StepScale(next, .8, ref speed, .016), .801, next - .001);
        Assert.Equal(.8, ViewerForm.StepScale(next, .8, ref speed, .5));
        Assert.Equal(-.25, ViewerForm.AnchorPan(0, 1, 1.25, 1200, 1000));
    }

    [Theory]
    [InlineData(60)]
    [InlineData(100)]
    [InlineData(120)]
    [InlineData(160)]
    [InlineData(180)]
    public void SteadyWheelDoesNotBrakeBetweenNotches(int intervalMs)
    {
        var motion = new WheelMotion();
        double scale = .5, goal = scale;
        var speeds = new List<double>();
        for (int ms = 0; ms < 1200; ms++)
        {
            if (ms % intervalMs == 0) goal = motion.Push(scale, goal, .5, 120);
            double next = motion.Advance(goal, .001);
            Assert.InRange(next, scale, goal);
            if (ms >= 350) speeds.Add(Math.Log(next / scale));
            scale = next;
        }
        Assert.True(speeds.Min() > speeds.Max() * .89);
        Assert.Equal(goal, motion.Advance(goal, .35));
        Assert.False(motion.Active);
    }

    [Fact]
    public void WheelReversesAtVisibleScaleAndPreservesFractionalInput()
    {
        var motion = new WheelMotion();
        double goal = motion.Push(1, 1, .5, 240);
        double current = motion.Advance(goal, .08);
        goal = motion.Push(current, goal, .5, -30);
        Assert.Equal(current / Math.Pow(1.12, .25), goal, 10);
        Assert.Equal(current, motion.Advance(goal, 0), 10);
        Assert.InRange(motion.Advance(goal, .02), goal, current - .000001);
        Assert.Equal(goal, motion.Advance(goal, .4));
        for (int i = 0; i < 4; i++) goal = motion.Push(1, i == 0 ? 1 : goal, .5, 30);
        Assert.Equal(1.12, goal, 10);
        motion.Reset();
        Assert.False(motion.Active);
    }

    [Fact]
    public void QuickPreviewCanReverseBeforeItFinishes()
    {
        double p = ViewerForm.AdvanceReveal(0, false, .06);
        Assert.Equal(.25, p, 6);
        p = ViewerForm.AdvanceReveal(p, true, .018);
        Assert.Equal(.15, p, 6);
        Assert.Equal(1, ViewerForm.AdvanceReveal(p, false, .3));
        Assert.Equal(0, ViewerForm.AdvanceReveal(p, true, .04));
    }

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
                    pan.SetValue(viewer, 21d);
                    viewer.SwapSession(next, delta);
                    Assert.Equal(2, viewer.CurrentIndex);
                    Assert.Same(loaded, image.GetValue(viewer));
                    Assert.Equal(21d, pan.GetValue(viewer));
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
