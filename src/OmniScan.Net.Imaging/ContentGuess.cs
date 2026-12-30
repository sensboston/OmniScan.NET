using System;
using System.Collections.Generic;
using System.Linq;
using Leptonica;

namespace OmniScan.Net.Imaging;

/// <summary>What a scan most likely shows, for a hint about the output format.</summary>
public enum ContentKind
{
    /// <summary>Not sure: an empty bed, a drawing, a magazine page. No hint is given.</summary>
    Unknown,

    /// <summary>A sheet with lines of text: a letter, a bill (also in color), a form.</summary>
    Document,

    /// <summary>One or more photos or cards lying on the glass.</summary>
    Photos,
}

/// <summary>
/// Tells a document from photos: photos are solid rectangles standing apart on the glass, a document
/// is a sheet with many lines of text (also in color: bills often are). A sheet with fewer lines
/// (handwriting, formulas, a form, a sparse test) is a document too when it is colorless and lightly
/// covered, as printed and written pages are. When neither is clear the answer is <see cref="ContentKind.Unknown"/>.
/// </summary>
public static class ContentGuess
{
    /// <summary>Text lines needed to call a sheet a document.</summary>
    public const int MinTextLines = 8;

    private const int WorkDpi = 150;
    private const double MinLineHeight = 0.04;   // inches: about 3 pt
    private const double MaxLineHeight = 0.35;   // inches: a large heading
    private const double MinLineWidth = 0.6;     // inches
    private const double MinLineAspect = 5;

    // A colorless, lightly covered sheet (measured on the corpus: printed pages 2-15% covered and
    // 0-2% colored; photos 65-94% and 33-65%; a child's drawing 20% and 77%).
    private const double MinInk = 0.005;
    private const double MaxInk = 0.30;
    private const double MaxColorShare = 0.10;
    private const double MinInkSheetSide = 1.5;   // inches: not a caption strip or a label

    public static ContentKind Classify(Pix page) =>
        Classify(page, BedLayout.Group(MarkText(page, BedAnalyzer.Analyze(page))));

    /// <summary>
    /// Marks the solid-looking blobs that are full of text lines (<see cref="BedObject.HasText"/>), so that
    /// a colored bill or a sheet darker than the lid is kept whole instead of being cut out as a photo.
    /// </summary>
    public static BedAnalysis MarkText(Pix page, BedAnalysis bed)
    {
        if (!bed.Objects.Any(o => o.LooksLikePhoto))
            return bed;
        List<BedObject> marked = bed.Objects
            .Select(o => o.LooksLikePhoto && CountTextLines(page, o.Box) >= MinTextLines ? o with { HasText = true } : o)
            .ToList();
        return bed with { Objects = marked };
    }

    /// <summary>Same, reusing the items found by <see cref="BedLayout.Group"/>.</summary>
    public static ContentKind Classify(Pix page, IReadOnlyList<BedItem> items)
    {
        if (items.Count == 0)
            return ContentKind.Unknown;
        if (items.Any(i => i.Kind == ItemKind.Photo))
            return ContentKind.Photos;

        PixelBox sheet = items.Select(i => i.Box).Aggregate((a, b) => a.Union(b));
        if (CountTextLines(page, sheet) >= MinTextLines)
            return ContentKind.Document;

        int dpi = page.XRes > 0 ? page.XRes : 300;
        if (Math.Min(sheet.Width, sheet.Height) < MinInkSheetSide * dpi)
            return ContentKind.Unknown;
        (double coverage, double color) = Ink(page, sheet);
        return coverage is >= MinInk and <= MaxInk && color <= MaxColorShare ? ContentKind.Document : ContentKind.Unknown;
    }

    /// <summary>
    /// Photos or cards on the glass and nothing that reads as a page, for the hint away from PDF. Stricter
    /// than <see cref="ContentKind.Photos"/>: a page on colored paper is a solid "photo" to the layout, and a
    /// printed sheet may lie next to a photo; either keeps the scan a document.
    /// </summary>
    public static bool LooksLikePhotos(Pix page)
    {
        IReadOnlyList<BedItem> items = BedLayout.Group(MarkText(page, BedAnalyzer.Analyze(page)));
        if (!items.Any(i => i.Kind == ItemKind.Photo))
            return false;
        int dpi = page.XRes > 0 ? page.XRes : 300;
        double maxArea = MaxPhotoArea * dpi * dpi;
        return items.All(i => i.Kind == ItemKind.Photo
            ? i.Bounds.Width * i.Bounds.Height <= maxArea
            : CountTextLines(page, i.Box) < MinTextLines);
    }

    /// <summary>Square inches: an 8 x 7 photo at most; a Letter or A4 sheet is 93-97.</summary>
    private const double MaxPhotoArea = 56;

