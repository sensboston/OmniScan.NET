using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using OmniScan.Net.Core;

namespace OmniScan.Net.Scanning;

/// <summary>
/// The scan buttons on a scanner: OmniScan registered with Windows as the program a button starts.
/// Windows then runs <c>OmniScan.exe --scanner-button /StiDevice:… /StiEvent:…</c> for every press, whether
/// OmniScan is running or not; a copy already running gets the press from the new one.
/// Writing the registration needs administrator rights (Windows keeps it for all users, in HKLM): it is
/// done by a second copy of the program started with <see cref="RegisterArgument"/> through UAC.
/// </summary>
public static class ScannerButtons
{
    /// <summary>Given by Windows when a button was pressed.</summary>
    public const string PressedArgument = "--scanner-button";

    /// <summary>Starts a copy that only registers ("on") or unregisters ("off") and ends.</summary>
    public const string RegisterArgument = "--register-scanner-button";

    private const string ProgramName = "OmniScan";
    private const string Description = "Scan with OmniScan";
    private const string AnyDevice = "*";

    /// <summary>The scan button events of WIA (wiadef.h): "scan", "scan to print/fax/OCR/e-mail/film", more scan buttons.</summary>
    internal static readonly string[] ScanEvents =
    [
        "{A6C5A715-8C6E-11D2-977A-0000F87A926F}",   // WIA_EVENT_SCAN_IMAGE
        "{B441F425-8C6E-11D2-977A-0000F87A926F}",   // WIA_EVENT_SCAN_PRINT_IMAGE
        "{C00EB793-8C6E-11D2-977A-0000F87A926F}",   // WIA_EVENT_SCAN_FAX_IMAGE
        "{9D095B89-37D6-4877-AFED-62A297DC6DBE}",   // WIA_EVENT_SCAN_OCR_IMAGE
        "{C686DCEE-54F2-419E-9A27-2FC7F2E98F9E}",   // WIA_EVENT_SCAN_EMAIL_IMAGE
        "{9B2B662C-6185-438C-B68B-E39EE25E71CB}",   // WIA_EVENT_SCAN_FILM_IMAGE
        "{FC4767C1-C8B3-48A2-9CFA-2E90CB3D3590}",   // WIA_EVENT_SCAN_IMAGE2
        "{154E27BE-B617-4653-ACC5-0FD7BD4C65CE}",   // WIA_EVENT_SCAN_IMAGE3
        "{A65B704A-7F3C-4447-A75D-8A26DFCA1FDF}",   // WIA_EVENT_SCAN_IMAGE4
    ];

    /// <summary>Where Windows keeps the programs registered for device events (one subkey per event).</summary>
    private const string EventsKey = @"SYSTEM\CurrentControlSet\Control\StillImage\Events";

    /// <summary>The imaging devices class: each scanner's own key, with the events its driver reports.</summary>
    private const string DevicesKey = @"SYSTEM\CurrentControlSet\Control\Class\{6BDD1FC6-810F-11D0-BEC7-08002BE2092F}";

    /// <summary>Saved next to a device event's handler while OmniScan is the one it starts (restored when turned off).</summary>
    private const string PreviousHandler = "OmniScanPrevious";

    /// <summary>The command Windows runs for a press.</summary>
    public static string CommandFor(string exePath) => $"\"{exePath}\" {PressedArgument} /StiDevice:%1 /StiEvent:%2";

    /// <summary>OmniScan is registered for the scan buttons, by this program file (readable without rights).</summary>
    public static bool IsRegistered(string exePath) =>
        Registrations().Any(r => string.Equals(r.Command, CommandFor(exePath), StringComparison.OrdinalIgnoreCase));

    /// <summary>OmniScan is registered at all (perhaps from another folder).</summary>
    public static bool IsRegisteredAnywhere() => Registrations().Any();

    /// <summary>
    /// Registers this program for the scan buttons of every scanner and makes it the one they start;
    /// any older registration of OmniScan (another folder) goes. Needs administrator rights.
    /// </summary>
    public static void Register(string exePath)
    {
        Unregister();
        dynamic manager = DeviceManager();
        string icon = exePath + ",0";
        foreach (string id in ScanEvents)
            manager.RegisterPersistentEvent(CommandFor(exePath), ProgramName, Description, icon, id, AnyDevice);
        SetDeviceHandlers(own: true);
    }

