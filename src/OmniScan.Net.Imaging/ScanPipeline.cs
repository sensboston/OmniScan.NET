using System;
using System.Collections.Generic;
using System.Linq;
using Leptonica;

namespace OmniScan.Net.Imaging;

/// <summary>Which processing steps are on (the checkboxes of the main window and the settings).</summary>
/// <param name="Stickers">
/// Pictures that are not rectangles are cut along their outline with a white border, onto a transparent
/// background (see <see cref="Cutout"/>); photos and cards stay rectangles.
/// </param>
/// <param name="WhitePaper">
/// Sheets and pages printed on colored paper get a white background (photos and stickers keep their colors).
/// </param>
/// <param name="Receipts">Slips full of text lines are marked as store receipts (<see cref="CutFrame.Receipt"/>).</param>
/// <param name="Enhance">Auto contrast on every image saved (documents, photos, stickers), see <see cref="PageTools.Enhance"/>.</param>
public sealed record PipelineOptions(bool AutoCrop, bool SplitPhotos, bool Deskew, bool AutoOrient, bool Stickers = false,
    bool WhitePaper = false, bool Receipts = false, bool Enhance = false)
{
    public static readonly PipelineOptions None = new(false, false, false, false);
    public static readonly PipelineOptions All = new(true, true, true, true);
}

public enum PageKind
{
    Empty,
    Document,
    Photo,
    Photos,
}

/// <summary>
/// One cut to make on the page: where, and how to treat the piece.
/// <see cref="Manual"/> frames were drawn or adjusted by the user and are cut exactly as drawn.
/// </summary>
public sealed record CutFrame(RotatedRect Rect, ItemKind Kind, bool Manual = false)
{
    /// <summary>A sticker's outline, for the preview to show (the cut itself is decided again on the scan).</summary>
    public IReadOnlyList<(double X, double Y)>? Outline { get; init; }

    /// <summary>A store receipt or a ticket like one: saved under its own name (<c>rcpt_005.jpg</c>).</summary>
    public bool Receipt { get; init; }

    /// <summary>The frame in page-width units, so that it carries over between resolutions (preview → scan).</summary>
    public CutFrame Normalize(int pageWidth) => Scale(1.0 / pageWidth);

    public CutFrame Denormalize(int pageWidth) => Scale(pageWidth);

    private CutFrame Scale(double k) => this with
    {
        Rect = Rect.Scale(k),
        Outline = Outline?.Select(p => (p.X * k, p.Y * k)).ToList(),
    };
}

/// <summary>The images to save and the frames they were cut from (for the preview).</summary>
public sealed record PipelineResult(PageKind Kind, IReadOnlyList<Pix> Images, IReadOnlyList<CutFrame> Frames)
{
    public IReadOnlyList<RotatedRect> Outlines => Frames.Select(f => f.Rect).ToList();
}

/// <summary>
/// Turns a whole-bed scan into what the user put on the glass, in two steps:
/// <see cref="Plan"/> decides the frames (one per photo or sheet, or one around everything), and
/// <see cref="Cut"/> cuts them out: photos straightened along their edges, sheets deskewed by their
/// text lines, everything turned upright by its text when that is certain. The user can adjust the
/// planned frames between the two steps.
/// </summary>
public static class ScanPipeline
{
    /// <summary>Margin kept around document content, inches.</summary>
    private const double DocumentMargin = 0.2;

    /// <summary>Trimmed from every side of a detected photo, inches (the light fringe along its edge).</summary>
    private const double PhotoTrim = 0.02;

    /// <summary>Photos are turned by their text only when it is unmistakable.</summary>
    private const float PhotoTextConfidence = 15.0f;

    public static PipelineResult Process(Pix page, PipelineOptions options) => Cut(page, Plan(page, options), options);

