using System;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using OmniScan.Net.Assist;
using OmniScan.Net.Core;

namespace OmniScan.Net.Tests;

[Collection("ReceiptLog")]
public sealed class ReceiptsTests
{
    private static readonly ReceiptFields MarketBasket =
        new("Market Basket", new DateOnly(2026, 12, 3), 17.78m, null, "USD", "Visa", "groceries");

    [Fact]
    public void Caption_HasStoreDateTotalAndCategory()
    {
        Assert.Equal("Market Basket, 2026-12-03, 17.78 USD (groceries)", MarketBasket.Caption());
        Assert.Equal("Shell", new ReceiptFields("Shell", null, null, null, null, null, null).Caption());
        Assert.Null((MarketBasket with { Merchant = " " }).Caption());
    }

    [Fact]
    public void Log_StartsWithHeader_AndAddsRows_PathsRelativeToTheRoot()
    {
        ReceiptLog.ClearPending();
        using TempFolder temp = new();
        string day = Path.Combine(temp.Path, "2026-12-04");
        DateTime scanned = new(2026, 12, 4, 15, 20, 0);

        Assert.True(ReceiptLog.Append(temp.Path, Path.Combine(day, "rcpt_008.jpg"), MarketBasket, scanned));
        Assert.True(ReceiptLog.Append(temp.Path, Path.Combine(day, "rcpt_009.jpg"),
            new ReceiptFields("Fireman's Fuel, Inc.", new DateOnly(2026, 12, 4), 703.5m, 0m, "USD", null, "home \"heating\""), scanned));

        byte[] data = File.ReadAllBytes(Path.Combine(temp.Path, ReceiptLog.FileName));
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, data[..3]);
        string[] lines = Encoding.UTF8.GetString(data, 3, data.Length - 3).Split("\r\n");
        Assert.Equal(
        [
            ReceiptLog.Header,
            @"2026-12-03,Market Basket,17.78,,USD,Visa,groceries,2026-12-04\rcpt_008.jpg,2026-12-04 15:20",
            @"2026-12-04,""Fireman's Fuel, Inc."",703.50,0.00,USD,,""home """"heating"""""",2026-12-04\rcpt_009.jpg,2026-12-04 15:20",
            "",
        ], lines);
    }

    [Fact]
    public void Log_FileOpenElsewhere_RowWaitsForTheNextOne()
    {
        ReceiptLog.ClearPending();
        using TempFolder temp = new();
        string path = Path.Combine(temp.Path, ReceiptLog.FileName);
        DateTime scanned = new(2026, 12, 4, 15, 20, 0);
        ReceiptLog.Append(temp.Path, Path.Combine(temp.Path, "rcpt_001.jpg"), MarketBasket, scanned);

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.False(ReceiptLog.Append(temp.Path, Path.Combine(temp.Path, "rcpt_002.jpg"), MarketBasket, scanned));
        Assert.True(ReceiptLog.Append(temp.Path, Path.Combine(temp.Path, "rcpt_003.jpg"), MarketBasket, scanned));

        string text = File.ReadAllText(path);
        Assert.Equal(1, Count(text, ReceiptLog.Header));
        Assert.Contains("rcpt_002.jpg", text);
        Assert.True(text.IndexOf("rcpt_002.jpg", StringComparison.Ordinal) < text.IndexOf("rcpt_003.jpg", StringComparison.Ordinal));
    }

    private static int Count(string text, string part) => (text.Length - text.Replace(part, "").Length) / part.Length;

    [Fact]
    public void Answer_IsParsed_NumbersAlsoAsText()
    {
        JsonObject json = (JsonObject)JsonNode.Parse(
            "{\"merchant\": \"Market Basket\", \"date\": \"2026-12-03\", \"total\": \"$1,017.78\", \"tax\": \"0,25\", " +
            "\"currency\": \"usd\", \"payment\": \"EBT + Visa\", \"category\": \"groceries\"}")!;

        ReceiptFields? fields = ReceiptAssist.Parse(json);

        Assert.Equal(new ReceiptFields("Market Basket", new DateOnly(2026, 12, 3), 1017.78m, 0.25m, "USD", "EBT + Visa", "groceries"), fields);
    }

    [Theory]
    [InlineData("{\"merchant\": null}")]
    [InlineData("{\"merchant\": \"null\", \"total\": 5}")]
    public void NotAReceipt_GivesNothing(string answer) =>
        Assert.Null(ReceiptAssist.Parse((JsonObject)JsonNode.Parse(answer)!));

    [Fact]
    public void Answer_BadDateAndCurrency_AreLeftOut()
    {
        JsonObject json = (JsonObject)JsonNode.Parse(
            "{\"merchant\": \"Shell\", \"date\": \"12/03/26\", \"total\": 33.35, \"currency\": \"$\"}")!;

        ReceiptFields? fields = ReceiptAssist.Parse(json);

        Assert.Equal(new ReceiptFields("Shell", null, 33.35m, null, null, null, null), fields);
    }
}