    /// <summary>
    /// How much of <paramref name="area"/> is covered by anything darker than paper (<c>Coverage</c>), and
    /// which share of that is colored (<c>ColorShare</c>). Measured at a low resolution.
    /// </summary>
    public static (double Coverage, double ColorShare) Ink(Pix page, PixelBox area)
    {
        int dpi = page.XRes > 0 ? page.XRes : 300;
        Pix? clip = page.ClipRectangle(Box.Create(area.X, area.Y, area.Width, area.Height), out _);
        if (clip is null)
            return (0, 0);
        float k = Math.Min(1f, 75f / dpi);
        Pix work = clip.Depth == 32 ? clip : clip.ConvertTo32();
        if (k < 1f)
            work = work.ScaleAreaMap(k, k);

        uint[] data = work.Data;
        int wpl = work.Wpl, w = work.Width, h = work.Height;
        long content = 0, colored = 0;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                uint v = data[y * wpl + x];
                int r = (int)(v >> 24), g = (int)((v >> 16) & 0xFF), bl = (int)((v >> 8) & 0xFF);
                int max = Math.Max(r, Math.Max(g, bl)), min = Math.Min(r, Math.Min(g, bl));
                if (max >= 200 && min >= 200)
                    continue;   // paper (or the lid)
                content++;
                if (max - min > 40)
                    colored++;
            }
        }

        return ((double)content / Math.Max(1, (long)w * h), content == 0 ? 0 : (double)colored / content);
    }

    /// <summary>
    /// Which share of the print inside <paramref name="area"/> is in color, against the item's own paper:
    /// the most common color there. Black or gray print on white, pink or yellow paper is 0 (the edges of
    /// letters mix with the paper, so they are no more saturated than it is); a photo, a colored logo or
    /// the pictures on an ID card are not. Measured at a low resolution.
    /// </summary>
    public static double PrintColor(Pix page, PixelBox area)
    {
        int dpi = page.XRes > 0 ? page.XRes : 300;
        Pix? clip = page.ClipRectangle(Box.Create(area.X, area.Y, area.Width, area.Height), out _);
        if (clip is null || clip.Depth != 32 && clip.Colormap is null)
            return 0;
        float k = Math.Min(1f, 75f / dpi);
        Pix work = clip.Depth == 32 ? clip : clip.ConvertTo32();
        if (k < 1f)
            work = work.ScaleAreaMap(k, k);

        uint[] data = work.Data;
        int wpl = work.Wpl, w = work.Width, h = work.Height;
        // The paper: the most common color, in steps of 16.
        int[] counts = new int[4096];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                uint v = data[y * wpl + x];
                counts[(int)(v >> 28) << 8 | (int)((v >> 20) & 0xF) << 4 | (int)((v >> 12) & 0xF)]++;
            }
        int paper = Array.IndexOf(counts, counts.Max());
        int pr = (paper >> 8) * 16 + 8, pg = ((paper >> 4) & 0xF) * 16 + 8, pb = (paper & 0xF) * 16 + 8;
        double paperChroma = Chroma(pr, pg, pb);

        long print = 0, colored = 0;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                uint v = data[y * wpl + x];
                int r = (int)(v >> 24), g = (int)((v >> 16) & 0xFF), bl = (int)((v >> 8) & 0xFF);
                if (Math.Abs(r - pr) + Math.Abs(g - pg) + Math.Abs(bl - pb) < PrintDelta)
                    continue;   // paper
                print++;
                int max = Math.Max(r, Math.Max(g, bl)), min = Math.Min(r, Math.Min(g, bl));
                if (max - min > 40 && Chroma(r, g, bl) > paperChroma + 0.25)
                    colored++;
            }
        }

        return print == 0 ? 0 : (double)colored / print;
    }

    /// <summary>Sum of the RGB differences from the paper above which a pixel is print.</summary>
    private const int PrintDelta = 90;

    /// <summary>Saturation as in HSV: 0 for gray, 1 for a pure color; the same for a color and its darker shades.</summary>
    private static double Chroma(int r, int g, int b)
    {
        int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        return max == 0 ? 0 : (double)(max - min) / max;
    }

    /// <summary>
    /// Lines of text inside <paramref name="area"/>: letters closed into horizontal bars of
    /// text height. Solid blocks (a colored banner, a picture) become tall blobs and do not count.
    /// A page lying sideways (a book spread turned on the glass) has its lines counted across: too
    /// few lines along means they may run the other way.
    /// </summary>
    public static int CountTextLines(Pix page, PixelBox area)
    {
        Pix? work = WorkCopy(page, area, out int wdpi);
        if (work is null)
            return 0;
        Pix binary = PageTools.Binarize(work);
        int lines = CountBars(binary, wdpi);
        return lines >= MinTextLines ? lines : Math.Max(lines, CountBars(binary.Rotate90(1), wdpi));
    }

    /// <summary><paramref name="area"/> as gray at <see cref="WorkDpi"/> at most; null when outside the page.</summary>
    private static Pix? WorkCopy(Pix page, PixelBox area, out int wdpi)
    {
        int dpi = page.XRes > 0 ? page.XRes : 300;
        Pix? clip = page.ClipRectangle(Box.Create(area.X, area.Y, area.Width, area.Height), out _);
        wdpi = dpi;
        if (clip is null)
            return null;

        float k = Math.Min(1f, (float)WorkDpi / dpi);
        Pix work = clip.Depth == 1 ? clip.ConvertTo8(false) : clip;
        if (k < 1f)
            work = work.ScaleAreaMap(k, k);
        wdpi = (int)Math.Round(dpi * k);
        return work;
    }

    /// <summary>Horizontal bars of text height in a binary image: letters and words closed together.</summary>
    private static int CountBars(Pix binary, int wdpi)
    {
        int join = Math.Max(3, wdpi / 8);    // ~3 mm: letters and words into one bar
        Pix bars = binary.MorphCompSequence($"c{join}.1 + o{Math.Max(3, join / 2)}.1", 0);
        Boxa boxa = bars.ConnComp(8);

        double minH = MinLineHeight * wdpi, maxH = MaxLineHeight * wdpi, minW = MinLineWidth * wdpi;
        int lines = 0;
        for (int i = 0; i < boxa.Count; i++)
        {
            boxa.GetBoxGeometry(i, out _, out _, out int bw, out int bh);
            if (bh >= minH && bh <= maxH && bw >= minW && bw >= MinLineAspect * bh)
                lines++;
        }

        return lines;
    }
}
