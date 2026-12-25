using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Leptonica;
using OmniScan.Net.Core;
using OmniScan.Net.Imaging;

namespace OmniScan.Net.Assist;

/// <summary>What the service said about a photo; a field is null when it was not asked or not sure.</summary>
/// <param name="Rotation">Clockwise turn (0/90/180/270) that makes the photo upright.</param>
/// <param name="Description">A short caption in the asked language.</param>
public sealed record PhotoReport(int? Rotation, string? Description);

/// <summary>
/// Questions about a photo: which way is up, and what is on it. For the orientation the photo is sent
/// four times, turned each way, and the service picks the upright copy: models tell "which of these
/// looks right" much more reliably than "how many degrees is this turned". An answer other than
/// "already upright" is asked once more with the copies in another order and used only when both agree.
/// </summary>
public static class PhotoAssist
{
    /// <summary>Longest side of each image sent, pixels: enough to see the scene, cheap to send.</summary>
    public const int ImageSide = 512;

    /// <summary>
    /// JPEG quality of the turned copies: 512 pixels is one tile of the services' image pricing, as 384
    /// is, so the copies are larger (small signs readable) for the same cost, and squeezed a little more.
    /// </summary>
    private const int CopyQuality = 70;

    private static readonly int[] Turns = [0, 90, 180, 270];

    /// <summary>The order of the copies for the confirming question.</summary>
    private static readonly int[] ConfirmTurns = [180, 270, 0, 90];

    /// <summary>
    /// Answer budget for looking at a photo. It includes the thinking of a reasoning model: with too little,
    /// a hard photo (no clear "up") is now and then answered with nothing at all.
    /// </summary>
    private const int LookTokens = 1200;

    /// <summary>The budget when the first answer came back empty.</summary>
    private const int LookTokensAgain = 3000;

    public static async Task<PhotoReport> LookAsync(AssistClient client, Pix photo, bool orient, bool describe,
        string? languageCode, CancellationToken cancellationToken = default, int imageSide = ImageSide)
    {
        if (!orient && !describe)
            return new PhotoReport(null, null);

        Pix small = Shrink(photo, imageSide);
        string prompt = Prompt(orient, describe, LanguageName(languageCode));
        List<byte[]> images = orient ? Copies(small, Turns) : [Jpeg(small)];
        // The check of a turn (the copies in another order) is asked at the same time, not after the
        // first answer: a turn then takes the time of one question, not of two in a row.
        Task<string?>? check = orient
            ? client.AskAsync(Prompt(orient: true, describe: false, "English"), Copies(small, ConfirmTurns), 400, cancellationToken)
            : null;
        string? answer = await client.AskAsync(prompt, images, LookTokens, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(answer))   // a model that spent the answer thinking: once more
            answer = await client.AskAsync(prompt, images, LookTokensAgain, cancellationToken).ConfigureAwait(false);
        PhotoReport report = Parse(answer, orient, describe, Turns);
        if (report.Rotation is not (int turn and not 0))
        {
            // Not needed: let it finish on its own, its failure seen (not thrown on the finalizer thread).
            _ = check?.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            return report;
        }

        string? again = await check!.ConfigureAwait(false);
        int? confirmed = Parse(again, orient: true, describe: false, ConfirmTurns).Rotation;
        return confirmed == turn ? report : report with { Rotation = null };
    }

    private static List<byte[]> Copies(Pix small, int[] turns) =>
        turns.Select(t => FrameCodec.Encode(FrameCodec.Rotate(small, t), OutputFormat.Jpeg, CopyQuality)).ToList();

    internal static string Prompt(bool orient, bool describe, string language)
    {
        string fields;
        string rules = "";
        if (orient)
        {
            rules += "The 4 images are the same scanned photo turned 4 different ways (numbered 1 to 4 in the order given). " +
                     "Decide which one is upright, the way the photographer held the camera. " +
                     "First look for any text: signs, labels, screens, a single word, even part of a word or a few letters cut off at the edge. " +
                     "Look closely at small details; a small word or sign anywhere in the picture matters more than the overall look. " +
                     "Text is the strongest clue: " +
                     "in the upright copy it reads normally, left to right, not sideways or upside down. " +
                     "Without text, use people and buildings standing, sky and ceilings on top, the floor and ground below. " +
                     "Objects such as vehicles, rockets or furniture may lie in any direction; do not judge by them. " +
                     "If you cannot tell, use null. ";
        }

        if (describe)
        {
            rules += $"Write a short caption of what the photo shows, in {language}, at most 12 words, " +
                     "no \"photo of\" or \"image of\", no guesses about names. " +
                     "If it is a card or a document (an ID, a license, a receipt, a ticket), say what it is and add in " +
                     "parentheses 2 or 3 other words people would search it by, for example " +
                     "\"Massachusetts ID card (Mass ID, driver's license)\". " +
                     "Never write numbers of accounts, cards, documents, policies or IDs, street addresses, phone numbers, " +
                     "e-mail addresses or dates of birth. ";
        }

        fields = (orient, describe) switch
        {
            (true, true) => "{\"upright\": <1-4 or null>, \"caption\": \"...\"}",
            (true, false) => "{\"upright\": <1-4 or null>}",
            _ => "{\"caption\": \"...\"}",
        };
        return rules + "Answer with JSON only, exactly: " + fields;
    }

