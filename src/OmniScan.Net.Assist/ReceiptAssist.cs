using System;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Leptonica;
using OmniScan.Net.Core;

namespace OmniScan.Net.Assist;

/// <summary>Reads a store receipt (or a paid bill like one): the store, date, total, tax, payment and a category.</summary>
public static class ReceiptAssist
{
    /// <summary>
    /// Longest side of the receipt sent, pixels: a receipt is long and narrow, and its print is small,
    /// so it gets more than a document page does.
    /// </summary>
    public const int ImageSide = 2000;

    /// <summary>
    /// Null when the service could not read it as a receipt. Everything is in the language of the receipt,
    /// the category too: it is a record of the purchase, not a caption for the user.
    /// </summary>
    public static async Task<ReceiptFields?> ReadAsync(AssistClient client, Pix receipt, CancellationToken cancellationToken = default)
    {
        byte[] image = PhotoAssist.Jpeg(PhotoAssist.Shrink(receipt, ImageSide));
        string prompt = Prompt();
        // Some models now and then spend the whole answer thinking and say nothing: asked once more.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            string? answer = await client.AskAsync(prompt, [image], 1500, cancellationToken).ConfigureAwait(false);
            if (PhotoAssist.FindJson(answer) is { } json)
                return Parse(json);
        }

        return null;
    }

    internal static string Prompt() =>
        "This is a scanned store receipt or a paid bill. Read it and answer with JSON only, exactly: " +
        "{\"merchant\": \"...\", \"date\": \"YYYY-MM-DD\", \"total\": 0.00, \"tax\": 0.00, \"currency\": \"...\", " +
        "\"payment\": \"...\", \"category\": \"...\"}. " +
        "merchant: the store or company name as printed, short, without the address. " +
        "date: the date of the purchase or of the bill. " +
        "total: the amount paid in the end (with tax), a number. tax: all tax together, a number. " +
        "currency: the ISO code (USD, EUR, ...), from the receipt or the country of the store. " +
        "payment: how it was paid in one or two words (cash, Visa, Mastercard, debit card, EBT, check); " +
        "several ways joined with \" + \"; never card or account numbers. " +
        "category: one or two words for the kind of spending (groceries, fuel, restaurant, pharmacy, " +
        "home heating, car repair, ...), in the language the receipt is printed in; do not translate. " +
        "Use null for anything not on the receipt. If it is not a receipt or a bill, answer {\"merchant\": null}.";

    internal static ReceiptFields? Parse(JsonObject json)
    {
        string? merchant = Text(json["merchant"]);
        if (merchant is null)
            return null;
        DateOnly? date = Text(json["date"]) is { } d
                         && DateOnly.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsed)
            ? parsed
            : null;
        string? currency = Text(json["currency"]) is { } c && c.Length == 3 && c.All(char.IsAsciiLetter) ? c.ToUpperInvariant() : null;
        return new ReceiptFields(merchant, date, Number(json["total"]), Number(json["tax"]), currency,
            Text(json["payment"]), Text(json["category"]));
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue(out string? s) && !string.IsNullOrWhiteSpace(s)
        && !s.Equals("null", StringComparison.OrdinalIgnoreCase)
            ? s.Trim()
            : null;

    /// <summary>A number, or a number written as text ("$17.78", "17,78").</summary>
    private static decimal? Number(JsonNode? node)
    {
        if (node is not JsonValue v)
            return null;
        if (v.TryGetValue(out decimal d))
            return d;
        if (v.TryGetValue(out double x))
            return (decimal)x;
        if (!v.TryGetValue(out string? s))
            return null;
        string digits = new(s.Where(ch => char.IsAsciiDigit(ch) || ch is '.' or ',' or '-').ToArray());
        // "1,234.56" or "17,78": the last mark is the decimal one.
        int mark = digits.LastIndexOfAny(['.', ',']);
        if (mark >= 0 && digits.Length - mark - 1 is 1 or 2)
            digits = digits[..mark].Replace(".", "").Replace(",", "") + "." + digits[(mark + 1)..];
        else
            digits = digits.Replace(",", "");
        return decimal.TryParse(digits, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal n) ? n : null;
    }
}
