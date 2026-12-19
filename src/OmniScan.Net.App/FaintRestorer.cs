using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Leptonica;
using OmniScan.Net.Assist;
using OmniScan.Net.Imaging;
using OmniScan.Net.Ocr;

namespace OmniScan.Net.App;

/// <summary>
/// A PDF page with faint print redrawn sharp by the online service (OpenAI's image model), checked
/// word by word (see <see cref="FaintRestore"/>): what the careful reading of the scan does not confirm
/// is shown as the scan itself. Only the area of the document is sent, fitted into a size the
/// service takes; the result is put back into the page in its place.
/// </summary>
internal static class FaintRestorer
{
    /// <summary>The redrawn page and how many words were left as scanned; null when nothing was done (the page
    /// reads well as it is, or the service is not one that redraws).</summary>
    public sealed record Result(PdfPage Page, int Disputed, int Words)
    {
        /// <summary>The page as the service redrew it, before the check (to look at).</summary>
        public Pix? Redrawn { get; init; }
    }

    /// <summary>From this share of the faint print taken as words by the recognizer, the page reads as it is.</summary>
    private const double Readable = 0.5;

    /// <summary>From this likeness a redrawn word is the scan's own print, copied.</summary>
    private const double Copied = 0.9;

    public static async Task<Result?> RestoreAsync(AssistClient client, PdfPage page, string? language, CancellationToken cancellationToken)
    {
        if (client.ImageModel is null || !PageReader.IsAvailable)
            return null;

        Pix white = To8(PdfPages.Decode(page));
        Pix plain = PdfPages.PlainOf(page);
        int dpi = page.Dpi;
        if (page.Faint is not { } faint || AreaAround(faint.Box, white, dpi) is not { } area)
            return null;

        Pix whiteArea = Clip(white, area.X, area.Y, area.Width, area.Height);
        Pix plainArea = Clip(plain, area.X, area.Y, area.Width, area.Height);

        // Faint print the filters here made readable (the recognizer takes most of it as words) is not sent.
        whiteArea.SetResolution(dpi, dpi);
        IReadOnlyList<TextWord> ours = await PageReader.ReadAsync(whiteArea, language, cancellationToken).ConfigureAwait(false);
        if (faint.Coverage(ours.Select(w => new PixelBox(area.X + (int)w.X, area.Y + (int)w.Y, (int)Math.Ceiling(w.Width), (int)Math.Ceiling(w.Height)))) >= Readable)
            return null;

        // The careful reading of the scan goes at the same time as the redrawing (it does not wait for it).
        byte[] jpeg = FrameCodec.Encode(whiteArea, OmniScan.Net.Core.OutputFormat.Jpeg, 90);
        Task<string?> reading = client.AskAsync(FaintRestore.ReadPrompt, [jpeg], 6000, cancellationToken, client.CarefulModel);

        // A tall area goes in bands (cut between lines of text), each at near its own resolution: the service
        // takes 1024x1536 at most, and letters made smaller come back less sure. The bands go at once.
        int[] cuts = Bands(whiteArea);
        Task<Pix>[] bands = new Task<Pix>[cuts.Length - 1];
        for (int k = 0; k < bands.Length; k++)
        {
            Pix band = Clip(plainArea, 0, cuts[k], area.Width, cuts[k + 1] - cuts[k]);
            bands[k] = RedrawAsync(client, band, cancellationToken);
        }

        Pix back = Pix.Create(area.Width, area.Height, 8);
        back.SetAll();
        Pix[] redrawn = await Task.WhenAll(bands).ConfigureAwait(false);
        for (int k = 0; k < redrawn.Length; k++)
            Paste(back, redrawn[k], 0, cuts[k]);
        back.SetResolution(dpi, dpi);

        // The two readings: the redrawn area by the recognizer here, the scan by the careful model.
        IReadOnlyList<TextWord> words = await PageReader.ReadAsync(back, language, cancellationToken).ConfigureAwait(false);
        string? read = await reading.ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(read) || words.Count == 0)
            return null;

        IReadOnlySet<int> disputed = FaintRestore.Disputed(words, read);
        // An unsure number shows as scanned, unless it was drawn just as the scan shows it (clear print,
        // only copied); an unsure word stays as redrawn (a wrong letter misleads far less than a wrong digit).
        int cell = Math.Max(2, dpi / 75);
        List<PixelBox> unsure = disputed.Select(i => words[i])
            .Where(w => w.Text.Any(char.IsDigit))
            .Select(w => new PixelBox((int)w.X, (int)w.Y, Math.Max(1, (int)Math.Ceiling(w.Width)), Math.Max(1, (int)Math.Ceiling(w.Height))))
            .Where(b => FaintRestore.Likeness(back, whiteArea, b, cell) < Copied)
            .ToList();
        Pix patched = FaintRestore.Patch(back, whiteArea, unsure, Math.Max(2, dpi / 100));

