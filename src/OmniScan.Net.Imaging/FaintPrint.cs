using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace OmniScan.Net.Imaging;

/// <summary>
/// Faint print made dark when the paper is made white: a worn dot-matrix or carbon copy, a faded
/// receipt. Only thin, sparse marks are darkened, and only when they are clearly darker than the
/// paper right around them:
/// <list type="bullet">
/// <item>darkness is measured against the local background (the lightest level nearby), so an even tint,
/// a light colored panel or the shadow along an edge stays as it is;</item>
/// <item>a mark must be a group of dots with at least one clearly dark dot: paper grain, the
/// show-through of the other side and the dots of a light halftone tint are weaker than that;</item>
/// <item>nothing is touched near strong print: the text on a tinted panel and the panel's screen stay
/// as the whitening left them.</item>
/// </list>
/// </summary>
internal static class FaintPrint
{
    /// <summary>Darkness above the local background from which a mark counts (paper grain and show-through stay below).</summary>
    private const float MarkFrom = 0.085f;

    /// <summary>Darkness above the background that becomes full black.</summary>
    private const float MarkBlack = 0.22f;

    /// <summary>The darkest dot of a group must reach this, from <see cref="GateFrom"/> partly to here fully.</summary>
    private const float GateFrom = 0.15f, GateFull = 0.21f;

    /// <summary>
    /// Below this resolution (the 75 dpi preview) marks are stretched softly from <see cref="SoftFrom"/>
    /// to <see cref="SoftBlack"/> instead (measured on the scanner's own 75 dpi frames, which are
    /// sampled, not averaged: the dots come out thin and uneven).
    /// </summary>
    private const int SoftBelowDpi = 150;

    private const float SoftFrom = 0.035f, SoftBlack = 0.12f;

    /// <summary>
    /// A mark whose darkest dot reaches <see cref="ReadableFrom"/> is print that reads by itself (a light
    /// toner, a gray font), not faint print: it is darkened less and less, and from <see cref="ReadableFull"/>
    /// not at all. Gradually, so that letters on either side of the level do not come out black and gray
    /// next to each other.
    /// </summary>
    private const float ReadableFrom = 0.30f, ReadableFull = 0.45f;

    /// <summary>Darkness of strong print, near which nothing is changed.</summary>
    private const float Strong = 0.5f;

    /// <summary>Average darkness above which an area is solid (a tint, a panel, a picture), not sparse print.</summary>
    private const float Sparse = 0.10f;

    /// <summary>Share of marked pixels nearby for a mark to be part of a group of dots.</summary>
    private const float Cluster = 0.08f;

    // Levels above and sizes in inches are tuned at 300 dpi.
    private const double Background = 0.1, Group = 0.03, Peak = 0.05, Near = 0.17;

    /// <summary>
    /// A straight unbroken run of marks this long (inches) across or down is a rule of a form or a table,
    /// not faint print (whose letters are dots): it is left as it is, with a pixel or two around it.
    /// </summary>
    private const double Rule = 0.3;