    /// <summary>Longest side of a document page sent to be described, pixels: enough to read its headings.</summary>
    public const int DocumentSide = 1280;

    /// <summary>
    /// A one-line description of a scanned document from its first page, for finding it later: what it is
    /// and from whom, the month and year when shown, then in parentheses a few words people would search
    /// it by. No numbers, addresses or dates of birth: the line is kept next to the file.
    /// </summary>
    public static async Task<string?> DescribeDocumentAsync(AssistClient client, Pix firstPage, string? languageCode,
        CancellationToken cancellationToken = default)
    {
        // Some models now and then spend the whole answer thinking and say nothing: asked once more.
        byte[] image = Jpeg(Shrink(firstPage, DocumentSide));
        string prompt = DocumentPrompt(LanguageName(languageCode));
        for (int attempt = 0; attempt < 2; attempt++)
        {
            string? answer = await client.AskAsync(prompt, [image], 800, cancellationToken).ConfigureAwait(false);
            if (Parse(answer, orient: false, describe: true).Description is { } caption)
                return caption;
        }

        return null;
    }

    internal static string DocumentPrompt(string language) =>
        "This is the first page of a scanned document. " +
        $"Write one line in {language} that tells what the document is and from whom, with the month and year " +
        "when the document shows them, at most 12 words; keep names of companies and agencies as written. " +
        "Then add in parentheses 2 to 4 other words or short names people would use to search for it " +
        "(the everyday name, an abbreviation, the kind of document). For example: " +
        "\"Massachusetts ID card (Mass ID, driver's license, identity card)\", " +
        "\"Electric bill, October 2026 (electricity, utility bill)\", " +
        "\"Algebra test, chapter 3, page 2 (math test, quiz)\". " +
        "Never write numbers of accounts, cards, documents, policies or IDs, street addresses, phone numbers, " +
        "e-mail addresses or dates of birth. " +
        "Answer with JSON only, exactly: {\"caption\": \"...\"}";

    /// <param name="turns">The turn of each copy, in the order they were sent.</param>
    internal static PhotoReport Parse(string? answer, bool orient, bool describe, int[]? turns = null)
    {
        turns ??= Turns;
        JsonObject? json = FindJson(answer);
        if (json is null)
            return new PhotoReport(null, null);

        int? rotation = null;
        if (orient && json["upright"] is JsonValue v && v.TryGetValue(out int n) && n is >= 1 and <= 4)
            rotation = turns[n - 1];
        else if (orient && json["upright"] is JsonValue s && s.TryGetValue(out string? text)
                 && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int m) && m is >= 1 and <= 4)
            rotation = turns[m - 1];

        string? caption = null;
        if (describe && json["caption"] is JsonValue c && c.TryGetValue(out string? t) && !string.IsNullOrWhiteSpace(t))
            caption = Capitalize(t.Trim().TrimEnd('.'));

        return new PhotoReport(rotation, caption);
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s[1..];

    /// <summary>The JSON object in an answer, tolerating code fences and words around it.</summary>
    internal static JsonObject? FindJson(string? answer)
    {
        if (string.IsNullOrEmpty(answer))
            return null;
        int start = answer.IndexOf('{'), end = answer.LastIndexOf('}');
        if (start < 0 || end <= start)
            return null;
        return AssistClient.ParseJson(answer[start..(end + 1)]) as JsonObject;
    }

    /// <summary>English name of a UI language for the prompt ("ru" → "Russian"); English when unknown.</summary>
    internal static string LanguageName(string? code)
    {
        if (string.IsNullOrEmpty(code))
            code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        try
        {
            CultureInfo culture = CultureInfo.GetCultureInfo(code);
            return culture.IsNeutralCulture ? culture.EnglishName : culture.Parent.EnglishName;
        }
        catch (CultureNotFoundException)
        {
            return "English";
        }
    }

    internal static Pix Shrink(Pix pix, int maxSide)
    {
        int side = Math.Max(pix.Width, pix.Height);
        if (side <= maxSide)
            return pix;
        float k = (float)maxSide / side;
        Pix source = pix.Depth == 1 ? pix.ConvertTo8(false) : pix;
        return source.ScaleAreaMap(k, k);
    }

    internal static byte[] Jpeg(Pix pix) => FrameCodec.Encode(pix, OutputFormat.Jpeg, 80);
}
