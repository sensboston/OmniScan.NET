using System;
using System.Collections.Generic;
using System.Linq;
using Leptonica;

namespace OmniScan.Net.Imaging;

/// <summary>Cutting rotated objects out of a page, deskew and text orientation.</summary>
public static class PageTools
{
    /// <summary>Cuts a rotated rectangle out of the page and turns it straight.</summary>
    public static Pix Extract(Pix page, RotatedRect r, bool straighten = true)
    {
        if (!straighten || Math.Abs(r.Angle) < 0.05)
        {
            (double X, double Y)[] corners = r.Corners();
            double minX = Math.Max(0, Min(corners, c => c.X)), minY = Math.Max(0, Min(corners, c => c.Y));
            double maxX = Math.Min(page.Width, Max(corners, c => c.X)), maxY = Math.Min(page.Height, Max(corners, c => c.Y));
            return Clip(page, (int)Math.Round(minX), (int)Math.Round(minY),
                (int)Math.Round(maxX - minX), (int)Math.Round(maxY - minY));
        }

        // Clip a square around the object first, so the rotation works on as few pixels as possible.
        double half = Math.Sqrt(r.Width * r.Width + r.Height * r.Height) / 2 + 4;
        int x0 = (int)Math.Max(0, r.Cx - half), y0 = (int)Math.Max(0, r.Cy - half);
        int x1 = (int)Math.Min(page.Width, r.Cx + half), y1 = (int)Math.Min(page.Height, r.Cy + half);
        Pix clip = Clip(page, x0, y0, x1 - x0, y1 - y0);

        double rad = r.Angle * Math.PI / 180;
        Pix rotated = Rotate(clip, -rad);

        // Rotation is about the clip center; find where the object center went.
        double dx = r.Cx - x0 - clip.Width / 2.0, dy = r.Cy - y0 - clip.Height / 2.0;
        double c = Math.Cos(-rad), s = Math.Sin(-rad);
        double nx = dx * c - dy * s + rotated.Width / 2.0;
        double ny = dx * s + dy * c + rotated.Height / 2.0;
        return Clip(rotated, (int)Math.Round(nx - r.Width / 2), (int)Math.Round(ny - r.Height / 2),
            (int)Math.Round(r.Width), (int)Math.Round(r.Height));
    }

    /// <summary>
    /// Cuts away a light fringe along the edges of a cut-out photo: the white border of a print or
    /// the lid showing through a slightly loose crop. A side is trimmed while its outermost row or
    /// column is mostly light and unsaturated, at most <paramref name="maxShare"/> of the size, so a
    /// bright sky reaching the edge is not eaten.
    /// </summary>
    public static Pix TrimLightBorder(Pix image, double maxShare = 0.03)
    {
        if (image.Depth != 32 && image.Depth != 8)
            return image;

        int w = image.Width, h = image.Height;
        byte[] gray = new byte[w * h];
        byte[] sat = new byte[w * h];
        PixelAccess.ReadGrayAndSaturation(image, gray, sat);

        bool Light(int x, int y) => gray[y * w + x] >= LightGray && sat[y * w + x] <= LightSaturation;

        double RowShare(int y, int x0, int x1)
        {
            int n = 0;
            for (int x = x0; x < x1; x++)
                n += Light(x, y) ? 1 : 0;
            return (double)n / Math.Max(1, x1 - x0);
        }

        double ColShare(int x, int y0, int y1)
        {
            int n = 0;
            for (int y = y0; y < y1; y++)
                n += Light(x, y) ? 1 : 0;
            return (double)n / Math.Max(1, y1 - y0);
        }

        int maxX = (int)(w * maxShare), maxY = (int)(h * maxShare);
        int top = 0, bottom = h, left = 0, right = w;
        while (top < maxY && RowShare(top, left, right) >= LightRowShare)
            top++;
        while (h - bottom < maxY && RowShare(bottom - 1, left, right) >= LightRowShare)
            bottom--;
        while (left < maxX && ColShare(left, top, bottom) >= LightRowShare)
            left++;
        while (w - right < maxX && ColShare(right - 1, top, bottom) >= LightRowShare)
            right--;

        if (top == 0 && left == 0 && bottom == h && right == w)
            return image;
        return Clip(image, left, top, right - left, bottom - top);
    }

