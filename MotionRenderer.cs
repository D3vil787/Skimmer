using System.Drawing.Imaging;
using Vortice;
using Vortice.Direct2D1;
using Color4 = Vortice.Mathematics.Color4;
using SizeI = Vortice.Mathematics.SizeI;
using PixelFormat = Vortice.DCommon.PixelFormat;

namespace Skimmer;

// Each target stays on the thread owning its HWND. Retain one photo texture
// across frames, independently of the viewer's neighbour cache.
sealed class MotionRenderer : IDisposable
{
    // A shared factory keeps the Direct3D device alive between Quick Views.
    static readonly Lazy<ID2D1Factory> Factory = new(() =>
        D2D1.D2D1CreateFactory<ID2D1Factory>(FactoryType.MultiThreaded));
    readonly ID2D1HwndRenderTarget target;
    ID2D1Bitmap texture;
    Bitmap source;

    public static void WarmUp()
    {
        try
        {
            // Use a tiny hidden HWND on this worker, never the grid's HWND.
            var host = new NativeWindow();
            host.CreateHandle(new CreateParams { Width = 1, Height = 1, Style = unchecked((int)0x80000000) });
            try { using var renderer = new MotionRenderer(host.Handle, new Size(1, 1)); }
            finally { host.DestroyHandle(); }
        }
        catch (Exception) { /* Optional; viewer can still use GDI+. */ }
    }

    public MotionRenderer(IntPtr window, Size size)
    {
        target = Factory.Value.CreateHwndRenderTarget(new RenderTargetProperties(RenderTargetType.Hardware,
            PixelFormat.Unknown, 96, 96, RenderTargetUsage.None, FeatureLevel.Default),
            new HwndRenderTargetProperties
            {
                Hwnd = window, PixelSize = new SizeI(size.Width, size.Height),
                PresentOptions = PresentOptions.Immediately
            });
    }

    ID2D1Bitmap Upload(Bitmap bmp)
    {
        var bits = bmp.LockBits(new Rectangle(Point.Empty, bmp.Size), ImageLockMode.ReadOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            var format = new PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied);
            return target.CreateBitmap(new SizeI(bmp.Width, bmp.Height), bits.Scan0, checked((uint)bits.Stride),
                new BitmapProperties(format, 96, 96));
        }
        finally { bmp.UnlockBits(bits); }
    }

    public void Draw(Bitmap image, RectangleF rect, Bitmap bar, int bottom)
    {
        if (source != image)
        {
            var next = Upload(image);
            texture?.Dispose();
            texture = next;
            source = image;
        }
        using var label = bar == null ? null : Upload(bar);
        target.BeginDraw();
        target.Clear(new Color4(0f, 0f, 0f, 1f));
        target.DrawBitmap(texture, new RawRectF(rect.Left, rect.Top, rect.Right, rect.Bottom),
            1, BitmapInterpolationMode.Linear, null);
        if (label != null)
            target.DrawBitmap(label, new RawRectF(0, bottom - bar.Height, bar.Width, bottom),
                1, BitmapInterpolationMode.NearestNeighbor, null);
        target.EndDraw().CheckError();
    }

    public void Dispose()
    {
        texture?.Dispose();
        target.Dispose();
    }
}
