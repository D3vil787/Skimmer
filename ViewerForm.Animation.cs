using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace Skimmer;

sealed partial class ViewerForm
{
    MotionRenderer gpu;
    bool software, animating;
    bool useOriginal;
    int generation;
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmFlush();
    long lastFrame;
    Rectangle origin;
    double reveal;
    bool retracting;
    double targetZoom, targetX, targetY, velocity;
    readonly WheelMotion wheel = new();
    bool zooming;

    public void SetQuickSource((Rectangle Bounds, Bitmap Preview) source)
    {
        origin = source.Bounds;
        if (!origin.IntersectsWith(screen))
            origin = new Rectangle(screen.Left + screen.Width / 2 - 40, screen.Top + screen.Height / 2 - 40, 80, 80);
        origin.Offset(-screen.Left, -screen.Top);
        preview = source.Preview;
        previewIndex = index;
    }

    static bool WaitForRefresh()
    {
        try { return DwmFlush() == 0; }
        catch (DllNotFoundException) { return false; }
    }

    async void StartAnimation()
    {
        if (animating || closing || !IsHandleCreated) return;
        animating = true;
        // Keep detail on subsequent zooms when the original is already decoded.
        // Limit the extra texture to 64 MiB; larger originals stay in system RAM.
        useOriginal = full != null && (long)full.Bmp.Width * full.Bmp.Height <= 16 * 1024 * 1024;
        int run = ++generation;
        if (!software && gpu == null)
        {
            try { gpu = new MotionRenderer(Handle, ClientSize); }
            catch (Exception) { software = true; }
        }
        lastFrame = Stopwatch.GetTimestamp();
        // Only one pending refresh. Don't block the input thread waiting for
        // the compositor or accumulate callbacks when painting runs late.
        int fastTicks = 0;
        while (animating && !closing && run == generation)
        {
            bool synced = await Task.Run(WaitForRefresh);
            // Some remote desktops return immediately without a real vblank.
            fastTicks = Stopwatch.GetElapsedTime(lastFrame).TotalMilliseconds < 1 ? fastTicks + 1 : 0;
            if (!synced || fastTicks >= 2) await Task.Delay(8);
            if (closing || !animating || run != generation) return;
            AdvanceFrame();
            if (!closing && animating) Update();
        }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        generation++;
        animating = false;
        gpu?.Dispose();
        gpu = null;
        base.OnHandleDestroyed(e);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (zooming || retracting) StartAnimation();
    }

    void SetRetracting(bool value)
    {
        if (closing || retracting == value) return;
        retracting = value;
        StartAnimation();
    }

    internal static double AdvanceReveal(double value, bool back, double seconds)
        => Math.Clamp(value + seconds / (back ? -0.18 : 0.24), 0, 1);

    void AdvanceFrame()
    {
        long now = Stopwatch.GetTimestamp();
        double seconds = Stopwatch.GetElapsedTime(lastFrame, now).TotalSeconds;
        lastFrame = now;
        if (quick && (retracting || reveal < 1))
        {
            // Wait for the first bitmap on a cold cache, but always allow release.
            if (!retracting && preview == null && !cache.ContainsKey(index) && !failed.Contains(index))
            {
                animating = false;
                return;
            }
            reveal = AdvanceReveal(reveal, retracting, seconds);
            if (retracting && reveal == 0) { animating = false; Close(); return; }
            Opacity = 1 - Math.Pow(1 - reveal, 3);
        }
        if (zooming) AdvanceZoom(seconds);
        if (!zooming && (!quick || reveal == 1 && !retracting)) animating = false;
        Invalidate();
    }

    double FitScale(LoadedImage image) => Math.Min((double)ClientSize.Width / image.OrigW,
        (double)ClientSize.Height / image.OrigH);

    void AnimateZoom(double scale, double x, double y, bool fromWheel = false)
    {
        if (!fromWheel) wheel.Reset();
        targetZoom = scale;
        targetX = x;
        targetY = y;
        dragging = false;
        var image = full ?? cache.GetValueOrDefault(index);
        if (image == null)
        {
            zoom = scale;
            panX = x;
            panY = y;
            zooming = false;
            Invalidate();
            return;
        }
        if (!zooming || fromWheel) velocity = 0;
        if (zoom == 0) zoom = FitScale(image);
        zooming = true;
        StartAnimation();
    }

    // Critically damped motion for Z and middle-click.
    internal static double StepScale(double current, double goal, ref double speed, double seconds)
    {
        const double rate = 36;
        double gap = Math.Log(goal / current);
        double v = Math.Clamp(speed * Math.Sign(gap), 0, rate * Math.Abs(gap)) * Math.Sign(gap);
        double decay = Math.Exp(-rate * seconds);
        double remaining = (gap + (rate * gap - v) * seconds) * decay;
        speed = (v + rate * (rate * gap - v) * seconds) * decay;
        return Math.Abs(remaining) < 0.00015 ? goal : goal * Math.Exp(-remaining);
    }

    void AdvanceZoom(double seconds)
    {
        var image = full ?? cache.GetValueOrDefault(index);
        double goal = targetZoom == 0 ? FitScale(image) : targetZoom;
        double next = wheel.Active ? wheel.Advance(goal, seconds) : StepScale(zoom, goal, ref velocity, seconds);
        double fraction = next == goal ? 1 : (next - zoom) / (goal - zoom);
        panX += (targetX - panX) * fraction;
        panY += (targetY - panY) * fraction;
        zooming = next != goal;
        if (!zooming) wheel.Reset();
        zoom = zooming ? next : targetZoom;
    }

    RectangleF FrameBounds(RectangleF rect)
    {
        bool transition = quick && reveal < 1;
        if (transition)
        {
            float t = (float)(reveal * reveal * (3 - 2 * reveal));
            float scale = Math.Min(origin.Width / rect.Width, origin.Height / rect.Height);
            float w = rect.Width * (scale + (1 - scale) * t);
            float h = rect.Height * (scale + (1 - scale) * t);
            float x = origin.X + origin.Width / 2f, y = origin.Y + origin.Height / 2f;
            rect = new RectangleF(x + (rect.X + rect.Width / 2 - x) * t - w / 2,
                y + (rect.Y + rect.Height / 2 - y) * t - h / 2, w, h);
        }
        return rect;
    }

    void DrawFrame(Graphics g, Bitmap bmp, RectangleF rect, bool crisp)
    {
        rect = FrameBounds(rect);
        if (g == null)
        {
            using var bar = overlay && (!quick || reveal == 1) ? MotionOverlay() : null;
            gpu.Draw(bmp, rect, bar, ClientSize.Height);
            return;
        }
        bool transition = quick && reveal < 1;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.InterpolationMode = transition || zooming ? InterpolationMode.Bilinear
            : crisp ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
        g.DrawImage(bmp, rect);
    }
}
