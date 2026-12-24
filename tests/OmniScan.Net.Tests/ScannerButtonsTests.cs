using System.Linq;
using OmniScan.Net.Scanning;

namespace OmniScan.Net.Tests;

public sealed class ScannerButtonsTests
{
    [Fact]
    public void DeviceOf_TakesTheIdWindowsPasses()
    {
        string[] args = [ScannerButtons.PressedArgument, @"/StiDevice:{6BDD1FC6-810F-11D0-BEC7-08002BE2092F}\0003",
            "/StiEvent:{A6C5A715-8C6E-11D2-977A-0000F87A926F}"];

        Assert.Equal(@"{6BDD1FC6-810F-11D0-BEC7-08002BE2092F}\0003", ScannerButtons.DeviceOf(args));
    }

    [Fact]
    public void DeviceOf_NoIdOrPlaceholder_IsNull()
    {
        Assert.Null(ScannerButtons.DeviceOf([ScannerButtons.PressedArgument]));
        Assert.Null(ScannerButtons.DeviceOf([ScannerButtons.PressedArgument, "/StiDevice:%1", "/StiEvent:%2"]));
    }

    [Fact]
    public void CommandFor_QuotesThePathAndAsksForTheDevice()
    {
        string command = ScannerButtons.CommandFor(@"C:\Program Files\OmniScan\OmniScan.exe");

        Assert.StartsWith("\"C:\\Program Files\\OmniScan\\OmniScan.exe\" " + ScannerButtons.PressedArgument, command);
        Assert.Contains("/StiDevice:%1", command);
    }

    [Fact]
    public void ScanEvents_AreDistinctIds()
    {
        Assert.Equal(ScannerButtons.ScanEvents.Length, ScannerButtons.ScanEvents.Distinct().Count());
        Assert.All(ScannerButtons.ScanEvents, id => Assert.True(System.Guid.TryParse(id, out _)));
    }
}
