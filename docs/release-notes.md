**What's new in 1.5.0**

- **Command line**: `OmniScan.exe /scan` scans at once, `/preview` makes a preview, also when OmniScan is
  already open (handy for a desktop shortcut). The Store version answers to `omniscan /scan`.
- **Processing switch**: off, the scan is saved as the scanner gives it, not cropped, straightened or
  otherwise changed; the checkboxes keep their state for when it is on again.
- **Straighten** is now **Straighten and turn upright**, which says what it does. It turns a book spread
  lying sideways, also with Crop margins on and with Latin text languages.
- **Crop empty margins** also cuts away a book's cover and shadow along the page, and the dark strip at the
  edge of the glass.
- **Separate photos**: cards put a few millimeters apart are cut one by one.
- Two cards lying close together are no longer taken for a sheet of stickers.

**Downloads**

Two downloads below — the same program, pick one:

| File | Size | Needs |
|---|---|---|
| **`OmniScan.exe`** | ~68 MB | nothing — the .NET runtime is inside. If unsure, take this one. |
| **`OmniScan-lite.exe`** | ~10 MB | the [.NET 10 Desktop Runtime (x64)](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe) installed once. Starts a bit faster. |

Both are single portable files: nothing to install, put the file in any folder and run it.
Settings are kept in `OmniScan.ini` next to it. If the runtime is missing, `OmniScan-lite.exe`
says so on start and offers the download page; installing the runtime once is enough for all
.NET 10 programs, and Windows Update keeps it patched.

The executables are not code-signed yet, so on first start Windows SmartScreen may say
"Windows protected your PC": click **More info** → **Run anyway**.

Requires Windows 10 (version 1809 or later) or Windows 11, 64-bit.

OmniScan is free and stays free. If you like it, see [Support](https://github.com/sensboston/OmniScan.NET#support) — donations go to a code-signing certificate.