    /// <summary>Decides what to cut. An empty list means: keep the page as it is.</summary>
    public static IReadOnlyList<CutFrame> Plan(Pix page, PipelineOptions options)
    {
        if (options == PipelineOptions.None)
            return [];

        int dpi = page.XRes > 0 ? page.XRes : 300;
        IReadOnlyList<BedItem> items = BedLayout.Group(ContentGuess.MarkText(page, BedAnalyzer.Analyze(page)));
        if (options.Stickers)
            items = StickerSheet(page, items, dpi) is { } stickers ? stickers.Items : Separate(items, dpi);
        else if (options.SplitPhotos)
            items = SplitCloseCards(page, items, dpi);
        if (items.Count == 0)
            return [];

        // Several things on the glass: one frame each.
        if (items.Count > 1 && options.SplitPhotos)
            return OrderForReading(items).Select(i => FrameOf(i, page, dpi, options.Receipts)).ToList();

        if (!options.AutoCrop)
            return [];

        // A single photo or card, or a document (possibly several things kept together on purpose).
        if (items.Count == 1)
            return [FrameOf(items[0], page, dpi, options.Receipts)];
        PixelBox all = items.Select(i => i.Box).Aggregate((a, b) => a.Union(b));
        return [SheetFrame(all, page, dpi)];
    }

    /// <summary>Cuts the frames out of the page and finishes each piece.</summary>
    public static PipelineResult Cut(Pix page, IReadOnlyList<CutFrame> frames, PipelineOptions options)
    {
        if (frames.Count == 0)
        {
            Pix whole = options.WhitePaper ? PageTools.WhitenBedPaper(page) : page;
            if (options.Enhance)
                whole = PageTools.Enhance(whole);
            if (options.Deskew)
                whole = PageTools.RotateSmall(whole, PageTools.FindSkew(whole));
            if (options.AutoOrient && PageTools.FindTextRotation(whole) is int turn and not 0)
                whole = FrameCodec.Rotate(whole, turn);
            return new PipelineResult(options with { WhitePaper = false, Enhance = false } == PipelineOptions.None ? PageKind.Document : PageKind.Empty, [whole], []);
        }

        // Stickers are looked for on a copy without the dark band along the edges of the glass, which
        // would otherwise join a sticker lying close to it.
        Pix? sheet = options.Stickers && frames.Count > 1 ? SheetOf(page) : null;
        Pix shapes = !options.Stickers ? page : WithoutGlassEdge(sheet ?? page);
        List<Pix> images = frames.Select(f => f.Kind != ItemKind.Photo ? CutSheet(page, f, options)
            : sheet is not null && !f.Manual ? CutPhoto(page, AloneOnSheet(shapes, f), f, options)
            : CutPhoto(page, shapes, f, options)).ToList();
        if (options.Enhance)
            images = images.Select(PageTools.Enhance).ToList();
        PageKind kind = frames.Count > 1 ? PageKind.Photos : frames[0].Kind == ItemKind.Photo ? PageKind.Photo : PageKind.Document;
        return new PipelineResult(kind, images, frames);
    }

    /// <summary>
    /// The outline a frame would be cut along in the sticker mode, in page pixels; null when it is cut
    /// as a rectangle (a photo, a sheet, a frame drawn by hand).
    /// </summary>
    public static IReadOnlyList<(double X, double Y)>? OutlineOf(Pix page, CutFrame frame, PipelineOptions options) =>
        OutlinesOf(page, [frame], options)[0];

    /// <summary>The outlines of several frames of one page (see <see cref="OutlineOf"/>): the page is looked at once.</summary>
    public static IReadOnlyList<IReadOnlyList<(double X, double Y)>?> OutlinesOf(Pix page, IReadOnlyList<CutFrame> frames, PipelineOptions options)
    {
        if (!options.Stickers || frames.All(f => f.Manual || f.Kind != ItemKind.Photo))
            return frames.Select(_ => (IReadOnlyList<(double X, double Y)>?)null).ToList();
        Pix? sheet = frames.Count > 1 ? SheetOf(page) : null;
        Pix shapes = WithoutGlassEdge(sheet ?? page);
        return frames.Select(f => f.Manual || f.Kind != ItemKind.Photo ? null
            : OutlineIn(page, sheet is not null ? AloneOnSheet(shapes, f) : shapes, f, options)).ToList();
    }