    /// <summary>
    /// Cuts away the dark bands a book leaves along the edges of its page: the cover around it, the
    /// shadow of its thickness where the lid does not lie flat. A side is trimmed while its outermost
    /// line is mostly darker than the paper in the middle of the sheet, at most <see cref="MaxDarkEdge"/>
    /// of the size. A side where paper does not begin within that is left as it is: a colored card or a
    /// dark sheet is not eaten. A sheet cut out with a margin of white lid starts with paper and keeps it.
    /// </summary>
    public static Pix TrimDarkEdges(Pix sheet)
    {
        if (sheet.Depth != 32 && sheet.Depth != 8)
            return sheet;

        int w = sheet.Width, h = sheet.Height;
        byte[] gray = new byte[w * h];
        byte[] sat = new byte[w * h];
        PixelAccess.ReadGrayAndSaturation(sheet, gray, sat);

        // The paper: a light level of the middle of the sheet (most of a page is paper, not ink).
        int[] hist = new int[256];
        for (int y = h / 4; y < h * 3 / 4; y += 2)
            for (int x = w / 4; x < w * 3 / 4; x += 2)
                hist[gray[y * w + x]]++;
        int total = hist.Sum(), seen = 0, paper = 255;
        while (paper > 0 && (seen += hist[paper]) < total * (1 - PaperPercentile))
            paper--;
        int dark = paper - DarkerThanPaper;
        if (dark < MinPaperForEdges - DarkerThanPaper)
            return sheet;

        double RowShare(int y, int x0, int x1)
        {
            int n = 0;
            for (int x = x0; x < x1; x++)
                n += gray[y * w + x] < dark ? 1 : 0;
            return (double)n / Math.Max(1, x1 - x0);
        }

        double ColShare(int x, int y0, int y1)
        {
            int n = 0;
            for (int y = y0; y < y1; y++)
                n += gray[y * w + x] < dark ? 1 : 0;
            return (double)n / Math.Max(1, y1 - y0);
        }

        int maxX = (int)(w * MaxDarkEdge), maxY = (int)(h * MaxDarkEdge);
        int top = 0, bottom = h, left = 0, right = w;
        while (top < maxY && RowShare(top, 0, w) >= DarkLineShare)
            top++;
        if (top == maxY)
            top = 0;
        while (h - bottom < maxY && RowShare(bottom - 1, 0, w) >= DarkLineShare)
            bottom--;
        if (h - bottom == maxY)
            bottom = h;
        while (left < maxX && ColShare(left, top, bottom) >= DarkLineShare)
            left++;
        if (left == maxX)
            left = 0;
        while (w - right < maxX && ColShare(right - 1, top, bottom) >= DarkLineShare)
            right--;
        if (w - right == maxX)
            right = w;

        if (top == 0 && left == 0 && bottom == h && right == w)
            return sheet;
        return Clip(sheet, left, top, right - left, bottom - top);
    }

    /// <summary>Widest dark band trimmed along a side of a page, a share of its size.</summary>
    private const double MaxDarkEdge = 0.12;

    /// <summary>The paper level is the one this share of the middle of the sheet is lighter than or as light as.</summary>
    private const double PaperPercentile = 0.5;

    /// <summary>Levels below the paper for a pixel to be darker than it (ink, cover, shadow).</summary>
    private const int DarkerThanPaper = 45;

    /// <summary>The paper must be at least this light for its edges to be looked at (darker: not a page).</summary>
    private const int MinPaperForEdges = 150;

    /// <summary>A line along a side is a dark band when this share of it is darker than the paper (a line of text: far less).</summary>
    private const double DarkLineShare = 0.5;

    /// <summary>Widest light fringe trimmed by <see cref="TrimFringe"/>, inches (about 0.6 mm).</summary>
    private const double MaxFringe = 0.025;

    /// <summary>How much lighter than the inside a line along an edge is to count as fringe.</summary>
    private const int FringeLighter = 20;

