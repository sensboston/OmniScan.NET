using System;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Leptonica;

namespace OmniScan.Net.Store;

/// <summary>
/// The TRIAL mark: the word across the image along its diagonal, gray and half transparent, so the scan
/// can still be judged. The original image is not changed.
/// </summary>
public static class Watermark
{
    public const string Text = "TRIAL";

    /// <summary>The word takes this part of the image's diagonal.</summary>
    private const double Length = 0.7;

    private const double Opacity = 0.35;
    private const int Ink = 128;

    /// <summary>The word as an alpha mask, drawn once by WPF (on a thread of its own: drawing needs STA).</summary>
    private static readonly Lazy<(byte[] Alpha, int Width, int Height)> Mask = new(DrawMask, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>A copy of the image with the mark; black &amp; white images become gray, palettes become color.</summary>
    public static Pix Apply(Pix image)
    {
        Pix pix = image.Depth == 32 || (image.Depth == 8 && image.Colormap is null) ? Pix.Copy(null, image)
            : image.Depth == 1 ? image.ConvertTo8(false)
            : image.ConvertTo32();
        pix.CopySpp(image);
        if (image.XRes > 0)
            pix.SetResolution(image.XRes, image.YRes > 0 ? image.YRes : image.XRes);

        (byte[] alpha, int mw, int mh) = Mask.Value;
        int w = pix.Width, h = pix.Height, wpl = pix.Wpl;
        double angle = Math.Atan2(h, w), cos = Math.Cos(angle), sin = Math.Sin(angle);
        double scale = mw / (Length * Math.Sqrt((double)w * w + (double)h * h));   // mask pixels per image pixel
        double cx = w / 2.0, cy = h / 2.0;

        // Only the rows and columns the turned word can reach.
        double halfW = mw / 2.0 / scale, halfH = mh / 2.0 / scale;
        double reachX = halfW * cos + halfH * sin, reachY = halfW * sin + halfH * cos;
        int x0 = Math.Max(0, (int)(cx - reachX)), x1 = Math.Min(w - 1, (int)(cx + reachX) + 1);
        int y0 = Math.Max(0, (int)(cy - reachY)), y1 = Math.Min(h - 1, (int)(cy + reachY) + 1);

        uint[] data = pix.Data;
        bool color = pix.Depth == 32;
        for (int y = y0; y <= y1; y++)
        {
            double dy = y - cy;
            int row = y * wpl;
            for (int x = x0; x <= x1; x++)
            {
                double dx = x - cx;
                // Along the word (rising to the right) and across it, in mask pixels.
                double u = (dx * cos - dy * sin) * scale + mw / 2.0;
                double v = (dx * sin + dy * cos) * scale + mh / 2.0;
                if (u < 0 || v < 0 || u >= mw - 1 || v >= mh - 1)
                    continue;
                double a = Sample(alpha, mw, u, v) * Opacity;
                if (a <= 0)
                    continue;

                if (color)
                {
                    uint p = data[row + x];
                    uint r = Blend((p >> 24) & 0xff, a), g = Blend((p >> 16) & 0xff, a), b = Blend((p >> 8) & 0xff, a);
                    data[row + x] = (r << 24) | (g << 16) | (b << 8) | (p & 0xff);
                }
                else
                {
                    int word = row + (x >> 2), shift = 24 - 8 * (x & 3);
                    uint p = data[word];
                    uint gray = Blend((p >> shift) & 0xff, a);
                    data[word] = (p & ~(0xffu << shift)) | (gray << shift);
                }
            }
        }

        return pix;
    }

    private static uint Blend(uint value, double a) => (uint)Math.Round(value + (Ink - (double)value) * a);

    /// <summary>Bilinear sample of the mask, 0..1.</summary>
    private static double Sample(byte[] alpha, int width, double u, double v)
    {
        int x = (int)u, y = (int)v;
        double fx = u - x, fy = v - y;
        int i = y * width + x;
        double top = alpha[i] + (alpha[i + 1] - alpha[i]) * fx;
        double bottom = alpha[i + width] + (alpha[i + width + 1] - alpha[i + width]) * fx;
        return (top + (bottom - top) * fy) / 255.0;
    }

    private static (byte[], int, int) DrawMask()
    {
        (byte[], int, int) result = default;
        Thread thread = new(() =>
        {
            FormattedText text = new(Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal),
                320, Brushes.White, 1.0);
            int width = (int)Math.Ceiling(text.Width) + 8, height = (int)Math.Ceiling(text.Height) + 8;
            DrawingVisual visual = new();
            using (DrawingContext dc = visual.RenderOpen())
                dc.DrawText(text, new Point(4, 4));
            RenderTargetBitmap bitmap = new(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            byte[] bgra = new byte[width * height * 4];
            bitmap.CopyPixels(bgra, width * 4, 0);
            byte[] alpha = new byte[width * height];
            for (int i = 0; i < alpha.Length; i++)
                alpha[i] = bgra[i * 4 + 3];
            result = (alpha, width, height);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return result;
    }
}