    private static IReadOnlyList<(double X, double Y)>? OutlineIn(Pix page, Pix shapes, CutFrame frame, PipelineOptions options)
    {
        int dpi = page.XRes > 0 ? page.XRes : 300;
        RotatedRect around = frame.Rect.Shrink(-Cutout.SearchMargin * dpi);
        Pix region = PageTools.Extract(shapes, around, options.Deskew);
        if (Cutout.Outline(region, dpi, (int)(Cutout.SearchMargin * dpi)) is not { } outline)
            return null;

        // Back from the cut-out piece to the page: turned back around the frame's center, or just shifted
        // when the piece was cut without turning.
        if (options.Deskew && Math.Abs(around.Angle) >= 0.05)
        {
            double rad = around.Angle * Math.PI / 180, c = Math.Cos(rad), s = Math.Sin(rad);
            return outline.Select(p =>
            {
                double u = p.X - region.Width / 2.0, v = p.Y - region.Height / 2.0;
                return (around.Cx + u * c - v * s, around.Cy + u * s + v * c);
            }).ToList();
        }

        (double X, double Y)[] corners = around.Corners();
        double x0 = Math.Round(Math.Max(0, corners.Min(p => p.X))), y0 = Math.Round(Math.Max(0, corners.Min(p => p.Y)));
        return outline.Select(p => (p.X + x0, p.Y + y0)).ToList();
    }

    /// <summary>
    /// Several stickers lie on the glass: at least two pictures that would be cut along their outline
    /// in the sticker mode (solid, not rectangles, on the white lid), or a sheet of stickers.
    /// </summary>
    public static bool LooksLikeStickers(Pix page)
    {
        // A preview-sized copy answers the same, many times faster.
        int dpi = page.XRes > 0 ? page.XRes : 300;
        if (dpi > LookDpi * 1.5)
        {
            double k = (double)LookDpi / dpi;
            page = page.ScaleToSize(Math.Max(1, (int)(page.Width * k)), Math.Max(1, (int)(page.Height * k)));
            page.SetResolution(LookDpi, LookDpi);
            dpi = LookDpi;
        }

        // A sheet of stickers (die-cut on a backing) shows as one thing: its stickers are found on it.
        if (SheetOf(page) is not null)
            return true;

        PipelineOptions options = new(true, true, true, false, Stickers: true);
        page = WithoutGlassEdge(page);
        IReadOnlyList<BedItem> items = Separate(BedLayout.Group(ContentGuess.MarkText(page, BedAnalyzer.Analyze(page))), dpi);
        int found = 0;
        foreach (BedItem item in items.Where(i => i.Kind == ItemKind.Photo))
        {
            CutFrame frame = FrameOf(item, page, dpi, receipts: false);
            if (TryCutout(page, frame.Rect.Shrink(-Cutout.SearchMargin * dpi), (int)(Cutout.SearchMargin * dpi), frame, options) is not null
                && ++found >= 2)
                return true;
        }

        return false;
    }

    /// <summary>Width of a sticker sheet's edge (a thin outline), inches: painted white with the glass around; stickers come close to it.</summary>
    private const double SheetEdge = 0.03;

    /// <summary>Gap between stickers on a sheet (pixels at 75 dpi, 1.3 mm) and the gaps closed inside one (0.7 mm).</summary>
    private const int SheetGroupGap = 4, SheetCloseSize = 2;

    /// <summary>Smallest sticker on a sheet, inches: its backing is clean, so small stars count too.</summary>
    private const double SheetMinSticker = 0.15;

    /// <summary>A sticker sheet is at least this long on its shorter side, inches (smaller: a sticker itself).</summary>
    private const double MinSheet = 2.0;

