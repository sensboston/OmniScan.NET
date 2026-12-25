using System.Linq;
using Leptonica;
using OmniScan.Net.Imaging;

namespace OmniScan.Net.Tests;

public sealed class FaintPrintTests
{
    private const int Dpi = 300;

    /// <summary>
    /// White paper (8 bpp) with: rows of faint dot-matrix "letters" (dots of 3x3 at 205), a large even
    /// light tint (225), one lone speck (200) and a block of strong print (20).
    /// </summary>
    private static Pix Sheet()
    {
        Pix pix = Pix.Create(1200, 900, 8);
        pix.SetResolution(Dpi, Dpi);
        for (int y = 0; y < pix.Height; y++)
            for (int x = 0; x < pix.Width; x++)
                pix.SetPixel(x, y, 252);

        // Faint letters: 5x7 dot matrices, 4 px pitch, a letter every 28 px, in two rows.
        for (int row = 0; row < 2; row++)
            for (int letter = 0; letter < 12; letter++)
                for (int dy = 0; dy < 7; dy++)
                    for (int dx = 0; dx < 5; dx++)
                    {
                        if ((dx + dy + letter) % 3 == 0)
                            continue;
                        int x0 = 60 + letter * 28 + dx * 4, y0 = 60 + row * 50 + dy * 4;
                        for (int y = y0; y < y0 + 3; y++)
                            for (int x = x0; x < x0 + 3; x++)
                                pix.SetPixel(x, y, 205);
                    }

        for (int y = 400; y < 700; y++)
            for (int x = 60; x < 460; x++)
                pix.SetPixel(x, y, 225);
        pix.SetPixel(800, 450, 200);
        for (int y = 600; y < 640; y++)
            for (int x = 700; x < 1100; x++)
                pix.SetPixel(x, y, 20);
        return pix;
    }

    private static uint At(Pix pix, int x, int y)
    {
        pix.GetPixel(x, y, out uint v);
        return v;
    }

    [Fact]
    public void FaintDots_BecomeDark()
    {
        Pix white = PageTools.WhitenPaper(Sheet());
        // The middle of the second dot of the first letter (the first one is left out by the pattern).
        Assert.True(At(white, 65, 61) < 140, $"dot {At(white, 65, 61)}");
        Assert.True(At(Sheet(), 65, 61) == 205);
    }

    [Fact]
    public void EvenTint_LoneSpeck_AndPaper_StayWhite()
    {
        Pix white = PageTools.WhitenPaper(Sheet());
        Assert.True(At(white, 250, 550) > 230, $"tint {At(white, 250, 550)}");
        Assert.True(At(white, 61, 400) > 230, $"tint edge {At(white, 61, 400)}");
        Assert.True(At(white, 800, 450) > 200, $"speck {At(white, 800, 450)}");   // light gray as before, not darkened
        Assert.True(At(white, 1000, 200) > 245, $"paper {At(white, 1000, 200)}");
    }

    [Fact]
    public void StrongPrint_StaysBlack()
    {
        Pix white = PageTools.WhitenPaper(Sheet());
        Assert.True(At(white, 900, 620) < 20, $"strong {At(white, 900, 620)}");
    }

    [Fact]
    public void A_LightRule_OfAForm_IsLeftAsItIs()
    {
        // A table's thin light rule (2 px at 205, an inch long) on white paper: not faint print.
        Pix pix = Pix.Create(600, 200, 8);
        pix.SetResolution(Dpi, Dpi);
        for (int y = 0; y < pix.Height; y++)
            for (int x = 0; x < pix.Width; x++)
                pix.SetPixel(x, y, 252);
        for (int y = 100; y < 102; y++)
            for (int x = 100; x < 400; x++)
                pix.SetPixel(x, y, 205);

        Pix white = PageTools.WhitenPaper(pix, out FaintArea? faint);
        white.GetPixel(250, 100, out uint v);
        Assert.Null(faint);
        Assert.True(v > 140, $"the rule was darkened to {v}");
    }

