using System;
using System.IO;
using OmniScan.Net.Core;

namespace OmniScan.Net.Tests;

public sealed class CrashLogTests
{
    [Fact]
    public void Error_IsWrittenWithVersionAndStack_NewestLast()
    {
        using TempFolder temp = new();
        Exception first, second;
        try { throw new InvalidOperationException("first"); } catch (Exception e) { first = e; }
        try { throw new IOException("second"); } catch (Exception e) { second = e; }

        string? path = CrashLog.Write(temp.Path, first, "1.2.1", new DateTime(2026, 12, 5, 10, 0, 0));
        CrashLog.Write(temp.Path, second, "1.2.1", new DateTime(2026, 12, 5, 10, 1, 0));

        Assert.Equal(Path.Combine(temp.Path, CrashLog.FileName), path);
        string text = File.ReadAllText(path!);
        Assert.StartsWith("2026-12-05 10:00:00  OmniScan 1.2.1  ", text);
        Assert.Contains("System.InvalidOperationException: first", text);
        Assert.Contains(nameof(Error_IsWrittenWithVersionAndStack_NewestLast), text);
        Assert.True(text.IndexOf("first", StringComparison.Ordinal) < text.IndexOf("second", StringComparison.Ordinal));
    }
}
