using Xunit;

namespace Skimmer.Tests;

public class BrowserTests
{
    [Fact]
    public void SettingsCenterUsesFinalOuterSize()
    {
        var work = new Rectangle(0, 0, 3440, 1392);
        Assert.Equal(new Point(1423, 16), SettingsForm.DialogLocation(work, new Size(593, 1360), 16, work));
        var owner = new Rectangle(400, 300, 1000, 800);
        Assert.Equal(new Point(600, 350), SettingsForm.DialogLocation(work, new Size(600, 700), 16, owner));
    }

    [Theory]
    [InlineData(0, 0, 1920, 1040, 16, 1750, 950)]
    [InlineData(-1920, 48, 1920, 1032, 24, -2400, -500)]
    [InlineData(80, -1440, 2560, 1440, 32, 2200, -400)]
    [InlineData(0, 0, 1366, 728, 20, 300, 355)]
    public void SettingsStayWithinMonitorWorkArea(int x, int y, int w, int h, int margin, int ownerX, int ownerY)
    {
        var work = new Rectangle(x, y, w, h);
        var owner = new Rectangle(ownerX, ownerY, 1000, 650);
        var size = new Size(593 * margin / 16, h - 2 * margin);
        var location = SettingsForm.DialogLocation(work, size, margin, owner);
        Assert.True(Rectangle.Inflate(work, -margin, -margin).Contains(new Rectangle(location, size)));
    }

    [Fact]
    public void ResumeEnabledAndOtherFolderOptionsDisabledInitially()
    {
        var settings = new AppSettings();
        Assert.True(settings.RememberPosition);
        Assert.False(settings.FolderView);
        Assert.Empty(settings.Archive1);
        Assert.Empty(settings.Archive2);
    }

    [Fact]
    public void FolderHistoryRoundTripsAndHonoursIndependentOptions()
    {
        var dir = Directory.CreateTempSubdirectory("SkimmerPositions-");
        try
        {
            var path = Path.Combine(dir.FullName, "positions.json");
            var history = new FolderHistory(path);
            var position = new GridPosition("photo.jpg", "anchor.jpg", -40);
            var view = new ViewOptions(2, true, 240);
            history.Remember(@"C:\Camera", position, view);
            history.Remember(@"C:\B", position with { Focus = "b.png" }, view with { Size = 100 });
            history.Save();
            history = new FolderHistory(path);
            Assert.Equal(position, history.Position(@"C:\camera\"));
            Assert.Equal(view, history.View(@"C:\camera"));
            Assert.Equal(100, history.View(@"C:\B").Size);
            Assert.Equal("b.png", history.Position(@"C:\B").Focus);
            history.ClearDisabled(new AppSettings { RememberPosition = false, FolderView = true });
            Assert.Null(new FolderHistory(path).Position(@"C:\B"));
            Assert.Equal(view, new FolderHistory(path).View(@"C:\Camera"));
            history.ClearDisabled(new AppSettings { RememberPosition = false });
            Assert.False(File.Exists(path));
            File.WriteAllText(path, "{");
            Assert.Null(new FolderHistory(path).View(@"C:\Camera"));
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData("img2.jpg", 1)]
    [InlineData("IMG10.JPG", 0)]
    [InlineData("img11.jpg", 0)]
    public void MissingFrameUsesNaturalFilenameOrder(string old, int expected)
    {
        FileEntry[] files = [new() { Name = "img10.jpg" }, new() { Name = "img3.jpg" }];
        Assert.Equal(expected, GridPosition.Resolve(files, old));
        Assert.Equal(-1, GridPosition.Resolve([], old));
    }

    [Theory]
    [InlineData("camera_01_20270101182330200_MOTION_DETECTION.jpg", 200)]
    [InlineData("cam_20270101_182330.jpg", 0)]
    [InlineData("cam_20270101-182330039.jpg", 39)]
    public void CameraTimeUsesMilliseconds(string name, int ms)
    {
        Assert.Equal(new DateTime(2027, 1, 1, 18, 23, 30, ms), PhotoNavigation.Time(new FileEntry { Name = name }));
    }

    [Fact]
    public void TimeJumpFindsFirstAtOrAfterEvenWhenReversed()
    {
        FileEntry[] photos = [new() { Name = "20270101120002300.jpg" }, new() { Name = "20270101120002040.jpg" },
            new() { Name = "20270101120000000.jpg" }];
        var time = new DateTime(2027, 1, 1, 12, 0, 0);
        Assert.Equal(2, PhotoNavigation.AtOrAfter(photos, time));
        Assert.Equal(1, PhotoNavigation.AtOrAfter(photos, time.AddSeconds(1)));
        Assert.Equal(1, PhotoNavigation.AtOrAfter(photos, time.AddSeconds(2)));
        Assert.Equal(-1, PhotoNavigation.AtOrAfter(photos, time.AddSeconds(3)));
        var invalid = new FileEntry { Name = "20270230120000.jpg", Mtime = DateTime.UtcNow.Ticks };
        Assert.Equal(invalid.Modified, PhotoNavigation.Time(invalid));
    }

    [Fact]
    public void PointerRemainsOverSamePixelExceptAtImageBoundary()
    {
        Assert.Equal(-100, ViewerForm.AnchorPan(0, 100, 2, 3000, 1000));
        Assert.Equal(0, ViewerForm.AnchorPan(-100, 100, 0.5, 1500, 1000));
        Assert.Equal(0, ViewerForm.AnchorPan(20, 100, 2, 800, 1000));
        Assert.Equal(-50, ViewerForm.AnchorPan(0, 300, 2, 1100, 1000));
    }
}