    /// <summary>
    /// How much darker each pixel should be: the largest output level (0..255) for it, 255 where nothing
    /// is changed. <paramref name="darkness"/> is 1 − brightness relative to the paper (0 = paper).
    /// </summary>
    public static byte[] Limits(float[] darkness, int w, int h, int dpi)
    {
        int Px(double inches) => Math.Max(1, (int)Math.Round(inches * dpi / 2));   // half-width

        // A lower resolution averages thin dots with the paper around them: every mark is fainter, the
        // show-through too. The levels go down with it, to 0.73 at 150 dpi.
        float k = (float)(0.6 + 0.4 * Math.Clamp((dpi - 75) / 225.0, 0, 1));
        float markFrom = MarkFrom * k, markBlack = MarkBlack * k, gateFrom = GateFrom * k, gateFull = GateFull * k;
        float readableFrom = ReadableFrom * k, readableFull = ReadableFull * k;

        float[] bg = Box(Min(darkness, w, h, Px(Background)), w, h, Px(Background));
        int n = w * h;
        float[] mark = new float[n];
        float[] marked = new float[n];
        float[] strong = new float[n];
        for (int i = 0; i < n; i++)
        {
            float e = Math.Max(0, darkness[i] - bg[i]);
            mark[i] = e;
            marked[i] = e > markFrom ? 1 : 0;
            strong[i] = darkness[i] > Strong ? 1 : 0;
        }

        float[] local = Box(darkness, w, h, Px(Background));   // a tint or a panel: dark on average all over
        float[] group = Box(marked, w, h, Px(Group));
        float[] peak = Max(mark, w, h, Px(Peak));
        float[] near = Max(strong, w, h, Px(Near));
        float[] rule = Max(Rules(darkness, bg, markFrom, w, h, Math.Max(8, (int)Math.Round(Rule * dpi))), w, h, Math.Max(1, dpi / 150));

        byte[] limit = new byte[n];
        if (dpi < SoftBelowDpi)
        {
            // A preview: half the pixels of a dot-matrix letter are as light as the paper's grain, so no
            // level separates them; a soft stretch keeps the letters whole (the eye joins them).
            for (int i = 0; i < n; i++)
            {
                limit[i] = 255;
                if (near[i] > 0 || rule[i] > 0 || local[i] >= Sparse || mark[i] <= SoftFrom)
                    continue;
                double t = Math.Clamp((mark[i] - SoftFrom) / (SoftBlack - SoftFrom), 0, 1);
                float faintness = 1 - Math.Clamp((peak[i] - readableFrom) / (readableFull - readableFrom), 0, 1);
                limit[i] = (byte)Math.Round(255 * (1 - Math.Pow(t, 0.8) * faintness));
            }

            return limit;
        }

        for (int i = 0; i < n; i++)
        {
            limit[i] = 255;
            if (mark[i] <= markFrom || near[i] > 0 || rule[i] > 0 || local[i] >= Sparse || group[i] < Cluster)
                continue;
            float ramp = Math.Clamp((mark[i] - markFrom) / (markBlack - markFrom), 0, 1);
            float gate = Math.Clamp((peak[i] - gateFrom) / (gateFull - gateFrom), 0, 1);
            float faintness = 1 - Math.Clamp((peak[i] - readableFrom) / (readableFull - readableFrom), 0, 1);
            limit[i] = (byte)Math.Round(255 * (1 - ramp * gate * faintness));
        }

        return limit;
    }

    /// <summary>
    /// 1 on the pixels of straight runs, across or down, of at least <paramref name="length"/> pixels each
    /// darker than the background by <paramref name="from"/> (half of it: a light rule fades along its
    /// length), 0 elsewhere.
    /// </summary>
    private static float[] Rules(float[] darkness, float[] bg, float from, int w, int h, int length)
    {
        float[] rule = new float[w * h];
        float level = from / 2;
        bool On(int i) => darkness[i] - bg[i] > level;
        Parallel.For(0, h, y =>
        {
            int o = y * w;
            for (int x = 0; x < w;)
            {
                if (!On(o + x)) { x++; continue; }
                int start = x;
                while (x < w && On(o + x))
                    x++;
                if (x - start >= length)
                    for (int k = start; k < x; k++)
                        rule[o + k] = 1;
            }
        });
        Parallel.For(0, w, x =>
        {
            for (int y = 0; y < h;)
            {
                if (!On(y * w + x)) { y++; continue; }
                int start = y;
                while (y < h && On(y * w + x))
                    y++;
                if (y - start >= length)
                    for (int k = start; k < y; k++)
                        rule[k * w + x] = 1;
            }
        });
        return rule;
    }

