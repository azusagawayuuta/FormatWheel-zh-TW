using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace FormatWheel.Win;

/// The monitor's pixels, grabbed before the overlay covers it.
sealed class ScreenCapture
{
    public readonly int Width, Height;
    readonly byte[] bgra;

    ScreenCapture(int w, int h, byte[] pixels) { Width = w; Height = h; bgra = pixels; }

    /// No CAPTUREBLT, so the layered window holding the dragged file's thumbnail isn't baked into the picture.
    public static ScreenCapture? Grab(Monitor m)
    {
        try
        {
            int w = m.Bounds.Width, h = m.Bounds.Height;
            using var bmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
                g.CopyFromScreen(m.Bounds.Left, m.Bounds.Top, 0, 0, new System.Drawing.Size(w, h), System.Drawing.CopyPixelOperation.SourceCopy);
            var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            var pixels = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * w * 4, w * 4);
            bmp.UnlockBits(data);
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            return new ScreenCapture(w, h, pixels);
        }
        catch (Exception e)
        {
            Log.Write($"capture failed: {e.Message}");
            return null;
        }
    }

    public BitmapSource Raw()
    {
        var src = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgr32, null, bgra, Width * 4);
        src.Freeze();
        return src;
    }

    /// Blurred, a little desaturated and darker (same recipe as the snapshot backdrop), at quarter size.
    public BitmapSource Blurred(double scale)
    {
        const int down = 4;
        int sw = Math.Max(1, Width / down), sh = Math.Max(1, Height / down);
        var info = new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var handle = GCHandle.Alloc(bgra, GCHandleType.Pinned);
        try
        {
            using var full = new SKBitmap();
            full.InstallPixels(info, handle.AddrOfPinnedObject(), Width * 4);
            using var small = new SKBitmap(new SKImageInfo(sw, sh, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var c = new SKCanvas(small))
            {
                float s = 0.75f, b = -0.06f;
                float[] m =
                {
                    0.2126f * (1 - s) + s, 0.7152f * (1 - s), 0.0722f * (1 - s), 0, b,
                    0.2126f * (1 - s), 0.7152f * (1 - s) + s, 0.0722f * (1 - s), 0, b,
                    0.2126f * (1 - s), 0.7152f * (1 - s), 0.0722f * (1 - s) + s, 0, b,
                    0, 0, 0, 1, 0,
                };
                var sigma = (float)(15 * scale / down);
                using var paint = new SKPaint
                {
                    ImageFilter = SKImageFilter.CreateColorFilter(SKColorFilter.CreateColorMatrix(m), SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp)),
                };
                using var image = SKImage.FromBitmap(full);
                c.DrawImage(image, SKRect.Create(0, 0, sw, sh), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
            }
            var bytes = small.Bytes;
            var src = BitmapSource.Create(sw, sh, 96, 96, PixelFormats.Pbgra32, null, bytes, sw * 4);
            src.Freeze();
            return src;
        }
        finally { handle.Free(); }
    }
}