    [Fact]
    public void ReadablePrint_InALightToner_IsNotMadeBlackInPatches()
    {
        // Light gray "letters" (bars at 150 on paper at 252: they read well), some near a strong one.
        Pix pix = Pix.Create(900, 300, 8);
        pix.SetResolution(Dpi, Dpi);
        for (int y = 0; y < pix.Height; y++)
            for (int x = 0; x < pix.Width; x++)
                pix.SetPixel(x, y, 252);
        for (int n = 0; n < 12; n++)
            for (int y = 120; y < 160; y++)
                for (int x = 60 + n * 60; x < 66 + n * 60; x++)
                    pix.SetPixel(x, y, 150);
        for (int y = 120; y < 160; y++)
            for (int x = 30; x < 36; x++)
                pix.SetPixel(x, y, 10);   // one strong letter at the start

        Pix white = PageTools.WhitenPaper(pix);
        uint[] levels = new uint[12];
        for (int n = 0; n < 12; n++)
            white.GetPixel(63 + n * 60, 140, out levels[n]);
        // All the same (auto levels may make them all black, but never some black and some gray).
        Assert.True(levels.Max() - levels.Min() <= 12, string.Join(",", levels));
    }

    [Fact]
    public void PalePrint_Enhanced_ItsDarkestBecomesBlack()
    {
        // A light toner: text at 130 on paper at 244, nothing darker on the sheet.
        Pix pix = Pix.Create(900, 600, 8);
        pix.SetResolution(Dpi, Dpi);
        for (int y = 0; y < pix.Height; y++)
            for (int x = 0; x < pix.Width; x++)
                pix.SetPixel(x, y, y % 40 < 12 && x > 50 && x < 850 && (x / 9) % 3 != 0 ? 130u : 244u);

        Pix white = PageTools.Enhance(PageTools.WhitenPaper(pix));
        white.GetPixel(100, 5, out uint text);
        white.GetPixel(100, 30, out uint paper);
        Assert.True(text < 40, $"text {text}");
        Assert.True(paper > 245, $"paper {paper}");
    }

    [Fact]
    public void Enhance_StretchesAllChannelsTogether_SoABlueStampStaysBlue()
    {
        // Washed-out color: paper at 230, a blue mark at (150, 170, 210), dark text at 90.
        Pix pix = Pix.Create(400, 300, 32);
        for (int y = 0; y < pix.Height; y++)
            for (int x = 0; x < pix.Width; x++)
                pix.SetRGBPixel(x, y, 230, 230, 230);
        for (int y = 50; y < 150; y++)
            for (int x = 50; x < 150; x++)
                pix.SetRGBPixel(x, y, 150, 170, 210);
        for (int y = 200; y < 210; y++)
            for (int x = 50; x < 350; x++)
                pix.SetRGBPixel(x, y, 90, 90, 90);

        Pix done = PageTools.Enhance(pix);
        done.GetRGBPixel(100, 100, out int r, out int g, out int b);
        done.GetRGBPixel(10, 10, out int pr, out _, out _);
        done.GetRGBPixel(100, 205, out int tr, out _, out _);
        Assert.True(r < g && g < b && b - r > 60, $"stamp {r},{g},{b}");   // still blue, more so
        Assert.True(pr > 250, $"paper {pr}");
        Assert.True(tr < 10, $"text {tr}");
    }

    [Fact]
    public void ABlueStamp_OnWhitePaper_IsNotDarkened_AsFaintPrint()
    {
        // White paper at 250 with a light blue stamp of thin dots (as faint as faint print, but blue).
        Pix pix = Pix.Create(600, 400, 32);
        pix.SetResolution(Dpi, Dpi);
        for (int y = 0; y < pix.Height; y++)
            for (int x = 0; x < pix.Width; x++)
                pix.SetRGBPixel(x, y, 250, 250, 250);
        for (int y = 100; y < 300; y += 6)
            for (int x = 100; x < 500; x += 6)
                for (int dy = 0; dy < 3; dy++)
                    for (int dx = 0; dx < 3; dx++)
                        pix.SetRGBPixel(x + dx, y + dy, 150, 190, 245);

        Pix white = PageTools.WhitenPaper(pix);
        white.GetRGBPixel(299, 197, out int r, out int g, out int b);   // inside a dot
        Assert.True(b - r > 60 && b > 180, $"stamp {r},{g},{b}");
    }
}