    /// <summary>Average over a (2r+1)² box (running sums along rows, then columns; the box is cut at the edges).</summary>
    private static float[] Box(float[] src, int w, int h, int r)
    {
        float[] rows = new float[w * h];
        Parallel.For(0, h, y =>
        {
            int o = y * w;
            double sum = 0;
            int count = 0;
            for (int x = 0; x < Math.Min(r, w); x++, count++)
                sum += src[o + x];
            for (int x = 0; x < w; x++)
            {
                if (x + r < w) { sum += src[o + x + r]; count++; }
                if (x - r - 1 >= 0) { sum -= src[o + x - r - 1]; count--; }
                rows[o + x] = (float)(sum / count);
            }
        });

        float[] dst = new float[w * h];
        Parallel.For(0, w, x =>
        {
            double sum = 0;
            int count = 0;
            for (int y = 0; y < Math.Min(r, h); y++, count++)
                sum += rows[y * w + x];
            for (int y = 0; y < h; y++)
            {
                if (y + r < h) { sum += rows[(y + r) * w + x]; count++; }
                if (y - r - 1 >= 0) { sum -= rows[(y - r - 1) * w + x]; count--; }
                dst[y * w + x] = (float)(sum / count);
            }
        });

        return dst;
    }

    private static float[] Min(float[] src, int w, int h, int r) => Extreme(src, w, h, r, Math.Min, float.MaxValue);

    private static float[] Max(float[] src, int w, int h, int r) => Extreme(src, w, h, r, Math.Max, float.MinValue);

    /// <summary>Minimum or maximum over a (2r+1)² box: one pass along rows, one along columns (van Herk).</summary>
    /// <param name="neutral">A value that never wins (outside the image).</param>
    private static float[] Extreme(float[] src, int w, int h, int r, Func<float, float, float> pick, float neutral)
    {
        int longest = Math.Max(w, h) + 2 * r;
        float[] rows = new float[w * h];
        Parallel.For(0, h, () => new Buffers(longest), (y, _, b) =>
        {
            for (int x = 0; x < w; x++)
                b.Line[r + x] = src[y * w + x];
            Run(b.Line, w, r, pick, neutral, b.G, b.Back);
            for (int x = 0; x < w; x++)
                rows[y * w + x] = pick(b.Back[x], b.G[x + 2 * r]);
            return b;
        }, _ => { });

        float[] dst = new float[w * h];
        Parallel.For(0, w, () => new Buffers(longest), (x, _, b) =>
        {
            for (int y = 0; y < h; y++)
                b.Line[r + y] = rows[y * w + x];
            Run(b.Line, h, r, pick, neutral, b.G, b.Back);
            for (int y = 0; y < h; y++)
                dst[y * w + x] = pick(b.Back[y], b.G[y + 2 * r]);
            return b;
        }, _ => { });

        return dst;
    }

    private sealed class Buffers(int length)
    {
        public readonly float[] Line = new float[length], G = new float[length], Back = new float[length];
    }

    /// <summary>
    /// Prefix and suffix extremes within blocks of 2r+1 along a line padded by r neutral values on each
    /// side, so that every window [i, i+2r] of the padded line is <c>pick(back[i], g[i+2r])</c>.
    /// </summary>
    private static void Run(float[] line, int n, int r, Func<float, float, float> pick, float neutral, float[] g, float[] back)
    {
        int k = 2 * r + 1, len = n + 2 * r;
        for (int i = 0; i < r; i++)
        {
            line[i] = neutral;
            line[r + n + i] = neutral;
        }

        for (int i = 0; i < len; i++)
            g[i] = i % k == 0 ? line[i] : pick(g[i - 1], line[i]);
        for (int i = len - 1; i >= 0; i--)
            back[i] = i == len - 1 || (i + 1) % k == 0 ? line[i] : pick(back[i + 1], line[i]);
    }
}

/// <summary>
/// Where faint print was made dark on an image: the bounds of the darkened marks, their share of the
/// image, and a coarse map of them (counts in cells of <see cref="Cell"/> pixels) to tell how much of them
/// the text recognition took as words.
/// </summary>
public sealed class FaintArea
{
    /// <summary>A mark counts as darkened from this output level down.</summary>
    private const byte Dark = 160;

    /// <summary>Side of a cell of the map, in pixels.</summary>
    public const int Cell = 16;

    private readonly int[] _map;
    private readonly int _mapWidth, _mapHeight, _width, _height;

    private FaintArea(PixelBox box, double share, int[] map, int mapWidth, int mapHeight, int width, int height)
    {
        Box = box;
        Share = share;
        _map = map;
        _mapWidth = mapWidth;
        _mapHeight = mapHeight;
        _width = width;
        _height = height;
    }