    /// <summary>
    /// Stickers on a sheet of their own (die-cut on a backing): the sheet shows as one thing on the glass,
    /// its edge drawn around the stickers. With the sheet's edge and everything around painted white, its
    /// backing is a white lid like any other, and the stickers on it are found one by one. Null when
    /// no sheet of stickers lies on the glass.
    /// </summary>
    private static (Pix Page, IReadOnlyList<BedItem> Items)? StickerSheet(Pix page, IReadOnlyList<BedItem> items, int dpi)
    {
        // The sheet: the largest thing, sheet-sized, mostly backing (a sticker itself is solid: one big
        // one is cut whole), with whatever else was found lying on it (stickers far from its edge show
        // as things of their own).
        if (items.Count == 0)
            return null;
        BedItem sheet = items.MaxBy(i => (long)i.Box.Width * i.Box.Height)!;
        if (Math.Min(sheet.Bounds.Width, sheet.Bounds.Height) < MinSheet * dpi
            || sheet.Parts.Any(p => p.Density >= StickerDensity && p.Box.Width * (long)p.Box.Height * 2 > sheet.Box.Width * (long)sheet.Box.Height)
            || items.Any(i => !Within(i.Box, sheet.Box)))
            return null;

        Pix inside = PageTools.WhitenOutside(page, sheet.Bounds.Shrink(SheetEdge * dpi));
        // Stickers on a sheet lie closer to each other than things put on the glass by hand: looked at
        // finer, and each thing found is a sticker (die-cut words and letters too, however much backing
        // shows between them), not grouped into a page.
        List<BedObject> found = BedAnalyzer.Analyze(inside, SheetGroupGap, SheetCloseSize).Objects
            .Where(o => Math.Min(o.Bounds.Width, o.Bounds.Height) >= SheetMinSticker * dpi)
            .ToList();
        // Mostly solid pictures; a page of text found this way is words, mostly paper.
        double all = found.Sum(o => o.Bounds.Width * o.Bounds.Height);
        double solid = found.Where(o => o.Density >= SolidSticker).Sum(o => o.Bounds.Width * o.Bounds.Height);
        if (found.Count < 2 || solid < SolidShare * all)
            return null;
        // Each sticker is small on its sheet; things that fill what was grouped (two cards put close
        // together) lie on the glass, not on a backing.
        double sheetArea = sheet.Bounds.Width * sheet.Bounds.Height;
        if (found.Max(o => o.Bounds.Width * o.Bounds.Height) > MaxStickerShare * sheetArea)
            return null;
        return (inside, found.Select(o => new BedItem(ItemKind.Photo, o.Bounds, o.Box, [o])).ToList());
    }

    /// <summary>A sticker covers at most this share of its sheet (more: a card or photo lying among others).</summary>
    private const double MaxStickerShare = 0.25;

    /// <summary>A sticker on a sheet covers at least this share of its hull (words of text: less).</summary>
    private const double SolidSticker = 0.4;

    /// <summary>Share of the area found on a sheet that must be solid for it to be a sheet of stickers.</summary>
    private const double SolidShare = 0.7;

    private static bool Within(PixelBox inner, PixelBox outer) =>
        inner.X >= outer.X - 2 && inner.Y >= outer.Y - 2 && inner.Right <= outer.Right + 2 && inner.Bottom <= outer.Bottom + 2;

    /// <summary>Space kept around a sticker on a sheet for its outline, inches (its neighbors lie closer than the search margin).</summary>
    private const double SheetCutMargin = 0.04;

    /// <summary>
    /// A sticker on a sheet with everything else around it painted white: the outline is looked for in a
    /// margin around it where its neighbors on the sheet would otherwise show and be cut with it.
    /// </summary>
    private static Pix AloneOnSheet(Pix sheet, CutFrame frame)
    {
        int dpi = sheet.XRes > 0 ? sheet.XRes : 300;
        RotatedRect around = frame.Rect.Shrink(-(Cutout.SearchMargin + SheetCutMargin) * dpi);
        (double X, double Y)[] corners = around.Corners();
        int x0 = (int)Math.Floor(corners.Min(p => p.X)), y0 = (int)Math.Floor(corners.Min(p => p.Y));
        int x1 = (int)Math.Ceiling(corners.Max(p => p.X)), y1 = (int)Math.Ceiling(corners.Max(p => p.Y));
        return PageTools.KeepOnly(sheet, frame.Rect.Shrink(-SheetCutMargin * dpi), new PixelBox(x0, y0, x1 - x0 + 1, y1 - y0 + 1), 0);
    }

    /// <summary>
    /// Cards or photos put on the glass closer than the grouping gap show as one thing; their white
    /// margins hide that it is not a page. Looked at finer, such a thing falls apart into solid pieces
    /// the size of a card that fill it nearly whole: each is cut on its own. A page falls apart into
    /// words and lines, mostly paper, and is kept whole.
    /// </summary>
    private static IReadOnlyList<BedItem> SplitCloseCards(Pix page, IReadOnlyList<BedItem> items, int dpi)
    {
        List<BedItem>? result = null;
        for (int n = 0; n < items.Count; n++)
        {
            BedItem item = items[n];
            List<BedObject>? cards = item.Kind == ItemKind.Document
                                     && Math.Max(item.Bounds.Width, item.Bounds.Height) >= 2 * MinCard * dpi
                ? CardsIn(page, item, dpi) : null;
            if (cards is null)
            {
                result?.Add(item);
                continue;
            }

            result ??= items.Take(n).ToList();
            result.AddRange(cards.Select(c => new BedItem(ItemKind.Photo, c.Bounds, c.Box, [c])));
        }

        return result ?? items;
    }

