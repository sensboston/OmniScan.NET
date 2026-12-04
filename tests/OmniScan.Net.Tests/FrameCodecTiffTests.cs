using System.IO;
using Leptonica;
using OmniScan.Net.Core;
using OmniScan.Net.Imaging;

namespace OmniScan.Net.Tests;

public sealed class FrameCodecTiffTests
{
    private static Pix Gradient(int depth)
    {
        Pix pix = Pix.Create(120, 80, depth);
        for (int y = 0; y < 80; y++)
            for (int x = 0; x < 120; x++)
                pix.SetPixel(x, y, depth switch
                {
                    1 => (uint)((x / 10 + y / 10) & 1),
                    8 => (uint)((x * 2 + y) & 0xFF),
                    _ => (uint)(((x * 2) << 24) | ((y * 3) << 16) | ((x + y) << 8)),
                });
        pix.SetResolution(300, 300);
        return pix;
    }

    private static int Compression(byte[] data)
    {
        using MemoryStream stream = new(data);
        Pix.FindTiffCompression(stream, out int comptype);
        return comptype;
    }

    [Theory]
    [InlineData(1, L.IFF_TIFF_G4)]
    [InlineData(8, L.IFF_TIFF_LZW)]
    [InlineData(32, L.IFF_TIFF_LZW)]
    public void Encode_Tiff_IsLossless(int depth, int compression)
    {
        Pix pix = Gradient(depth);

        byte[] data = FrameCodec.Encode(pix, OutputFormat.Tiff, 80);

        Assert.Equal(compression, Compression(data));
        Pix back = Pix.ReadMem(data);
        Assert.Equal(depth == 32 ? 32 : depth, back.Depth);
        Assert.True(Pix.Equal(pix, back), "The image changed on the way through TIFF.");
        Assert.Equal(300, back.XRes);
    }

    [Fact]
    public void Tiff_HasItsExtension() => Assert.Equal(".tif", OutputFormats.Extension(OutputFormat.Tiff));
}
