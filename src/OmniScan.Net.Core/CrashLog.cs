using System;
using System.Globalization;
using System.IO;

namespace OmniScan.Net.Core;

/// <summary>
/// An error nobody expected, written down before the program ends: next to the settings file, so that a
/// user can send it. The newest error is added at the end; an old long file starts over.
/// </summary>
public static class CrashLog
{
    public const string FileName = "OmniScan-errors.log";

    private const long MaxLength = 1 << 20;

    /// <summary>Writes the error into <paramref name="folder"/>; returns the file, or null when it could not be written.</summary>
    public static string? Write(string folder, Exception error, string version, DateTime time)
    {
        string path = Path.Combine(folder, FileName);
        try
        {
            Directory.CreateDirectory(folder);
            if (File.Exists(path) && new FileInfo(path).Length > MaxLength)
                File.Delete(path);
            string entry =
                $"{time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}  OmniScan {version}  " +
                $"{Environment.OSVersion.VersionString}, {(Environment.Is64BitProcess ? "x64" : "x86")}\r\n" +
                error.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n\r\n";
            File.AppendAllText(path, entry);
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
