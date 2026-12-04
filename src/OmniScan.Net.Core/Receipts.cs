using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace OmniScan.Net.Core;

/// <summary>What was read on a store receipt; a field is null when it is not on the receipt or not sure.</summary>
/// <param name="Merchant">The store or company, as printed.</param>
/// <param name="Payment">How it was paid ("Visa", "cash", "EBT + Visa"); never a card number.</param>
/// <param name="Category">A word or two for the kind of spending, in the user's language.</param>
public sealed record ReceiptFields(string? Merchant, DateOnly? Date, decimal? Total, decimal? Tax, string? Currency,
    string? Payment, string? Category)
{
    /// <summary>The line for descript.ion: <c>Market Basket, 2026-12-03, 17.78 USD (groceries)</c>; null without a merchant.</summary>
    public string? Caption()
    {
        if (string.IsNullOrWhiteSpace(Merchant))
            return null;
        List<string> parts = [Merchant.Trim()];
        if (Date is { } date)
            parts.Add(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (Total is { } total)
            parts.Add(Amount(total) + (string.IsNullOrWhiteSpace(Currency) ? "" : " " + Currency.Trim()));
        string line = string.Join(", ", parts);
        return string.IsNullOrWhiteSpace(Category) ? line : $"{line} ({Category.Trim()})";
    }

    internal static string Amount(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>
/// <c>receipts.csv</c> in the scans folder: one row per receipt, for a spreadsheet or a budget program.
/// Comma-separated, numbers with a dot, dates as <c>yyyy-MM-dd</c>, UTF-8 with a byte order mark (which
/// Excel needs to show the letters right). A row that cannot be written because the file is open in
/// another program is kept and written before the next one.
/// </summary>
public static class ReceiptLog
{
    public const string FileName = "receipts.csv";

    internal const string Header = "Date,Merchant,Total,Tax,Currency,Payment,Category,File,Scanned";

    private static readonly object Gate = new();
    private static readonly List<(string Root, string Row)> Pending = [];

    /// <summary>
    /// Adds a row for <paramref name="file"/> (a path under <paramref name="root"/>, written relative to it).
    /// Returns false when the file is busy: the row then waits for the next call.
    /// </summary>
    public static bool Append(string root, string file, ReceiptFields fields, DateTime scanned)
    {
        string row = Row(root, file, fields, scanned);
        lock (Gate)
        {
            Pending.Add((root, row));
            string path = Path.Combine(root, FileName);
            List<string> rows = Pending.Where(p => string.Equals(p.Root, root, StringComparison.OrdinalIgnoreCase)).Select(p => p.Row).ToList();
            try
            {
                bool created = !File.Exists(path) || new FileInfo(path).Length == 0;
                using FileStream stream = new(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                using StreamWriter writer = new(stream, new UTF8Encoding(created));
                if (created)
                    writer.Write(Header + "\r\n");
                foreach (string r in rows)
                    writer.Write(r + "\r\n");
            }
            catch (IOException)
            {
                return false;
            }

            Pending.RemoveAll(p => string.Equals(p.Root, root, StringComparison.OrdinalIgnoreCase));
            return true;
        }
    }

    internal static string Row(string root, string file, ReceiptFields f, DateTime scanned)
    {
        string relative = Path.GetRelativePath(root, file);
        return string.Join(",",
            f.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
            Field(f.Merchant),
            f.Total is { } total ? ReceiptFields.Amount(total) : "",
            f.Tax is { } tax ? ReceiptFields.Amount(tax) : "",
            Field(f.Currency),
            Field(f.Payment),
            Field(f.Category),
            Field(relative),
            scanned.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
    }

    /// <summary>A text field: in quotes when it holds a comma, a quote or a line break (quotes doubled).</summary>
    internal static string Field(string? value)
    {
        string text = (value ?? "").Trim().Replace("\r", " ").Replace("\n", " ");
        return text.IndexOfAny([',', '"']) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>For tests: forgets the rows waiting for a busy file.</summary>
    internal static void ClearPending()
    {
        lock (Gate)
            Pending.Clear();
    }
}
