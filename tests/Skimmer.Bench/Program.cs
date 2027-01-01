using System.Diagnostics;
using System.Drawing.Imaging;
using Skimmer;

// One process per size so PeakWorkingSet64 is independent of earlier runs.
int count = int.Parse(args.Single());
if (count is < 1 or > 100000) throw new ArgumentOutOfRangeException(nameof(count));
var root = Directory.CreateTempSubdirectory("SkimmerBench-");
var dir = root.FullName;
Environment.SetEnvironmentVariable("TMP", dir);
Environment.SetEnvironmentVariable("TEMP", dir);
var key = FolderStore.KeyFor(dir);
try
{
    using var bitmap = new Bitmap(640, 480);
    using var stream = new MemoryStream();
    using (var g = Graphics.FromImage(bitmap))
    {
        g.Clear(Color.SteelBlue);
        g.FillEllipse(Brushes.Orange, 50, 60, 250, 300);
    }
    bitmap.Save(stream, ImageFormat.Jpeg);
    var bytes = stream.ToArray();
    for (int i = 0; i < count; i++)
        File.WriteAllBytes(Path.Combine(dir, $"img{i}.jpg"), bytes);

    long Open(bool cold)
    {
        var sw = Stopwatch.StartNew();
        var session = FolderSession.Open(dir, 0, false, default);
        try
        {
            long list = sw.ElapsedMilliseconds;
            if (session.MissingAtOpen != (cold ? count : 0)) throw new Exception("Unexpected cache state");
            var visible = Enumerable.Range(0, Math.Min(40, count)).ToArray();
            session.SetVisibleRange(0, visible.Length - 1);
            session.Request(visible);
            session.Start();
            var seen = new HashSet<int>();
            while (seen.Count < visible.Length || session.Done < session.MissingAtOpen)
            {
                while (session.TryTakeResult(out var r))
                {
                    r.Bmp?.Dispose();
                    if (r.Failed) throw new Exception("Failed thumbnail");
                    if (seen.Add(r.GridIndex) && seen.Count == visible.Length)
                        Console.Write($"{(cold ? "cold" : "warm")}List={list} screen={sw.ElapsedMilliseconds} ");
                }
                if (sw.Elapsed > TimeSpan.FromMinutes(10)) throw new TimeoutException();
                Thread.Sleep(1);
            }
            return sw.ElapsedMilliseconds;
        }
        finally { session.DisposeSync(); }
    }
    Console.Write($"N={count} ");
    Console.Write($"index={Open(true)} ");
    Open(false);
    var current = FolderSession.Open(dir, 0, false, default);
    var timings = new List<double>();
    try
    {
        for (int i = 0; i < 7; i++)
        {
            string path = Path.Combine(dir, $"add{i}.jpg");
            File.WriteAllBytes(path, bytes);
            var sw = Stopwatch.StartNew();
            var next = current.Refresh([path], 0, false, default);
            timings.Add(sw.Elapsed.TotalMilliseconds);
            current.DisposeSync();
            current = next;
            if (current.Files.Length != count + i + 1) throw new Exception("Lost file");
        }
    }
    finally { current.DisposeSync(); }
    Console.WriteLine($"refreshMedian={timings.Order().ElementAt(3):F2} peakMiB={Process.GetCurrentProcess().PeakWorkingSet64 / 1048576}");
}
finally
{
    root.Delete(true);
    foreach (string ext in new[] { ".idx", ".dat" }) File.Delete(Path.Combine(AppPaths.CacheDir, key + ext));
}