    /// <summary>
    /// Trims the thin light fringe a photo keeps along a side: the frame is found on a small copy of
    /// the bed, so one side may take in a few pixels of the paper's edge, a gradient from light to the
    /// picture that is not white enough for <see cref="TrimLightBorder"/>. Lines along each side are
    /// trimmed while they are clearly lighter than the lines just inside, at most <see cref="MaxFringe"/>.
    /// </summary>
    public static Pix TrimFringe(Pix image, int dpi)
    {
        if (image.Depth != 32 && image.Depth != 8)
            return image;
        int w = image.Width, h = image.Height;
        int max = Math.Max(1, (int)Math.Round(MaxFringe * dpi));
        const int inside = 12;
        if (w < 4 * (max + inside) || h < 4 * (max + inside))
            return image;

        byte[] gray = new byte[w * h];
        byte[] sat = new byte[w * h];
        PixelAccess.ReadGrayAndSaturation(image, gray, sat);
        double Row(int y)
        {
            long sum = 0;
            for (int x = 0; x < w; x++)
                sum += gray[y * w + x];
            return (double)sum / w;
        }

        double Col(int x)
        {
            long sum = 0;
            for (int y = 0; y < h; y++)
                sum += gray[y * w + x];
            return (double)sum / h;
        }

        int Count(Func<int, double> line)
        {
            double reference = 0;
            for (int i = max; i < max + inside; i++)
                reference += line(i);
            reference /= inside;
            int n = 0;
            while (n < max && line(n) > reference + FringeLighter)
                n++;
            return n;
        }

        int top = Count(Row), bottom = Count(y => Row(h - 1 - y));
        int left = Count(Col), right = Count(x => Col(w - 1 - x));
        if (top + bottom + left + right == 0)
            return image;
        return Clip(image, left, top, w - left - right, h - top - bottom);
    }

    /// <summary>Paper this colorful (max - min of its RGB) gives a gray result: see <see cref="WhitenPaper"/>.</summary>
    private const int ColoredPaper = 40;

    /// <summary>From this share of the paper's brightness on, a pixel is white (paper grain, show-through).</summary>
    private const double PaperWhite = 0.88;

    /// <summary>Up to this share of the paper's brightness, a pixel is black.</summary>
    private const double InkBlack = 0.08;

    /// <summary>Channels this far apart (max - min) make a colored mark, left out of the faint print darkening.</summary>
    private const int ColoredMark = 48;

    /// <summary>A little more weight to the middle grays, so that tinted panels and drawings stay readable.</summary>
    private const double MidGray = 1.15;

    /// <summary>
    /// Paper of any color made white, the print on it kept. A flatbed lights the sheet evenly, so the
    /// paper has one color all over: it is found once (the most common color of the sheet) and every
    /// pixel is taken relative to it, then set like a copier does (near the paper: white; the rest
    /// stretched). Unlike a background estimated piece by piece, this keeps large tinted panels (a
    /// heading on a dark band) as they are. On clearly colored paper the result is gray, like a
    /// photocopy: the colors of the print cannot be told under it (yellow paper takes the blue away
    /// from everything, so blue and black look the same), and the channels are mixed in the measure the
    /// paper reflects them. On paper that is only tinted the colors are kept.
    /// </summary>
    /// <param name="paperArea">Where the paper is (null: anywhere on the image), see <see cref="WhitenBedPaper"/>.</param>
    public static Pix WhitenPaper(Pix sheet, PixelBox? paperArea = null) => WhitenPaper(sheet, out _, paperArea);

    /// <summary>The color of the paper on a whole-bed scan (looked for where the objects are), or null.</summary>
    public static PaperTone? BedPaperTone(Pix page) =>
        PaperColor(page, BedAnalyzer.Analyze(page).Content) is { } c ? new PaperTone(c.R, c.G, c.B) : null;

