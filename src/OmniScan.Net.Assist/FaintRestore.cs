using System;
using System.Collections.Generic;
using System.Linq;
using Leptonica;
using OmniScan.Net.Imaging;

namespace OmniScan.Net.Assist;

/// <summary>
/// A page with faint print (a worn dot-matrix invoice, a faded receipt) redrawn sharp by the online
/// service, checked word by word. The redrawn page is read by the text recognition here, the scan
/// itself is read by a careful model that writes "?" for what it cannot make out; a word of the redrawn
/// page that the reading does not confirm is replaced by the scan's own pixels, in a thin frame. So a
/// word the service got wrong shows as the faint original, never as clean wrong text.
/// </summary>
public static class FaintRestore
{
    /// <summary>What the image model is asked to do (it redraws, so it is told hard not to invent).</summary>
    public const string RedrawPrompt =
        "You are restoring a scanned paper document, not creating a new image.\n\n" +
        "The scan shows a document whose printed text is faint (a worn dot-matrix printer, a carbon copy, a faded receipt).\n\n" +
        "Task: make ONLY the faint printed text dark and clearly legible.\n\n" +
        "Strict rules:\n" +
        "- Do not change, add, remove or \"correct\" any character, digit, punctuation or spacing. If a character is unclear, keep it exactly as faint and ambiguous as it is; never guess.\n" +
        "- Digits matter most (amounts, account, order and box numbers, dates, phone numbers): each digit must be the very digit printed, told apart by its dots (3 from 5 and 8, 1 from 7, 0 from 6, 8 and 9). Never make a number look like a more usual one.\n" +
        "- Words are copied letter by letter as printed, even when they look like a misspelling or an unusual name; never replace a word with a similar common word.\n" +
        "- Keep every line exactly where it is: same position, size, font, letter spacing and alignment.\n" +
        "- Keep the pre-printed form text, lines and boxes exactly as they are.\n" +
        "- Make the paper background plain white (remove any tint of the paper).\n" +
        "- Do not reproduce text that shows through from the back side of the paper (mirrored, very light); remove it.\n" +
        "- Output the same size and orientation as the input. No other changes, no styling, no cleanup of layout.";

    /// <summary>What the careful model is asked when it reads the scan.</summary>
    public const string ReadPrompt =
        "Transcribe all printed text of this scanned document exactly as printed, line by line, top to bottom and " +
        "left to right, keeping the order of the lines. Copy every character as it appears; do not correct spelling " +
        "and do not guess: write ? for each character you cannot read with certainty. Leave out any mirrored text that " +
        "shows through from the back of the paper. Output only the lines of text.";

    /// <summary>
    /// The words of <paramref name="redrawn"/> (read from the redrawn page) that <paramref name="reading"/>
    /// (the careful reading of the scan) does not confirm: their indices. The two readers may take columns
    /// side by side in different orders, so each column of the page (lines that overlap across) is matched
    /// on its own, in order, against the whole reading: a word must be confirmed where it stands, not by
    /// the same word somewhere else on the page.
    /// </summary>
    public static IReadOnlySet<int> Disputed(IReadOnlyList<TextWord> redrawn, string reading)
    {
        string[] read = Tokens(reading);
        HashSet<int> disputed = [];
        foreach (List<int> column in Columns(redrawn))
        {
            string[] words = column.Select(i => Clean(redrawn[i].Text)).ToArray();
            foreach (int k in Unconfirmed(words, read))
                disputed.Add(column[k]);
        }

        // A rule of dashes or dots says nothing either way.
        disputed.RemoveWhere(i => Clean(redrawn[i].Text) is { Length: > 0 } w && !w.Any(c => char.IsLetterOrDigit(c) || c == '?'));
        return disputed;
    }

    /// <summary>
    /// The words of a column that a semi-global alignment with the reading leaves unconfirmed (the reading
    /// may have any text before and after the column: other columns).
    /// </summary>
    private static IEnumerable<int> Unconfirmed(string[] words, string[] read)
    {
        int n = words.Length, m = read.Length;
        const int Match = 2, Miss = -1, Gap = -1;
        int[,] score = new int[n + 1, m + 1];
        for (int i = 1; i <= n; i++)
            score[i, 0] = i * Gap;
        for (int i = 1; i <= n; i++)
        {
            for (int j = 1; j <= m; j++)
            {
                int pair = score[i - 1, j - 1] + (Confirms(read[j - 1], words[i - 1]) ? Match : Miss);
                score[i, j] = Math.Max(pair, Math.Max(score[i - 1, j] + Gap, score[i, j - 1] + Gap));
            }
        }

        // The end of the column may be anywhere in the reading.
        int jEnd = 0;
        for (int j = 1; j <= m; j++)
        {
            if (score[n, j] > score[n, jEnd])
                jEnd = j;
        }

        List<int> unconfirmed = [];
        for (int i = n, j = jEnd; i > 0;)
        {
            if (j > 0 && score[i, j] == score[i - 1, j - 1] + (Confirms(read[j - 1], words[i - 1]) ? Match : Miss))
            {
                if (!Confirms(read[j - 1], words[i - 1]))
                    unconfirmed.Add(i - 1);
                i--;
                j--;
            }
            else if (j > 0 && score[i, j] == score[i, j - 1] + Gap)
            {
                j--;
            }
            else
            {
                unconfirmed.Add(i - 1);
                i--;
            }
        }

        return unconfirmed;
    }

