using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace OmniScan.Net.App;

/// <summary>
/// The keys for Scan and Preview, working while the window is active (never system-wide: nothing to
/// clash with other programs). Only keys that do nothing else in the window can be chosen: no Space
/// (it presses the focused button), no F1 (help by custom), no F10 (the window menu).
/// </summary>
public static class Shortcuts
{
    public const string None = "None";

    public static readonly IReadOnlyList<string> Choices =
        [None, "Enter", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F11", "F12"];

    /// <summary>The key a setting names; null for "None" or anything not offered.</summary>
    public static Key? Parse(string? name) =>
        name is not null && Choices.Contains(name, StringComparer.OrdinalIgnoreCase) && Enum.TryParse(name, true, out Key key)
            ? key : null;

    public static string Label(string name) => name == None ? Strings.KeyNone : name;
}