    private static List<BedObject>? CardsIn(Pix page, BedItem item, int dpi)
    {
        Pix inside = PageTools.WhitenOutside(page, item.Bounds);
        List<BedObject> found = BedAnalyzer.Analyze(inside, SheetGroupGap, SheetCloseSize).Objects
            .Where(o => Math.Min(o.Bounds.Width, o.Bounds.Height) >= SheetMinSticker * dpi)
            .ToList();
        List<BedObject> cards = found
            .Where(o => Math.Min(o.Bounds.Width, o.Bounds.Height) >= MinCard * dpi && o.Density >= StickerDensity)
            .ToList();
        double area = item.Bounds.Width * item.Bounds.Height;
        // Besides the cards: what lies on them, and their edges and shadows (thin lines, mostly lid).
        return cards.Count >= 2 && found.All(o => o.Density < EdgeDensity || cards.Any(c => Within(o.Box, c.Box)))
               && cards.Sum(c => c.Bounds.Width * c.Bounds.Height) >= CardsCover * area
            ? cards : null;
    }

    /// <summary>Shorter side of a card or photo, inches (a business card is 2).</summary>
    private const double MinCard = 1.5;

    /// <summary>Density of a card's edge or shadow found on its own: a thin line around mostly lid (words are denser).</summary>
    private const double EdgeDensity = 0.15;

    /// <summary>Share of a thing that cards put close together cover between them.</summary>
    private const double CardsCover = 0.7;

    /// <summary>The page with a sticker sheet's edge painted white (see <see cref="StickerSheet"/>); null when it is no such sheet.</summary>
    private static Pix? SheetOf(Pix page)
    {
        int dpi = page.XRes > 0 ? page.XRes : 300;
        return StickerSheet(page, BedLayout.Group(ContentGuess.MarkText(page, BedAnalyzer.Analyze(page))), dpi)?.Page;
    }

    /// <summary>Resolution at which the bed is looked at for stickers.</summary>
    private const int LookDpi = 75;

    /// <summary>Smallest sticker, inches: smaller parts of a group are its specks, not stickers.</summary>
    private const double MinSticker = 0.25;

    /// <summary>Share of its hull a sticker covers at least (stickers 0.75 and more, blocks of text 0.1 to 0.45).</summary>
    private const double StickerDensity = 0.6;

    /// <summary>
    /// Stickers: solid pictures that the layout takes for a sheet (a figure with gaps, or pictures close
    /// to each other) are taken one by one, each to be cut along its own outline.
    /// </summary>
    private static List<BedItem> Separate(IReadOnlyList<BedItem> items, int dpi)
    {
        List<BedItem> result = [];
        foreach (BedItem item in items)
        {
            // Stickers are solid pictures; a sheet has blocks of text or drawing that are mostly paper.
            if (item.Kind != ItemKind.Document
                || item.Parts.Any(p => Math.Min(p.Bounds.Width, p.Bounds.Height) >= MinSticker * dpi && p.Density < StickerDensity))
            {
                result.Add(item);
                continue;
            }

            foreach (BedObject part in item.Parts)
            {
                if (Math.Min(part.Bounds.Width, part.Bounds.Height) >= MinSticker * dpi)
                    result.Add(new BedItem(ItemKind.Photo, part.Bounds, part.Box, [part]));
            }
        }

        return result;
    }