    /// <summary>Removes every registration of OmniScan and gives the buttons back. Needs administrator rights.</summary>
    public static void Unregister()
    {
        dynamic? manager = null;
        foreach ((string eventId, string command, string icon, string description) in Registrations())
        {
            manager ??= DeviceManager();
            try
            {
                manager.UnregisterPersistentEvent(command, ProgramName, description, icon, eventId, AnyDevice);
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // Written by hand or by another version: removed below all the same.
            }
        }

        RemoveLeftovers();
        SetDeviceHandlers(own: false);
    }

    /// <summary>The device id Windows passes with a press ("/StiDevice:{…}\0001"), if any.</summary>
    public static string? DeviceOf(IEnumerable<string> args)
    {
        const string prefix = "/StiDevice:";
        string? arg = args.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        string? id = arg?[prefix.Length..].Trim('"');
        return string.IsNullOrEmpty(id) || id.Contains('%') ? null : id;
    }

    private static dynamic DeviceManager()
    {
        Type type = Type.GetTypeFromProgID("WIA.DeviceManager")
                    ?? throw new ScannerException(ScannerError.NotAvailable, "Windows Image Acquisition is not available.");
        return Activator.CreateInstance(type)!;
    }

    /// <summary>OmniScan's entries under the registered event programs.</summary>
    private static List<(string EventId, string Command, string Icon, string Description)> Registrations()
    {
        List<(string, string, string, string)> found = [];
        using RegistryKey? events = Registry.LocalMachine.OpenSubKey(EventsKey);
        if (events is null)
            return found;
        foreach (string eventName in events.GetSubKeyNames())
        {
            using RegistryKey? ev = events.OpenSubKey(eventName);
            if (ev is null)
                continue;
            string? eventId = ev.GetValue("GUID") as string;
            foreach (string handlerName in ev.GetSubKeyNames())
            {
                using RegistryKey? handler = ev.OpenSubKey(handlerName);
                if (handler?.GetValue("Name") as string != ProgramName || handler.GetValue("Cmdline") is not string command)
                    continue;
                found.Add((eventId ?? EventIdOf(eventName) ?? "", command,
                    handler.GetValue("Icon") as string ?? "", handler.GetValue("Desc") as string ?? Description));
            }
        }

        return found;
    }

    /// <summary>An event key named by its id (as Windows does for events without a name of their own).</summary>
    private static string? EventIdOf(string keyName) =>
        ScanEvents.FirstOrDefault(id => string.Equals(id, keyName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Entries the unregistering left (made by hand, or by a version with another description).</summary>
    private static void RemoveLeftovers()
    {
        using RegistryKey? events = Registry.LocalMachine.OpenSubKey(EventsKey, writable: true);
        if (events is null)
            return;
        foreach (string eventName in events.GetSubKeyNames())
        {
            using RegistryKey? ev = events.OpenSubKey(eventName, writable: true);
            if (ev is null)
                continue;
            foreach (string handlerName in ev.GetSubKeyNames())
            {
                bool ours;
                using (RegistryKey? handler = ev.OpenSubKey(handlerName))
                    ours = handler?.GetValue("Name") as string == ProgramName;
                if (ours)
                    ev.DeleteSubKeyTree(handlerName, throwOnMissingSubKey: false);
            }
        }
    }

    /// <summary>
    /// Each scanner's own choice of the program its buttons start (the "Events" page of its properties):
    /// set to OmniScan (the old choice kept beside it), or given back. Without this, a scanner whose
    /// own software is set there would go on starting that.
    /// </summary>
    private static void SetDeviceHandlers(bool own)
    {
        using RegistryKey? devices = Registry.LocalMachine.OpenSubKey(DevicesKey);
        if (devices is null)
            return;
        foreach (string deviceName in devices.GetSubKeyNames())
        {
            RegistryKey? events;
            try
            {
                events = devices.OpenSubKey(deviceName + @"\Events", writable: true);
            }
            catch (System.Security.SecurityException)
            {
                continue;   // "Properties" and the like
            }

            using (events)
            {
                if (events is null)
                    continue;
                foreach (string eventName in events.GetSubKeyNames())
                {
                    using RegistryKey? ev = events.OpenSubKey(eventName, writable: true);
                    if (ev?.GetValue("GUID") is not string id || EventIdOf(id) is null)
                        continue;
                    if (own)
                    {
                        if (ev.GetValue(PreviousHandler) is null)
                            ev.SetValue(PreviousHandler, ev.GetValue("LaunchApplications") as string ?? AnyDevice);
                        ev.SetValue("LaunchApplications", ProgramName);
                    }
                    else if (ev.GetValue(PreviousHandler) is string previous)
                    {
                        ev.SetValue("LaunchApplications", previous);
                        ev.DeleteValue(PreviousHandler, throwOnMissingValue: false);
                    }
                }
            }
        }
    }
}
