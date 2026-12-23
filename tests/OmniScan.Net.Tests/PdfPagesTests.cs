using System;
using System.IO;
using Leptonica;
using OmniScan.Net.Core;
using OmniScan.Net.Imaging;

namespace OmniScan.Net.Tests;

public sealed class PdfPagesTests
{
    private const int Dpi = 100;

    /// <summary>A letter-size bed with dark glass-edge strips and, optionally, "text" bars in a pattern.</summary>
    private static ScannedFrame Sheet(int pattern)
    {
        int w = (int)(8.5 * Dpi), h = (int)(11.7 * Dpi);
        Pix pix = Pix.Create(w, h, 32);
        uint[] data = pix.Data;
        int wpl = pix.Wpl;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                bool edge = x < 3 || y > h - 4;
                bool text = pattern > 0 && x > 80 && x < w - 80 && y > 100 && y < h - 150
                            && ((y / 14) % 2 == 0) && (((x + y / 14 * pattern * 37) / 40) % 3 != 0);
                uint g = edge ? 40u : text ? 30u : 250u;
                data[y * wpl + x] = (g << 24) | (g << 16) | (g << 8);
            }
        }

        return new ScannedFrame(Pix.WriteMemBmp(pix), "image/bmp", Dpi);
    }

    [Fact]
    public void EmptyGlass_IsReportedAsEmpty()
    {
        (PdfPage? page, PageCheck check) = PdfPages.Make(Sheet(0), 0, true, true, null);
        Assert.Null(page);
        Assert.Equal(PageCheck.Empty, check);
    }

    [Fact]
    public void EmptyGlass_CanBeAddedAnyway()
    {
        (PdfPage? page, PageCheck check) = PdfPages.Make(Sheet(0), 0, true, true, null, allowBlank: true);
        Assert.NotNull(page);
        Assert.Equal(PageCheck.Page, check);
    }

    [Fact]
    public void SameSheetTwice_IsUnchanged_DifferentSheet_IsANewPage()
    {
        (PdfPage? first, PageCheck c1) = PdfPages.Make(Sheet(1), 0, false, false, null);
        (PdfPage? again, PageCheck c2) = PdfPages.Make(Sheet(1), 0, false, false, first);
        (PdfPage? other, PageCheck c3) = PdfPages.Make(Sheet(2), 0, false, false, first);

        Assert.Equal(PageCheck.Page, c1);
        Assert.NotNull(first);
        Assert.Equal(PageCheck.Unchanged, c2);
        Assert.Null(again);
        Assert.Equal(PageCheck.Page, c3);
        Assert.NotNull(other);
    }

    [Fact]
    public void Page_KeepsTheWholeBedAndWhitensTheEdges()
    {
        (PdfPage? page, _) = PdfPages.Make(Sheet(1), 0, false, false, null);
        Pix pix = Pix.ReadMemPng(page!.Png);

        Assert.Equal((int)(8.5 * Dpi), pix.Width);
        Assert.Equal((int)(11.7 * Dpi), pix.Height);
        pix.GetRGBPixel(1, 500, out int r, out _, out _);
        Assert.Equal(255, r);
    }

    [Fact]
    public void Rotate_SwapsSides()
    {
        (PdfPage? page, _) = PdfPages.Make(Sheet(1), 0, false, false, null);
        PdfPage turned = PdfPages.Rotate(page!, 90);
        Pix pix = Pix.ReadMemPng(turned.Png);
        Assert.Equal((int)(11.7 * Dpi), pix.Width);
    }

    [Fact]
    public void Save_WritesOneMultiPagePdf()
    {
        using TempFolder temp = new();
        (PdfPage? a, _) = PdfPages.Make(Sheet(1), 0, false, false, null);
        (PdfPage? b, _) = PdfPages.Make(Sheet(2), 0, false, false, a);
        (PdfPage? c, _) = PdfPages.Make(Sheet(3), 0, false, false, b);

        string path = PdfPages.Save([a!, b!, c!], temp.Path, new DateTime(2026, 11, 23), 90);

        Assert.Equal(Path.Combine(temp.Path, "2026-11-23", "scan_001.pdf"), path);
        Assert.Equal(3, PdfIo.GetPageCount(path));
    }

    [Fact]
    public void SaveTo_OverwritesTheSamePdfWithMorePages()
    {
        using TempFolder temp = new();
        (PdfPage? a, _) = PdfPages.Make(Sheet(1), 0, false, false, null);
        (PdfPage? b, _) = PdfPages.Make(Sheet(2), 0, false, false, a);
        string path = PdfPages.Save([a!], temp.Path, new DateTime(2026, 11, 23), 90);

        PdfPages.SaveTo([a!, b!], path, 90);

        Assert.Equal(2, PdfIo.GetPageCount(path));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    /// <summary>The same sheet printed on yellow paper.</summary>
    private static ScannedFrame YellowSheet()
    {
        Pix pix = Pix.ReadMem(Sheet(3).Data);
        uint[] data = pix.Data;
        for (int i = 0; i < data.Length; i++)
        {
            if (data[i] >> 24 == 250)
                data[i] = 0xF5DC3C00u;
        }

        return new ScannedFrame(Pix.WriteMemBmp(pix), "image/bmp", Dpi);
    }

    /// <summary>
    /// A yellow sheet with "text" that covers less than half of a white lid: the lid is the most common
    /// light color of the bed, the paper is not.
    /// </summary>
    private static ScannedFrame SmallYellowSheet(out PixelBox paper)
    {
        Pix pix = Pix.ReadMem(Sheet(3).Data);
        int w = pix.Width, h = pix.Height;
        paper = new PixelBox(60, 60, (int)(w * 0.55), (int)(h * 0.65));
        uint[] data = pix.Data;
        int wpl = pix.Wpl;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                bool inside = x >= paper.X && x < paper.Right && y >= paper.Y && y < paper.Bottom;
                uint p = data[y * wpl + x];
                if (p >> 24 == 250)
                    data[y * wpl + x] = inside ? 0xF5DC3C00u : 0xFDFDFD00u;
                else if (!inside && p >> 24 == 30)
                    data[y * wpl + x] = 0xFDFDFD00u;
            }
        }

        return new ScannedFrame(Pix.WriteMemBmp(pix), "image/bmp", Dpi);
    }

    [Fact]
    public void WhitePaper_OnASheetSmallerThanTheGlass_TakesThePaperNotTheLid()
    {
        PdfPage white = PdfPages.Make(SmallYellowSheet(out PixelBox paper), 0, false, false, null, whitePaper: true).Page!;
        Pix page = PdfPages.Decode(white);

        Assert.Equal(8, page.Depth);   // colored paper found: gray, like a photocopy
        // A blank part of the sheet (between the text rows) and the lid around it are white now.
        page.GetPixel(paper.X + 10, paper.Y + 10, out uint onPaper);
        page.GetPixel(page.Width - 20, page.Height / 2, out uint onLid);
        Assert.True(onPaper >= 245, $"paper {onPaper}");
        Assert.True(onLid >= 245, $"lid {onLid}");
    }

    /// <summary>
    /// A gray scan as some scanners send it (Canon CanoScan): 8 bpp with a gray palette, light gray paper
    /// (244) with dark text rows.
    /// </summary>
    private static ScannedFrame PalettedGraySheet()
    {
        int w = (int)(8.5 * Dpi), h = (int)(11.7 * Dpi);
        Pix gray = Pix.Create(w, h, 8);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                gray.SetPixel(x, y, x > 80 && x < w - 80 && y > 100 && y < h - 150 && (y / 14) % 2 == 0 && (x / 40) % 3 != 0 ? 40u : 244u);
        Pix paletted = gray.ConvertGrayToColormap();
        Assert.NotNull(paletted.Colormap);
        return new ScannedFrame(Pix.WriteMemBmp(paletted), "image/bmp", Dpi);
    }

    [Fact]
    public void GrayWithAPalette_IsDecodedAsPlainGray_AndItsPaperMadeWhite()
    {
        ScannedFrame frame = PalettedGraySheet();
        Pix decoded = FrameCodec.Decode(frame);
        Assert.Null(decoded.Colormap);
        Assert.Equal(8, decoded.Depth);

        Pix page = PdfPages.Decode(PdfPages.Make(frame, 0, false, false, null, whitePaper: true).Page!);
        page.GetPixel(40, 40, out uint paper);
        Assert.True(paper >= 250, $"paper {paper}");
    }

    /// <summary>
    /// A yellow sheet put on the glass 6 degrees off, with the dark shadow along two edges of the glass
    /// (0.12", as on the HP), at 300 dpi: straightened, the shadow would lie across the page and join the sheet.
    /// </summary>
    private static ScannedFrame CrookedYellowSheet(out (int X, int Y) blank)
    {
        const int dpi = 300;
        int w = (int)(8.5 * dpi), h = (int)(11.7 * dpi), band = (int)(0.12 * dpi);
        double a = 6 * Math.PI / 180, cx = w * 0.45, cy = h * 0.5 + 40, c = Math.Cos(a), sn = Math.Sin(a);
        double halfW = 660, halfH = 1720;   // the sheet, about 4.4" by 11.5": turned, a corner lies on the shadow
        Pix pix = Pix.Create(w, h, 32);
        uint[] data = pix.Data;
        int wpl = pix.Wpl;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                double sx = (x - cx) * c + (y - cy) * sn, sy = -(x - cx) * sn + (y - cy) * c;
                bool sheet = Math.Abs(sx) < halfW && Math.Abs(sy) < halfH;
                bool text = sheet && Math.Abs(sx) < halfW - 150 && ((int)(sy + h) / 40) % 2 == 0 && ((int)(sx + w) / 30) % 3 != 0;
                (uint r, uint g, uint b) = x >= w - band || y >= h - band ? (40u, 40u, 40u)
                    : text ? (30u, 30u, 30u) : sheet ? (245u, 240u, 150u) : (250u, 250u, 250u);
                data[y * wpl + x] = (r << 24) | (g << 16) | (b << 8);
            }
        }

        // A blank spot of the sheet (in its margin), where it will be once straightened: near the middle.
        blank = ((int)(cx + (halfW - 60)), (int)cy);
        return new ScannedFrame(Pix.WriteMemBmp(pix), "image/bmp", dpi);
    }

    [Fact]
    public void WhitePaper_OnACrookedSheet_IsMadeWhite_AfterStraightening()
    {
        PdfPage page = PdfPages.Make(CrookedYellowSheet(out (int X, int Y) blank), 0, true, false, null, whitePaper: true).Page!;
        Pix done = PdfPages.Decode(page);
        Assert.Equal(8, done.Depth);   // colored paper found: gray, like a photocopy
        done.GetPixel(blank.X, blank.Y, out uint paper);
        Assert.True(paper >= 240, $"paper {paper}");
    }

    [Fact]
    public void WhitePaper_IsSwitchedOnAndOff_WithoutScanningAgain()
    {
        PdfPage plain = PdfPages.Make(YellowSheet(), 0, false, false, null).Page!;
        PdfPage white = PdfPages.Make(YellowSheet(), 0, false, false, null, whitePaper: true).Page!;

        Assert.False(plain.IsWhitePaper);
        Assert.True(white.IsWhitePaper);
        Assert.Equal(8, PdfPages.Decode(white).Depth);   // colored paper: gray, like a photocopy

        PdfPage back = PdfPages.WithWhitePaper(white, false);
        Assert.False(back.IsWhitePaper);
        Assert.Equal(plain.Png, back.Png);

        PdfPage again = PdfPages.WithWhitePaper(back, true);
        Assert.True(again.IsWhitePaper);
        Assert.Same(again, PdfPages.WithWhitePaper(again, true));
    }

    [Fact]
    public void WhitePaper_IsKept_WhenThePageIsTurned()
    {
        PdfPage white = PdfPages.Make(YellowSheet(), 0, false, false, null, whitePaper: true).Page!;

        PdfPage turned = PdfPages.Rotate(white, 90);
        PdfPage back = PdfPages.WithWhitePaper(turned, false);

        Assert.True(turned.IsWhitePaper);
        Pix plain = PdfPages.Decode(back);
        Assert.Equal(PdfPages.Decode(white).Height, plain.Width);
        Assert.Equal(32, plain.Depth);
    }
}
