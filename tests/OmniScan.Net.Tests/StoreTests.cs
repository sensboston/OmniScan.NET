using System;
using System.IO;
using Leptonica;
using OmniScan.Net.Core;
using OmniScan.Net.Imaging;
using OmniScan.Net.Store;

namespace OmniScan.Net.Tests;

/// <summary><see cref="ScanSaver.OutputFilter"/> is static: these tests run alone.</summary>
[CollectionDefinition(nameof(StoreTests), DisableParallelization = true)]
public sealed class StoreTestsCollection;

[Collection(nameof(StoreTests))]
public sealed class StoreTests
{
    private static Pix White(int width, int height, int depth)
    {
        Pix pix = Pix.Create(width, height, depth);
        pix.SetAllArbitrary(depth switch { 32 => 0xFFFFFF00u, 8 => 255u, _ => 0u });
        return pix;
    }

    /// <summary>The share of pixels darker than white, and whether the corners stayed white.</summary>
    private static (double Marked, bool CornersWhite) Measure(Pix pix)
    {
        Pix gray = pix.Depth == 8 ? pix : pix.ConvertTo8(false);
        int marked = 0;
        for (int y = 0; y < gray.Height; y++)
            for (int x = 0; x < gray.Width; x++)
                if (Value(x, y) < 250)
                    marked++;
        bool corners = Value(0, 0) == 255 && Value(gray.Width - 1, gray.Height - 1) == 255;
        return ((double)marked / (gray.Width * gray.Height), corners);

        uint Value(int x, int y)
        {
            gray.GetPixel(x, y, out uint v);
            return v;
        }
    }

    [Theory]
    [InlineData(32, 32)]
    [InlineData(8, 8)]
    [InlineData(1, 8)]
    public void Watermark_MarksAcrossTheImage_KeepsTheOriginal(int depth, int markedDepth)
    {
        Pix page = White(600, 800, depth);

        Pix marked = Watermark.Apply(page);

        Assert.Equal(markedDepth, marked.Depth);
        (double share, bool corners) = Measure(marked);
        Assert.InRange(share, 0.03, 0.4);
        Assert.True(corners);
        Assert.Equal(0.0, Measure(page).Marked);
    }

    [Fact]
    public void OutputFilter_AppliesToTheFile_NotToTheImageKeptForResaving()
    {
        using TempFolder temp = new();
        ScannedFrame frame = new(Pix.WriteMemBmp(White(300, 400, 32)), "image/bmp", 150);
        SaveOptions options = new(temp.Path, new DateTime(2026, 12, 14), OutputFormat.Png, 90, 0, PipelineOptions.None);
        try
        {
            ScanSaver.OutputFilter = Watermark.Apply;
            SaveResult result = ScanSaver.Save(frame, options);

            Assert.True(Measure(Pix.Read(result.Files[0])).Marked > 0.03);
            Assert.Equal(0.0, Measure(result.Images[0]).Marked);
        }
        finally
        {
            ScanSaver.OutputFilter = null;
        }

        SaveResult plain = ScanSaver.Save(frame, options);
        Assert.Equal(0.0, Measure(Pix.Read(plain.Files[0])).Marked);
    }
}