    /// <summary>
    /// The words grouped into columns: lines (by <see cref="TextWord.Line"/>) whose spans across overlap are
    /// one column; in each, the words top to bottom and left to right.
    /// </summary>
    private static List<List<int>> Columns(IReadOnlyList<TextWord> words)
    {
        List<(double Left, double Right, double Top, List<int> Words)> lines = words.Select((w, i) => (w, i))
            .GroupBy(x => x.w.Line)
            .Select(g => (g.Min(x => x.w.X), g.Max(x => x.w.X + x.w.Width), g.Min(x => x.w.Y),
                          g.OrderBy(x => x.w.X).Select(x => x.i).ToList()))
            .ToList();
        int[] group = Enumerable.Range(0, lines.Count).ToArray();
        int Find(int a) => group[a] == a ? a : group[a] = Find(group[a]);
        for (int a = 0; a < lines.Count; a++)
        {
            for (int b = a + 1; b < lines.Count; b++)
            {
                if (lines[a].Left < lines[b].Right && lines[b].Left < lines[a].Right)
                    group[Find(a)] = Find(b);
            }
        }

        return Enumerable.Range(0, lines.Count).GroupBy(Find)
            .Select(g => g.Select(k => lines[k]).OrderBy(l => l.Top).SelectMany(l => l.Words).ToList())
            .ToList();
    }

    /// <summary>
    /// A token of the reading confirms a word: the same letters and digits in the same order, where the
    /// reading has "?" any letter, but never a digit: a number is shown redrawn only when it was read in full;
    /// and at least half of it must have been read.
    /// Punctuation is not compared (the redrawn dots of a dot-matrix "150.00" are read as "150·00" or
    /// "150-00"), but a word the recognizer could not read ("?") is never confirmed.
    /// </summary>
    internal static bool Confirms(string reading, string word)
    {
        if (word.Length == 0 || word.Any(c => c == '?' || char.IsControl(c)))
            return false;
        string w = new(word.Where(char.IsLetterOrDigit).ToArray());
        string r = new(reading.Where(c => char.IsLetterOrDigit(c) || c == '?').ToArray());
        if (w.Length == 0 || w.Length != r.Length)
            return false;
        // Mostly unread ("?????ad" for "railrad") confirms nothing: at least half must be read.
        if (r.Count(c => c == '?') * 2 > r.Length)
            return false;
        for (int k = 0; k < w.Length; k++)
        {
            if (r[k] == '?' ? char.IsDigit(w[k]) : char.ToUpperInvariant(r[k]) != char.ToUpperInvariant(w[k]))
                return false;
        }

        return true;
    }

    private static string[] Tokens(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Clean).Where(t => t.Length > 0).ToArray();

    /// <summary>Quotes and dashes that look alike are made the same.</summary>
    private static string Clean(string s) => s.Trim().Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"')
        .Replace('–', '-').Replace('—', '-');

    /// <summary>
    /// How alike the two images are in a box: the correlation of their darkness, averaged over cells of
    /// <paramref name="cell"/> pixels (so a stroke drawn a pixel aside still counts). Near 1 the redrawn word
    /// is the printed one as it is (clear print the service only copied); 0 when either is blank.
    /// </summary>
    public static double Likeness(Pix a, Pix b, PixelBox box, int cell)
    {
        int cw = Math.Max(1, box.Width / cell), ch = Math.Max(1, box.Height / cell);
        double[] x = new double[cw * ch], y = new double[cw * ch];
        for (int cy = 0; cy < ch; cy++)
        {
            for (int cx = 0; cx < cw; cx++)
            {
                double sa = 0, sb = 0;
                for (int dy = 0; dy < cell; dy++)
                {
                    for (int dx = 0; dx < cell; dx++)
                    {
                        int px = Math.Min(a.Width - 1, box.X + cx * cell + dx), py = Math.Min(a.Height - 1, box.Y + cy * cell + dy);
                        a.GetPixel(px, py, out uint va);
                        b.GetPixel(px, py, out uint vb);
                        sa += 255 - va;
                        sb += 255 - vb;
                    }
                }

                x[cy * cw + cx] = sa;
                y[cy * cw + cx] = sb;
            }
        }

        double mx = x.Average(), my = y.Average(), sxy = 0, sxx = 0, syy = 0;
        for (int k = 0; k < x.Length; k++)
        {
            sxy += (x[k] - mx) * (y[k] - my);
            sxx += (x[k] - mx) * (x[k] - mx);
            syy += (y[k] - my) * (y[k] - my);
        }

        return sxx <= 0 || syy <= 0 ? 0 : sxy / Math.Sqrt(sxx * syy);
    }

    /// <summary>
    /// The redrawn page with the scan's own pixels over every box of <paramref name="boxes"/> (plus a little
    /// margin) and a thin gray frame around each where the scan is faint. Both images are 8 bpp and of the same size.
    /// </summary>
    /// <summary>
    /// The redrawn area with the scan's own pixels over each box of <paramref name="asScanned"/> (plus
    /// <paramref name="margin"/> around): unsure numbers, for a wrong digit drawn clean reads as true. Nothing
    /// is drawn that is not on the paper. Both images are 8 bpp and of the same size.
    /// </summary>
    public static Pix Patch(Pix redrawn, Pix scan, IEnumerable<PixelBox> asScanned, int margin)
    {
        if (redrawn.Depth != 8 || scan.Depth != 8 || redrawn.Width != scan.Width || redrawn.Height != scan.Height)
            throw new ArgumentException("Both images must be 8 bpp and of the same size.");
        Pix result = Pix.Copy(null, redrawn);
        int w = result.Width, h = result.Height;
        foreach (PixelBox b in asScanned)
        {
            for (int y = Math.Max(0, b.Y - margin); y < Math.Min(h, b.Bottom + margin); y++)
            {
                for (int x = Math.Max(0, b.X - margin); x < Math.Min(w, b.Right + margin); x++)
                {
                    scan.GetPixel(x, y, out uint v);
                    result.SetPixel(x, y, v);
                }
            }
        }

        return result;
    }
}