    /// <param name="faint">Where faint print was darkened and how much of the image (null when nothing was).</param>
    /// <param name="tone">The paper's color when it is known already (found before the page was turned).</param>
    public static Pix WhitenPaper(Pix sheet, out FaintArea? faint, PixelBox? paperArea = null, PaperTone? tone = null)
    {
        faint = null;
        if (sheet.Depth is not (8 or 32) || sheet.Colormap is not null || sheet.Width < 64 || sheet.Height < 64
            || (tone is { } t ? (t.R, t.G, t.B) : PaperColor(sheet, paperArea)) is not { } paper)
            return sheet;

        int w = sheet.Width, h = sheet.Height, swpl = sheet.Wpl;
        uint[] src = sheet.Data;
        bool colored = Math.Max(paper.R, Math.Max(paper.G, paper.B)) - Math.Min(paper.R, Math.Min(paper.G, paper.B)) >= ColoredPaper;

        // Brightness relative to the paper for every pixel (each channel counts as much as the paper
        // reflects it), then how dark faint print may become (see FaintPrint).
        double sum = Math.Max(1, paper.R + paper.G + paper.B);
        double[] rr = Relative(paper.R, paper.R / sum), rg = Relative(paper.G, paper.G / sum), rb = Relative(paper.B, paper.B / sum);
        float[] relative = new float[w * h];
        System.Threading.Tasks.Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                uint p = src[y * swpl + (sheet.Depth == 32 ? x : x >> 2)];
                relative[y * w + x] = sheet.Depth == 32
                    ? (float)(rr[p >> 24] + rg[(p >> 16) & 0xff] + rb[(p >> 8) & 0xff])
                    : (float)((p >> (24 - 8 * (x & 3))) & 0xff) / Math.Max(1, paper.R);
            }
        });

        float[] darkness = new float[w * h];
        for (int i = 0; i < darkness.Length; i++)
            darkness[i] = Math.Clamp(1 - relative[i], 0, 1);
        byte[] limit = FaintPrint.Limits(darkness, w, h, sheet.XRes > 0 ? sheet.XRes : 300);
        faint = FaintArea.Of(limit, w, h);
        darkness = null!;

        if (sheet.Depth == 32 && !colored)
        {
            byte[] lr = Levels(paper.R), lg = Levels(paper.G), lb = Levels(paper.B);
            Pix color = Pix.Create(w, h, 32);
            color.SetResolution(sheet.XRes, sheet.YRes);
            uint[] dst = color.Data;
            int cwpl = color.Wpl;
            System.Threading.Tasks.Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    uint p = src[y * swpl + x];
                    // A colored mark (a stamp, a signature in blue ink) is not faint print: its colors stay.
                    int pr = (int)(p >> 24), pg = (int)((p >> 16) & 0xff), pb = (int)((p >> 8) & 0xff);
                    byte l = Math.Max(pr, Math.Max(pg, pb)) - Math.Min(pr, Math.Min(pg, pb)) >= ColoredMark ? (byte)255 : limit[y * w + x];
                    dst[y * cwpl + x] = ((uint)Math.Min(lr[p >> 24], l) << 24) | ((uint)Math.Min(lg[(p >> 16) & 0xff], l) << 16)
                                        | ((uint)Math.Min(lb[(p >> 8) & 0xff], l) << 8);
                }
            });

            return color;
        }

        Pix gray = Pix.Create(w, h, 8);
        gray.SetResolution(sheet.XRes, sheet.YRes);
        uint[] g = gray.Data;
        int gwpl = gray.Wpl;
        System.Threading.Tasks.Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                g[y * gwpl + (x >> 2)] |= (uint)Math.Min(Level(relative[i]), limit[i]) << (24 - 8 * (x & 3));
            }
        });

        return gray;
    }

    /// <summary>A channel value as a share of the paper's, weighted.</summary>
    private static double[] Relative(int paper, double weight)
    {
        double[] t = new double[256];
        for (int v = 0; v < 256; v++)
            t[v] = weight * v / Math.Max(1, paper);
        return t;
    }

    private static byte[] Levels(int paper)
    {
        byte[] t = new byte[256];
        for (int v = 0; v < 256; v++)
            t[v] = Level((double)v / Math.Max(1, paper));
        return t;
    }

    /// <summary>Share of the image left darker than the new black, and lighter than the new white (auto contrast).</summary>
    private const double EnhanceClipDark = 0.005, EnhanceClipLight = 0.001;

    /// <summary>A range of levels narrower than this is a blank or flat image: it is not stretched.</summary>
    private const int EnhanceMinRange = 32;

    /// <summary>
    /// "Enhance": auto contrast, as a photo editor does it. The darkest levels of the image become black
    /// and the lightest white, the rest stretched straight in between, all channels together (so colors
    /// keep their hue: a blue stamp stays blue, a sepia print stays sepia). Gray and color images;
    /// black and white is returned as it is. The alpha of a cut-out shape is kept.
    /// </summary>
    public static Pix Enhance(Pix image)
    {
        if (image.Depth is not (8 or 32) || image.Colormap is not null)
            return image;
        int w = image.Width, h = image.Height, wpl = image.Wpl;
        uint[] data = image.Data;
        bool color = image.Depth == 32;
        long[] counts = new long[256];
        long total = 0;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                uint p = data[y * wpl + (color ? x : x >> 2)];
                if (color)
                {
                    if (image.Spp == 4 && (p & 0xff) == 0)
                        continue;   // transparent around a sticker
                    counts[p >> 24]++;
                    counts[(p >> 16) & 0xff]++;
                    counts[(p >> 8) & 0xff]++;
                    total += 3;
                }
                else
                {
                    counts[(p >> (24 - 8 * (x & 3))) & 0xff]++;
                    total++;
                }
            }
        }

        if (total == 0)
            return image;
        int low = 0, high = 255;
        for (long seen = 0; low < 255 && seen + counts[low] <= total * EnhanceClipDark; low++)
            seen += counts[low];
        for (long seen = 0; high > 0 && seen + counts[high] <= total * EnhanceClipLight; high--)
            seen += counts[high];
        if (high - low < EnhanceMinRange || (low == 0 && high == 255))
            return image;

        byte[] map = new byte[256];
        for (int v = 0; v < 256; v++)
            map[v] = (byte)Math.Clamp((int)Math.Round((v - low) * 255.0 / (high - low)), 0, 255);
        Pix result = Pix.Copy(null, image);
        uint[] dst = result.Data;
        System.Threading.Tasks.Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * wpl + (color ? x : x >> 2);
                uint p = dst[i];
                if (color)
                {
                    dst[i] = ((uint)map[p >> 24] << 24) | ((uint)map[(p >> 16) & 0xff] << 16) | ((uint)map[(p >> 8) & 0xff] << 8) | (p & 0xff);
                }
                else
                {
                    int shift = 24 - 8 * (x & 3);
                    dst[i] = (p & ~(0xffu << shift)) | ((uint)map[(p >> shift) & 0xff] << shift);
                }
            }
        });
        return result;
    }

    /// <summary>
    /// The paper of a whole-bed scan made white (a PDF page, the preview): its color is taken where the
    /// objects on the glass are, not over the whole bed. A sheet smaller than the glass leaves the white
    /// lid around it, and the lid would win as "the most common light color": a yellow invoice would
    /// then count as print on white paper and stay yellow. The lid is lighter than the paper and goes white.
    /// </summary>
    public static Pix WhitenBedPaper(Pix page) => WhitenBedPaper(page, out _);

    /// <inheritdoc cref="WhitenBedPaper(Pix)"/>
    public static Pix WhitenBedPaper(Pix page, out FaintArea? faint) => WhitenPaper(page, out faint, BedAnalyzer.Analyze(page).Content);

    /// <inheritdoc cref="WhitenBedPaper(Pix)"/>
    /// <param name="tone">The paper's color found before the page was straightened (see <see cref="BedPaperTone"/>):
    /// turned, the shadow along the glass edge lies across the page and would join the sheet as one object.</param>
    public static Pix WhitenBedPaper(Pix page, out FaintArea? faint, PaperTone? tone) =>
        tone is null ? WhitenBedPaper(page, out faint) : WhitenPaper(page, out faint, null, tone);

    /// <summary>Brightness relative to the paper (1 = paper) to an output level, as a copier sets it.</summary>
    private static byte Level(double relative)
    {
        double t = Math.Clamp((relative - InkBlack) / (PaperWhite - InkBlack), 0, 1);
        return (byte)Math.Round(Math.Pow(t, MidGray) * 255);
    }

    /// <summary>Share of a sheet that is its paper, at least (a photo is rarely so much of one even color).</summary>
    private const double PaperShare = 0.5;

    /// <summary>Most of the image is one even, light color: a sheet of paper (of any color), not a photo.</summary>
    public static bool LooksLikePaper(Pix image)
    {
        if (PaperColor(image) is not { } paper)
            return false;
        int near = 0, all = 0;
        foreach ((int r, int g, int b) in Samples(image))
        {
            near += Math.Abs(r - paper.R) + Math.Abs(g - paper.G) + Math.Abs(b - paper.B) < 60 ? 1 : 0;
            all++;
        }

        return all > 0 && near >= PaperShare * all;
    }

    /// <summary>
    /// The color of the paper: the most common light color of the sheet (the paper, not the lid around
    /// a smaller sheet or the print); null when nothing light is found.
    /// </summary>
    private static (int R, int G, int B)? PaperColor(Pix sheet, PixelBox? area = null)
    {
        Dictionary<int, List<(int R, int G, int B)>> bins = [];
        foreach ((int R, int G, int B) s in Samples(sheet, area))
        {
            if (Math.Max(s.R, Math.Max(s.G, s.B)) < 100)
                continue;
            int key = ((s.R >> 4) << 8) | ((s.G >> 4) << 4) | (s.B >> 4);
            if (!bins.TryGetValue(key, out List<(int R, int G, int B)>? list))
                bins[key] = list = [];
            list.Add(s);
        }

        if (bins.Count == 0)
            return null;
        List<(int R, int G, int B)> common = bins.Values.MaxBy(l => l.Count)!;
        int Median(Func<(int R, int G, int B), int> channel)
        {
            int[] values = common.Select(channel).Order().ToArray();
            return values[values.Length / 2];
        }

        return (Median(c => c.R), Median(c => c.G), Median(c => c.B));
    }

    /// <summary>
    /// Every fourth pixel in both directions, as R, G, B (gray images: the same value three times);
    /// only inside <paramref name="area"/> when it is given.
    /// </summary>
    private static IEnumerable<(int R, int G, int B)> Samples(Pix image, PixelBox? area = null)
    {
        if (image.Depth is not (8 or 32) || image.Colormap is not null)
            yield break;
        uint[] data = image.Data;
        int w = image.Width, h = image.Height, wpl = image.Wpl;
        int x0 = 0, y0 = 0, x1 = w, y1 = h;
        if (area is { } a)
        {
            x0 = Math.Clamp(a.X, 0, w);
            y0 = Math.Clamp(a.Y, 0, h);
            x1 = Math.Clamp(a.Right, x0, w);
            y1 = Math.Clamp(a.Bottom, y0, h);
        }

        for (int y = y0; y < y1; y += 4)
        {
            for (int x = x0; x < x1; x += 4)
            {
                if (image.Depth == 32)
                {
                    uint p = data[y * wpl + x];
                    yield return ((int)(p >> 24), (int)((p >> 16) & 0xff), (int)((p >> 8) & 0xff));
                }
                else
                {
                    int v = (int)((data[y * wpl + (x >> 2)] >> (24 - 8 * (x & 3))) & 0xff);
                    yield return (v, v, v);
                }
            }
        }
    }

    /// <summary>Paints a band of <paramref name="inches"/> along every edge white (the dark strips at the glass edges).</summary>
    public static Pix WhitenBorder(Pix page, double inches)
    {
        int dpi = page.XRes > 0 ? page.XRes : 300;
        int b = Math.Max(1, (int)(inches * dpi));
        // Palette images (8 bpp gray from some drivers) would get an index, not a color: go true color first.
        Pix copy = page.Colormap is null ? Pix.Copy(null, page) : page.ConvertTo32();
        int w = copy.Width, h = copy.Height, wpl = copy.Wpl;
        uint[] data = copy.Data;
        for (int y = 0; y < h; y++)
        {
            bool rowBand = y < b || y >= h - b;
            for (int x = 0; x < w; x++)
            {
                if (!rowBand && x >= b && x < w - b)
                {
                    x = w - b - 1;
                    continue;
                }

                switch (copy.Depth)
                {
                    case 32:
                        data[y * wpl + x] = 0xFFFFFF00u;
                        break;
                    case 8:
                        data[y * wpl + (x >> 2)] |= 0xFFu << (24 - 8 * (x & 3));
                        break;
                    case 1:
                        data[y * wpl + (x >> 5)] &= ~(0x80000000u >> (x & 31));
                        break;
                }
            }
        }

        return copy;
    }

    /// <summary>Paints everything outside <paramref name="keep"/> white (a sheet's edges, the glass around it).</summary>
    /// <param name="within">Only this part of the page is painted (what will be looked at); null: all of it.</param>
    public static Pix WhitenOutside(Pix page, RotatedRect keep, PixelBox? within = null)
    {
        Pix copy = page.Colormap is null ? Pix.Copy(null, page) : page.ConvertTo32();
        int w = copy.Width, h = copy.Height, wpl = copy.Wpl;
        uint[] data = copy.Data;
        double rad = keep.Angle * Math.PI / 180, c = Math.Cos(rad), s = Math.Sin(rad);
        double hw = keep.Width / 2, hh = keep.Height / 2;
        int x0 = 0, y0 = 0, x1 = w, y1 = h;
        if (within is { } box)
        {
            x0 = Math.Clamp(box.X, 0, w);
            y0 = Math.Clamp(box.Y, 0, h);
            x1 = Math.Clamp(box.Right, 0, w);
            y1 = Math.Clamp(box.Bottom, 0, h);
        }

        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                // Into the rectangle's own axes: inside when both coordinates are within its half sides.
                double dx = x - keep.Cx, dy = y - keep.Cy;
                double u = dx * c + dy * s, v = -dx * s + dy * c;
                if (Math.Abs(u) <= hw && Math.Abs(v) <= hh)
                    continue;
                switch (copy.Depth)
                {
                    case 32:
                        data[y * wpl + x] = 0xFFFFFF00u;
                        break;
                    case 8:
                        data[y * wpl + (x >> 2)] |= 0xFFu << (24 - 8 * (x & 3));
                        break;
                    case 1:
                        data[y * wpl + (x >> 5)] &= ~(0x80000000u >> (x & 31));
                        break;
                }
            }
        }

        return copy;
    }

    /// <summary>
    /// One picture of several lying close (stickers on a sheet) on its own: within <paramref name="window"/>,
    /// whatever drawing lies mostly outside <paramref name="keep"/> (a neighbor reaching in) is painted
    /// white, then everything outside <paramref name="keep"/> grown by <paramref name="margin"/> pixels.
    /// </summary>
    public static Pix KeepOnly(Pix page, RotatedRect keep, PixelBox window, double margin)
    {
        Pix copy = page.Colormap is null ? Pix.Copy(null, page) : page.ConvertTo32();
        int pw = copy.Width, ph = copy.Height;
        int x0 = Math.Clamp(window.X, 0, pw), y0 = Math.Clamp(window.Y, 0, ph);
        int w = Math.Clamp(window.Right, 0, pw) - x0, h = Math.Clamp(window.Bottom, 0, ph) - y0;
        if (w > 0 && h > 0 && copy.ClipRectangle(Box.Create(x0, y0, w, h), out _) is { } clip)
        {
            byte[] gray = new byte[w * h], sat = new byte[w * h];
            PixelAccess.ReadGrayAndSaturation(clip, gray, sat);
            double rad = keep.Angle * Math.PI / 180, c = Math.Cos(rad), s = Math.Sin(rad);
            bool Inside(int x, int y)
            {
                double dx = x0 + x - keep.Cx, dy = y0 + y - keep.Cy;
                return Math.Abs(dx * c + dy * s) <= keep.Width / 2 && Math.Abs(-dx * s + dy * c) <= keep.Height / 2;
            }

            // Drawing: darker or more colored than the backing. Each connected piece is the picture's
            // when most of it lies inside the frame.
            int[] label = new int[w * h];
            Stack<int> todo = new();
            List<int> piece = [];
            int next = 0;
            for (int start = 0; start < w * h; start++)
            {
                if (label[start] != 0 || !(gray[start] < PieceGray || sat[start] > PieceSaturation))
                    continue;
                next++;
                piece.Clear();
                label[start] = next;
                todo.Push(start);
                int inside = 0;
                while (todo.Count > 0)
                {
                    int i = todo.Pop();
                    piece.Add(i);
                    int px = i % w, py = i / w;
                    if (Inside(px, py))
                        inside++;
                    for (int ny = Math.Max(0, py - 1); ny <= Math.Min(h - 1, py + 1); ny++)
                    {
                        for (int nx = Math.Max(0, px - 1); nx <= Math.Min(w - 1, px + 1); nx++)
                        {
                            int n = ny * w + nx;
                            if (label[n] == 0 && (gray[n] < PieceGray || sat[n] > PieceSaturation))
                            {
                                label[n] = next;
                                todo.Push(n);
                            }
                        }
                    }
                }

                if (inside * 2 < piece.Count)
                {
                    foreach (int i in piece)
                        SetWhite(copy, x0 + i % w, y0 + i / w);
                }
            }
        }

        return WhitenOutside(copy, keep.Shrink(-margin), window);
    }

    /// <summary>Drawing as told from a sticker sheet's backing: darker than this, or more colored.</summary>
    private const int PieceGray = 200, PieceSaturation = 60;

    private static void SetWhite(Pix pix, int x, int y)
    {
        uint[] data = pix.Data;
        int wpl = pix.Wpl;
        switch (pix.Depth)
        {
            case 32:
                data[y * wpl + x] = 0xFFFFFF00u;
                break;
            case 8:
                data[y * wpl + (x >> 2)] |= 0xFFu << (24 - 8 * (x & 3));
                break;
        }
    }

    private const int LightGray = 215;
    private const int LightSaturation = 30;
    private const double LightRowShare = 0.6;

    /// <summary>Text-line skew in degrees (clockwise positive, the angle to rotate by), or 0 when unsure.</summary>
    public static double FindSkew(Pix page)
    {
        Pix binary = Binarize(page);
        // Leptonica's own sweep covers 7 degrees each way: a slip put on the glass as it came lies
        // further off than that. A wider sweep, the same steps.
        if (!binary.FindSkewSweepAndSearch(out float angle, out float conf, 4, 2, SkewRange, 1.0f, 0.01f)
            || conf < 3.0f || Math.Abs(angle) < 0.1f)
            return 0;
        return angle;
    }

    /// <summary>How far each way the text lines of a page are looked for, degrees.</summary>
    private const float SkewRange = 15.0f;

    /// <summary>Rotates by a small angle (degrees, clockwise positive) keeping the size, filling with white.</summary>
    public static Pix RotateSmall(Pix page, double degrees) =>
        Math.Abs(degrees) < 0.01 ? page : Rotate(page, degrees * Math.PI / 180);

    /// <summary>
    /// Clockwise rotation (0/90/180/270) that makes the text upright, or null when the page has too
    /// little text to tell. <paramref name="minConfidence"/>: Leptonica's 8 for pages, higher for photos.
    /// </summary>
    public static int? FindTextRotation(Pix page, float minConfidence = PageConfidence)
    {
        if (ReadTurn?.Invoke(page) is int byReading)
            return byReading;
        Pix binary = Binarize(page);
        binary.OrientDetect(out float up, out float left, 0, 0);
        int decision = Pix.MakeOrientDecision(up, left, minConfidence, 0, 0);
        int? turn = decision switch
        {
            L.L_TEXT_ORIENT_UP => 0,
            L.L_TEXT_ORIENT_LEFT => 90,
            L.L_TEXT_ORIENT_DOWN => 180,
            L.L_TEXT_ORIENT_RIGHT => 270,
            _ => null,
        };

        // The letter shapes are those of Latin text (ascenders above, descenders below): Cyrillic, whose
        // small letters have mostly descenders, looks upside down to them, and Chinese or Japanese have
        // neither. A turn is made only when reading the page does not say otherwise.
        if (turn is int t and not 0 && ReadingSays?.Invoke(page, t) is bool better)
            return better ? t : 0;

        // Too unsure on a page (a colored or yellowed book spread lying sideways, two languages on it):
        // reading it in the four turns decides. Photos are left as they are rather than read four times.
        if (turn is null && minConfidence <= PageConfidence && ReadWhenUnsure?.Invoke(page) is int read)
            return read;
        return turn;
    }

    /// <summary>Leptonica's confidence for the way up of a page, the default of <see cref="FindTextRotation"/>.</summary>
    private const float PageConfidence = 8.0f;

    /// <summary>
    /// Which way up a page is by reading it in all four turns (clockwise turn, 0 when it reads best as
    /// it is), set by the program to the text recognition of Windows; asked when the letter shapes cannot
    /// tell. Null from it: no text recognition, nothing read.
    /// </summary>
    public static Func<Pix, int?>? ReadWhenUnsure { get; set; }

    /// <summary>
    /// Whether the page reads better turned (true), worse (false) or the reading cannot tell (null); set
    /// by the program to the text recognition of Windows, which knows the scripts of the user's languages.
    /// </summary>
    public static Func<Pix, int, bool?>? ReadingSays { get; set; }

    /// <summary>
    /// Which way up a page is by reading it alone (clockwise turn; 0 when it cannot tell), set by the
    /// program for users of other scripts than Latin: the letter shapes are no help there (upside-down
    /// Cyrillic looks upright to them). Null from it: not for this user, the letter shapes decide.
    /// </summary>
    public static Func<Pix, int?>? ReadTurn { get; set; }

    internal static Pix Binarize(Pix page)
    {
        if (page.Depth == 1)
            return page;
        Pix gray = page.ConvertTo8(false);
        Pix flat = gray.BackgroundNormSimple(null, null);
        return flat.ThresholdToBinary(130);
    }

    private static Pix Rotate(Pix pix, double radians)
    {
        // Area mapping needs 8 or 32 bpp; black & white pages are rotated by sampling.
        int type = pix.Depth == 1 ? L.L_ROTATE_SAMPLING : L.L_ROTATE_AREA_MAP;
        return pix.Rotate((float)radians, type, L.L_BRING_IN_WHITE, 0, 0);
    }

    private static Pix Clip(Pix pix, int x, int y, int w, int h)
    {
        x = Math.Clamp(x, 0, pix.Width - 1);
        y = Math.Clamp(y, 0, pix.Height - 1);
        w = Math.Clamp(w, 1, pix.Width - x);
        h = Math.Clamp(h, 1, pix.Height - y);
        Pix? clip = pix.ClipRectangle(Box.Create(x, y, w, h), out _);
        return clip ?? pix;
    }

    private static double Min((double X, double Y)[] a, Func<(double X, double Y), double> f)
    {
        double m = double.MaxValue;
        foreach ((double X, double Y) p in a)
            m = Math.Min(m, f(p));
        return m;
    }

    private static double Max((double X, double Y)[] a, Func<(double X, double Y), double> f)
    {
        double m = double.MinValue;
        foreach ((double X, double Y) p in a)
            m = Math.Max(m, f(p));
        return m;
    }
}

/// <summary>The color of a sheet's paper.</summary>
public readonly record struct PaperTone(int R, int G, int B);
