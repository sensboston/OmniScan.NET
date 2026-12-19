using System.Collections.Generic;
using System.Linq;
using Leptonica;
using OmniScan.Net.Assist;
using OmniScan.Net.Imaging;

namespace OmniScan.Net.Tests;

public sealed class FaintRestoreTests
{
    /// <summary>Words of one column, one line each, top to bottom.</summary>
    private static List<TextWord> Column(double x, params string[] lines)
    {
        List<TextWord> words = [];
        for (int i = 0; i < lines.Length; i++)
        {
            double left = x;
            foreach (string word in lines[i].Split(' '))
            {
                words.Add(new TextWord(word, left, i * 50, word.Length * 20, 30, (int)x * 1000 + i));
                left += word.Length * 20 + 20;
            }
        }

        return words;
    }

    private static string[] DisputedWords(List<TextWord> words, string reading) =>
        [.. FaintRestore.Disputed(words, reading).Order().Select(i => words[i].Text)];

    [Fact]
    public void Confirmed_Words_AreNotDisputed_AndUnreadLettersMatchAnyLetter()
    {
        List<TextWord> words = Column(500, "DRIVER: Richard M", "TOTAL: $703.50");
        Assert.Empty(DisputedWords(words, "D???ER: Richard M\nTOTAL: $703.50"));
    }

    [Fact]
    public void A_Mostly_Unread_Word_ConfirmsNothing()
    {
        // "nonroad" redrawn as "railrad"; the reading made out only its end.
        List<TextWord> words = Column(500, "railrad, locomotive");
        Assert.Equal(["railrad,"], DisputedWords(words, "?????ad, locomotive"));
    }

    [Fact]
    public void A_Different_Or_Unread_Digit_IsDisputed()
    {
        List<TextWord> words = Column(500, "PO Box 761036", "ACCT: 15727");
        Assert.Equal(["761036", "15727"], DisputedWords(words, "PO Box 751036\nACCT: 157?7"));
    }

    [Fact]
    public void Punctuation_IsNotCompared_ButALetterIs()
    {
        List<TextWord> words = Column(500, "GALLONS: 150.00", "DISTILLATI");
        Assert.Equal(["DISTILLATI"], DisputedWords(words, "GALLONS: 150-00\nDISTILLAT1"));
    }

    [Fact]
    public void A_Word_IsConfirmed_WhereItStands_NotByTheSameWordElsewhere()
    {
        // "TANK: 1" redrawn as "THANK YOU"; the real "THANK YOU" is at the end.
        List<TextWord> words = Column(500, "ACCT: 15727", "THANK YOU", "ORDER: 34893", "PAID THANK YOU");
        Assert.Equal(["THANK", "YOU"], DisputedWords(words, "ACCT: 15727\nTANK: 1\nORDER: 34893\nPAID THANK YOU"));
    }

    [Fact]
    public void Columns_SideBySide_AreMatched_InTheirOwnOrder()
    {
        // The recognizer takes the lines across both columns; the reading takes one column after the other.
        List<TextWord> words = [.. Column(0, "Budget Plans", "Heating"), .. Column(500, "ACCT: 15727", "ORDER: 34893")];
        Assert.Empty(DisputedWords(words, "Budget Plans\nHeating\nACCT: 15727\nORDER: 34893"));
    }

    [Fact]
    public void A_Rule_OfDashes_SaysNothing()
    {
        List<TextWord> words = Column(500, "-------- INVOICE --------");
        Assert.Empty(DisputedWords(words, "INVOICE"));
    }

    [Fact]
    public void Patch_PutsTheScanOverTheBoxes_AndDrawsNothingElse()
    {
        Pix redrawn = Pix.Create(100, 40, 8), scan = Pix.Create(100, 40, 8);
        redrawn.SetAllArbitrary(255);
        scan.SetAllArbitrary(200);

        Pix patched = FaintRestore.Patch(redrawn, scan, [new PixelBox(70, 10, 20, 20)], 2);
        patched.GetPixel(80, 20, out uint inside);
        patched.GetPixel(68, 8, out uint margin);
        patched.GetPixel(50, 20, out uint outside);
        patched.GetPixel(66, 6, out uint beyond);
        Assert.Equal(200u, inside);
        Assert.Equal(200u, margin);
        Assert.Equal(255u, outside);
        Assert.Equal(255u, beyond);
    }

    [Fact]
    public void Likeness_IsHigh_ForTheSameMarks_AndLow_ForOthers()
    {
        Pix a = Pix.Create(80, 40, 8), b = Pix.Create(80, 40, 8), c = Pix.Create(80, 40, 8);
        foreach (Pix p in new[] { a, b, c })
            p.SetAllArbitrary(255);
        for (int y = 10; y < 30; y++)
        {
            a.SetPixel(20, y, 0);
            b.SetPixel(21, y, 40);   // the same stroke a pixel aside, a little lighter
            c.SetPixel(60, y, 0);    // a stroke elsewhere
        }

        PixelBox box = new(0, 0, 80, 40);
        Assert.True(FaintRestore.Likeness(a, b, box, 4) > 0.9);
        Assert.True(FaintRestore.Likeness(a, c, box, 4) < 0.3);
    }

    [Fact]
    public void Models_TheNewestImageModel_AndTheNewestAstra()
    {
        string[] models = ["gpt-image-2", "gpt-image-2.5-flare", "gpt-image-2.6-sunburst", "gpt-image-2.6-flare", "gpt-image-1-mini",
            "gpt-6-luna", "gpt-6.1-astra", "gpt-6.3-astra", "gpt-6.3-astra-healthcare", "gpt-6.3-astra-2026-09-08"];
        Assert.Equal("gpt-image-2.6-sunburst", AssistProviders.NewestImageModel(models));
        Assert.Equal("gpt-6.3-astra", AssistProviders.CarefulModel(AssistProvider.OpenAI, models));
        Assert.Null(AssistProviders.CarefulModel(AssistProvider.Google, models));
        Assert.Null(AssistProviders.NewestImageModel(["gpt-6-luna"]));
    }
}