    /// <summary>The bounds of the darkened marks.</summary>
    public PixelBox Box { get; }

    /// <summary>The share of the image darkened.</summary>
    public double Share { get; }

    /// <summary>
    /// From the limits of <see cref="FaintPrint.Limits"/>: the bounds of the darkened pixels (without the
    /// outermost half percent each way: a stray mark far off does not stretch them); null when none are.
    /// </summary>
    internal static FaintArea? Of(byte[] limit, int w, int h)
    {
        int[] columns = new int[w], rows = new int[h];
        int mw = (w + Cell - 1) / Cell, mh = (h + Cell - 1) / Cell;
        int[] map = new int[mw * mh];
        int count = 0;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (limit[y * w + x] < Dark)
                {
                    columns[x]++;
                    rows[y]++;
                    map[y / Cell * mw + x / Cell]++;
                    count++;
                }
            }
        }

        if (count == 0)
            return null;
        (int lo, int hi) Span(int[] counts)
        {
            int cut = (int)(count * 0.005), sum = 0, a = 0, b = counts.Length - 1;
            for (; a < counts.Length - 1 && sum + counts[a] <= cut; a++)
                sum += counts[a];
            sum = 0;
            for (; b > a && sum + counts[b] <= cut; b--)
                sum += counts[b];
            return (a, b);
        }

        (int x0, int x1) = Span(columns);
        (int y0, int y1) = Span(rows);
        return new FaintArea(new PixelBox(x0, y0, x1 - x0 + 1, y1 - y0 + 1), (double)count / limit.Length, map, mw, mh, w, h);
    }

    /// <summary>The share of the darkened marks inside the boxes (cells by their centers; boxes may overlap).</summary>
    public double Coverage(IEnumerable<PixelBox> boxes)
    {
        bool[] inside = new bool[_map.Length];
        foreach (PixelBox b in boxes)
        {
            for (int cy = Math.Max(0, b.Y / Cell); cy < _mapHeight && cy * Cell + Cell / 2 < b.Bottom; cy++)
            {
                for (int cx = Math.Max(0, b.X / Cell); cx < _mapWidth && cx * Cell + Cell / 2 < b.Right; cx++)
                {
                    if (cx * Cell + Cell / 2 >= b.X && cy * Cell + Cell / 2 >= b.Y)
                        inside[cy * _mapWidth + cx] = true;
                }
            }
        }

        long all = 0, covered = 0;
        for (int k = 0; k < _map.Length; k++)
        {
            all += _map[k];
            covered += inside[k] ? _map[k] : 0;
        }

        return all == 0 ? 0 : (double)covered / all;
    }

    /// <summary>The same marks on the image turned clockwise by <paramref name="degrees"/> (a multiple of 90).</summary>
    public FaintArea Rotate(int degrees)
    {
        int turn = ((degrees % 360) + 360) % 360;
        if (turn == 0)
            return this;
        PixelBox b = Box;
        (int w, int h, int mw, int mh) = turn == 180 ? (_width, _height, _mapWidth, _mapHeight) : (_height, _width, _mapHeight, _mapWidth);
        PixelBox box = turn switch
        {
            90 => new PixelBox(_height - b.Bottom, b.X, b.Height, b.Width),
            180 => new PixelBox(_width - b.Right, _height - b.Bottom, b.Width, b.Height),
            _ => new PixelBox(b.Y, _width - b.Right, b.Height, b.Width),
        };
        int[] map = new int[_map.Length];
        for (int cy = 0; cy < _mapHeight; cy++)
        {
            for (int cx = 0; cx < _mapWidth; cx++)
            {
                (int nx, int ny) = turn switch
                {
                    90 => (_mapHeight - 1 - cy, cx),
                    180 => (_mapWidth - 1 - cx, _mapHeight - 1 - cy),
                    _ => (cy, _mapWidth - 1 - cx),
                };
                map[ny * mw + nx] = _map[cy * _mapWidth + cx];
            }
        }

        return new FaintArea(box, Share, map, mw, mh, w, h);
    }
}