    /// <summary>
    /// A photo is cut along its edges. So is a solid card or colored bill full of text (an ID card, a
    /// bill on colored paper): its edges show, so it needs no margin, and it is turned straight; unless
    /// it touches the edge of the glass, where what shows may end before the paper does. White paper does
    /// not show on the white lid, so a sheet is its text with a margin around.
    /// </summary>
    private static CutFrame FrameOf(BedItem item, Pix page, int dpi, bool receipts)
    {
        if (item.Kind == ItemKind.Photo)
            return new CutFrame(item.Bounds.Shrink(PhotoTrim * dpi), ItemKind.Photo);
        int margin = (int)(DocumentMargin * dpi);
        CutFrame frame = item.Parts is [{ HasText: true } solid]
                         && solid.Box.X >= margin && solid.Box.Y >= margin
                         && solid.Box.Right <= page.Width - margin && solid.Box.Bottom <= page.Height - margin
            ? new CutFrame(solid.Bounds.Shrink(PhotoTrim * dpi), ItemKind.Document)
            : SheetFrame(item.Box, page, dpi);
        return frame with { Receipt = receipts && IsReceipt(item, page, dpi) };
    }

    /// <summary>
    /// Frames adjusted on the preview: which of them are receipts is decided on the full scan (the small
    /// print of a crumpled receipt does not read at the preview's resolution). A frame is a receipt when
    /// it covers mostly a receipt found there.
    /// </summary>
    public static IReadOnlyList<CutFrame> MarkReceipts(Pix page, IReadOnlyList<CutFrame> frames, PipelineOptions options)
    {
        if (!options.Receipts || frames.All(f => f.Kind != ItemKind.Document))
            return frames;
        List<PixelBox> receipts = Plan(page, options).Where(f => f.Receipt).Select(f => BoxOf(f.Rect)).ToList();
        return frames.Select(f => f with
        {
            Receipt = f.Kind == ItemKind.Document && receipts.Any(r => MostlyCovers(BoxOf(f.Rect), r)),
        }).ToList();
    }

    private static PixelBox BoxOf(RotatedRect r)
    {
        (double X, double Y)[] c = r.Corners();
        int x0 = (int)c.Min(p => p.X), y0 = (int)c.Min(p => p.Y);
        return new PixelBox(x0, y0, (int)c.Max(p => p.X) - x0, (int)c.Max(p => p.Y) - y0);
    }

    /// <summary>The frame holds at least half of the receipt, and the receipt fills at least half of the frame.</summary>
    private static bool MostlyCovers(PixelBox frame, PixelBox receipt)
    {
        long w = Math.Min(frame.Right, receipt.Right) - Math.Max(frame.X, receipt.X);
        long h = Math.Min(frame.Bottom, receipt.Bottom) - Math.Max(frame.Y, receipt.Y);
        if (w <= 0 || h <= 0)
            return false;
        long common = w * h;
        return common * 2 >= (long)receipt.Width * receipt.Height && common * 2 >= (long)frame.Width * frame.Height;
    }

    /// <summary>
    /// A receipt is at least this many times longer than wide (real ones: 2.7 to 3.8). An ID or a bank
    /// card (1.6) and a business card (1.75) are slips full of text too, but not that long.
    /// </summary>
    public const double MinReceiptElongation = 2.0;

    /// <summary>
    /// A receipt is printed in black or gray, on white or one-colored paper: at most this share of its
    /// print is in color (<see cref="ContentGuess.PrintColor"/>; real ones 0, a small colored logo stays
    /// under it). An ID card has 0.3, a business card 0.08 and more.
    /// </summary>
    public const double MaxReceiptColor = 0.15;

    /// <summary>
    /// A store receipt: a long slip of paper (<see cref="BedLayout.IsSlip"/>) full of lines of text, in
    /// black on one-colored paper. A card is too short and colorful for one, a page is wider, a note or a
    /// label has few lines.
    /// </summary>
    public static bool IsReceipt(BedItem item, Pix page, int dpi) =>
        item.Kind == ItemKind.Document && BedLayout.IsSlip(item.Parts, dpi)
        && BedLayout.Size(item.Parts) is var (narrow, length) && length >= MinReceiptElongation * narrow
        && ContentGuess.CountTextLines(page, item.Box) >= ContentGuess.MinTextLines
        && ContentGuess.PrintColor(page, item.Box) <= MaxReceiptColor;

    private static CutFrame SheetFrame(PixelBox box, Pix page, int dpi)
    {
        PixelBox c = WithMargin(box, (int)(DocumentMargin * dpi), page);
        return new CutFrame(new RotatedRect(c.X + c.Width / 2.0, c.Y + c.Height / 2.0, c.Width, c.Height, 0), ItemKind.Document);
    }