        Pix full = Pix.Copy(null, white);
        Paste(full, patched, area.X, area.Y);
        full.SetResolution(dpi, dpi);
        Pix raw = Pix.Copy(null, white);
        Paste(raw, back, area.X, area.Y);
        return new Result(PdfPages.FromImage(full, dpi), unsure.Count, words.Count) { Redrawn = raw };
    }

    /// <summary>
    /// Has the service redraw one band; it comes back of the band's size. Fitted into 1024x1536 or
    /// 1536x1024 (whichever is nearer its shape), padded with white.
    /// </summary>
    private static async Task<Pix> RedrawAsync(AssistClient client, Pix band, CancellationToken cancellationToken)
    {
        (int outW, int outH) = band.Height >= band.Width ? (1024, 1536) : (1536, 1024);
        double scale = Math.Min((double)outW / band.Width, (double)outH / band.Height);
        int fitW = (int)Math.Round(band.Width * scale), fitH = (int)Math.Round(band.Height * scale);
        int padX = (outW - fitW) / 2, padY = (outH - fitH) / 2;
        Pix sent = Canvas(band.ScaleToSize(fitW, fitH), outW, outH, padX, padY);
        byte[] png = await client.EditImageAsync(FaintRestore.RedrawPrompt, Pix.WriteMemPng(sent, 0), $"{outW}x{outH}", cancellationToken,
            Quality)
            .ConfigureAwait(false);
        Pix redrawn = To8(Pix.ReadMemPng(png));
        if (redrawn.Width != outW || redrawn.Height != outH)
            redrawn = redrawn.ScaleToSize(outW, outH);
        return To8(Clip(redrawn, padX, padY, fitW, fitH).ScaleToSize(band.Width, band.Height));
    }

    /// <summary>The scale an image of this size is sent at (fitted into the larger of the two shapes).</summary>
    private static double SentScale(int w, int h) => Math.Max(Math.Min(1024.0 / w, 1536.0 / h), Math.Min(1536.0 / w, 1024.0 / h));

    /// <summary>
    /// Rows to cut the area at, top and bottom included: as few bands as send it at nearly full size
    /// (four at most), each cut at the emptiest row near its even place, so that no line of text is cut.
    /// </summary>
    private static int[] Bands(Pix area)
    {
        int w = area.Width, h = area.Height;
        int n = 1;
        while (n < MaxBands && SentScale(w, (h + n - 1) / n) < FullEnough)
            n++;
        if (n == 1)
            return [0, h];

        // Darkness of each row, summed over a few rows around it.
        double[] rows = new double[h];
        for (int y = 0; y < h; y++)
        {
            double sum = 0;
            for (int x = 0; x < w; x++)
            {
                area.GetPixel(x, y, out uint v);
                sum += 255 - v;
            }

            rows[y] = sum;
        }

        int[] cuts = new int[n + 1];
        cuts[n] = h;
        for (int k = 1; k < n; k++)
        {
            int ideal = k * h / n, reach = h / (4 * n), best = ideal;
            double least = double.MaxValue;
            for (int y = Math.Max(cuts[k - 1] + 1, ideal - reach); y <= Math.Min(h - 2, ideal + reach); y++)
            {
                double ink = 0;
                for (int d = -3; d <= 3; d++)
                    ink += rows[Math.Clamp(y + d, 0, h - 1)];
                if (ink < least)
                {
                    least = ink;
                    best = y;
                }
            }

            cuts[k] = best;
        }

        return cuts;
    }

    private const int MaxBands = 4;

    /// <summary>
    /// How much work the service puts into a band: "medium" is twice as fast as "high" (13 s against 25 s
    /// a band) and draws text as clean; smaller bands sent instead would cost letters.
    /// </summary>
    private const string Quality = "medium";

    /// <summary>A band sent at this scale or more keeps its letters as they are.</summary>
    private const double FullEnough = 0.9;

    /// <summary>The area of faint print with a margin (a quarter of an inch), within the page.</summary>
    private static PixelBox? AreaAround(PixelBox faint, Pix page, int dpi)
    {
        int m = dpi / 4;
        int x0 = Math.Max(0, faint.X - m), y0 = Math.Max(0, faint.Y - m);
        int x1 = Math.Min(page.Width, faint.Right + m), y1 = Math.Min(page.Height, faint.Bottom + m);
        return x1 - x0 < 64 || y1 - y0 < 64 ? null : new PixelBox(x0, y0, x1 - x0, y1 - y0);
    }

    private static Pix To8(Pix image) => image.Depth switch
    {
        8 when image.Colormap is null => image,
        32 => image.ConvertRGBToLuminance(),
        _ => image.ConvertTo8(false),
    };

    /// <summary>A white image of the given size with <paramref name="image"/> at (x, y).</summary>
    private static Pix Canvas(Pix image, int w, int h, int x, int y)
    {
        Pix canvas = Pix.Create(w, h, image.Depth);
        if (image.Depth == 32)
            canvas.SetAllArbitrary(0xffffff00);
        else
            canvas.SetAll();
        Paste(canvas, image, x, y);
        return canvas;
    }

    private static Pix Clip(Pix image, int x, int y, int w, int h) =>
        image.ClipRectangle(Box.Create(x, y, w, h), out _) ?? throw new InvalidOperationException("Nothing to clip.");

    private static void Paste(Pix target, Pix image, int x, int y) =>
        target.Rasterop(x, y, image.Width, image.Height, L.PIX_SRC, image, 0, 0);
}
