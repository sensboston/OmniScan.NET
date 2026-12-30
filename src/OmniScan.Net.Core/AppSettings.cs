using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OmniScan.Net.Core;

/// <summary>Everything the user chose last time. Restored on start, saved on every change.</summary>
public sealed class AppSettings
{
    public static readonly int[] StandardDpi = [75, 150, 200, 300, 600, 1200];

    /// <summary>Backend-specific id of the last used device; null when none was chosen yet.</summary>
    public string? DeviceId { get; set; }

    public ScanSource Source { get; set; } = ScanSource.Flatbed;
    public int Dpi { get; set; } = 300;
    public ColorMode ColorMode { get; set; } = ColorMode.Color;
    public OutputFormat Format { get; set; } = OutputFormat.Jpeg;
    public const int MinJpegQuality = 50;
    public const int DefaultJpegQuality = 75;

    /// <summary>JPEG quality for JPEG files and for the gray and color images inside PDFs.</summary>
    public int JpegQuality { get; set; } = DefaultJpegQuality;
    public string RootFolder { get; set; } = DefaultRootFolder;

    /// <summary>
    /// Processing on (the switches below apply) or off: the scan saved as the scanner gave it, nothing
    /// found, cut, straightened or guessed. The switches keep their state while it is off.
    /// </summary>
    public bool Processing { get; set; } = true;

    public bool AutoCrop { get; set; } = true;
    public bool SplitPhotos { get; set; } = true;
    /// <summary>Straighten: deskew, and turn upright by the text when that is certain.</summary>
    public bool Deskew { get; set; } = true;

    /// <summary>Remove paper color: the paper of documents made white (photos are left as they are).</summary>
    public bool WhitePaper { get; set; }

    /// <summary>Enhance: auto contrast on everything saved (documents, photos, stickers).</summary>
    public bool Enhance { get; set; }

    /// <summary>Store receipts on the glass are saved under their own name (<c>rcpt_005.jpg</c>).</summary>
    public bool DetectReceipts { get; set; }

    /// <summary>Seconds before the next PDF page is scanned by itself; 0 turns it off.</summary>
    public int AutoContinueSeconds { get; set; } = 15;

    public bool ServerEnabled { get; set; }

    /// <summary>Look for a newer release on GitHub (at most once a day) and offer to install it.</summary>
    public bool CheckUpdates { get; set; } = true;

    /// <summary>The key that scans while the window is active ("Enter", "F2" and so on; "None": no key).</summary>
    public string ScanKey { get; set; } = "Enter";

    /// <summary>The key that makes a preview while the window is active (as in Far Manager, F3 views).</summary>
    public string PreviewKey { get; set; } = "F3";

    /// <summary>When the last look for a newer release was made (UTC).</summary>
    public DateTime? UpdateChecked { get; set; }

    /// <summary>A version the user said "no" to: not offered again (a later one is).</summary>
    public string? SkipVersion { get; set; }

    /// <summary>Runs (window sessions) in which something was saved; counted for the rating question.</summary>
    public int SavedRuns { get; set; }

    /// <summary>The rating question was shown (it is shown once).</summary>
    public bool RatingAsked { get; set; }

    public UiTheme Theme { get; set; } = UiTheme.Light;

    /// <summary>UI language code ("de", "uk", ...); null follows the Windows display language.</summary>
    public string? Language { get; set; }

    /// <summary>
    /// Fixed clockwise rotation (0/90/180/270) applied to every frame of a device before any processing,
    /// for scanners whose "top" is not where people put the top of the page. Keyed by device id.
    /// </summary>
    public Dictionary<string, int> DeviceRotation { get; set; } = [];

    /// <summary>Thread-safe: the scan server asks from its own threads. Locks <see cref="DeviceRotation"/>.</summary>
    public int GetRotation(string? deviceId)
    {
        if (deviceId is null)
            return 0;
        lock (DeviceRotation)
            return DeviceRotation.TryGetValue(deviceId, out int r) ? r : 0;
    }

    /// <summary>Thread-safe, see <see cref="GetRotation"/>.</summary>
    public void SetRotation(string deviceId, int degrees)
    {
        lock (DeviceRotation)
        {
            if (degrees == 0)
                DeviceRotation.Remove(deviceId);
            else
                DeviceRotation[deviceId] = degrees;
        }
    }

    public static bool IsValidRotation(int degrees) => degrees is 0 or 90 or 180 or 270;

    /// <summary>
    /// Access key of the online service that looks at the scans; null when none is entered.
    /// Kept encrypted for this Windows user in the file (<see cref="SecretText"/>).
    /// </summary>
    public string? AssistKey { get; set; }

    /// <summary>A model to use instead of the one chosen by the program (hand-edited only); null = choose.</summary>
    public string? AssistModel { get; set; }

    /// <summary>Turn saved photos upright.</summary>
    public bool AssistOrient { get; set; }

    /// <summary>Write a short description of each saved photo next to it (descript.ion and the file's comment).</summary>
    public bool AssistDescribe { get; set; }

    public WindowPlacement? Window { get; set; }

    /// <summary>
    /// Sections of the file this version does not know (written by a newer one), kept line by line and
    /// written back as they were: an older copy of the program must not wipe out a newer one's settings.
    /// </summary>
    public List<string> OtherSections { get; set; } = [];

    public static string DefaultRootFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Scans");

    /// <summary>Replaces out-of-range values (hand-edited or from an older version) with defaults.</summary>
    public void Normalize()
    {
        if (Dpi < 50 || Dpi > 4800)
            Dpi = 300;
        if (AutoContinueSeconds < 0 || AutoContinueSeconds > 120)
            AutoContinueSeconds = 15;
        if (JpegQuality < MinJpegQuality || JpegQuality > 100)
            JpegQuality = DefaultJpegQuality;
        if (string.IsNullOrWhiteSpace(RootFolder) || !Path.IsPathFullyQualified(RootFolder))
            RootFolder = DefaultRootFolder;
        if (!Enum.IsDefined(Source))
            Source = ScanSource.Flatbed;
        if (!Enum.IsDefined(ColorMode))
            ColorMode = ColorMode.Color;
        if (!Enum.IsDefined(Theme))
            Theme = UiTheme.Light;
        if (!Enum.IsDefined(Format))
            Format = OutputFormat.Jpeg;
        DeviceRotation ??= [];
        foreach (string id in DeviceRotation.Keys.ToArray())
        {
            if (!IsValidRotation(DeviceRotation[id]) || DeviceRotation[id] == 0)
                DeviceRotation.Remove(id);
        }

        if (SavedRuns < 0)
            SavedRuns = 0;
        if (Window is { } w && (w.Width < 200 || w.Height < 150 || double.IsNaN(w.Left) || double.IsNaN(w.Top)))
            Window = null;
    }
}

public sealed class WindowPlacement
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}