    /// <summary>Width of the dark band along the edges of the glass, inches (up to about 0.13 on the HP).</summary>
    private const double GlassEdge = 0.15;

    private static Pix WithoutGlassEdge(Pix page) => PageTools.WhitenBorder(page, GlassEdge);

    /// <param name="shapes">The page as stickers are looked for on it (see <see cref="WithoutGlassEdge"/>).</param>
    private static Pix CutPhoto(Pix page, Pix shapes, CutFrame frame, PipelineOptions options)
    {
        int dpi = page.XRes > 0 ? page.XRes : 300;
        if (TryCutout(shapes, frame.Rect.Shrink(-Cutout.SearchMargin * dpi), (int)(Cutout.SearchMargin * dpi), frame, options) is Pix shape)
            return shape;

        // A manual frame is straightened along the drawn rectangle whatever the Deskew option says:
        // the user rotated it on purpose.
        Pix image = PageTools.Extract(page, frame.Rect, options.Deskew || frame.Manual);

        // A whole sheet of colored paper looks solid, like a photo, to the layout: mostly one even color
        // (the paper), it is a sheet after all.
        if (options.WhitePaper && PageTools.LooksLikePaper(image))
            image = PageTools.WhitenPaper(image);
        if (options.AutoCrop && !frame.Manual)
            image = PageTools.TrimFringe(PageTools.TrimLightBorder(image), page.XRes > 0 ? page.XRes : 300);
        if (options.AutoOrient && PageTools.FindTextRotation(image, PhotoTextConfidence) is int turn and not 0)
            image = FrameCodec.Rotate(image, turn);
        return image;
    }

    /// <summary>
    /// A sticker or another shape that is not a rectangle, cut along its outline (see <see cref="Cutout"/>);
    /// null when cut-outs are off or the object is a rectangle (a photo, a sheet).
    /// </summary>
    /// <param name="margin">How far the object's own frame lies inside <paramref name="around"/>, pixels.</param>
    private static Pix? TryCutout(Pix page, RotatedRect around, int margin, CutFrame frame, PipelineOptions options)
    {
        if (!options.Stickers || frame.Manual)
            return null;
        int dpi = page.XRes > 0 ? page.XRes : 300;
        if (Cutout.Cut(PageTools.Extract(page, around, options.Deskew), dpi, margin) is not Pix shape)
            return null;
        if (options.AutoOrient && PageTools.FindTextRotation(shape, PhotoTextConfidence) is int turn and not 0)
            shape = FrameCodec.Rotate(shape, turn);
        return shape;
    }

    /// <summary>A sheet: cut out with its margin, then straightened by its text lines and turned upright.</summary>
    private static Pix CutSheet(Pix page, CutFrame frame, PipelineOptions options)
    {
        Pix sheet = PageTools.Extract(page, frame.Rect);
        if (options.AutoCrop && !frame.Manual)
            sheet = PageTools.TrimDarkEdges(sheet);
        if (options.WhitePaper)
            sheet = PageTools.WhitenPaper(sheet);
        if (options.Deskew)
            sheet = PageTools.RotateSmall(sheet, PageTools.FindSkew(sheet));
        if (options.AutoOrient && PageTools.FindTextRotation(sheet) is int turn and not 0)
            sheet = FrameCodec.Rotate(sheet, turn);
        return sheet;
    }

    private static PixelBox WithMargin(PixelBox b, int m, Pix page)
    {
        int x = Math.Max(0, b.X - m), y = Math.Max(0, b.Y - m);
        int r = Math.Min(page.Width, b.Right + m), bottom = Math.Min(page.Height, b.Bottom + m);
        return new PixelBox(x, y, Math.Max(1, r - x), Math.Max(1, bottom - y));
    }

    /// <summary>Top to bottom, then left to right, so file numbers follow the layout on the glass.</summary>
    private static IEnumerable<BedItem> OrderForReading(IReadOnlyList<BedItem> items)
    {
        double rowTolerance = Math.Max(1, items.Min(o => Math.Min(o.Bounds.Width, o.Bounds.Height)) / 2);
        return items.OrderBy(o => Math.Round(o.Bounds.Cy / rowTolerance)).ThenBy(o => o.Bounds.Cx);
    }
}
