**What's new in 1.3.7**

- **Keys**: Enter scans, F3 shows a preview (both can be changed in Settings), Esc stops a scan under way.
- **Stickers** switched on after a scan was saved cuts the same scan into stickers, without scanning again;
  a sheet of stickers is offered as stickers too.
- **Scanner button** — in Settings: a scan button on the scanner starts OmniScan and scans
  (scanners whose driver reports its buttons to Windows; off by default).
- **Stickers** (PNG) cut a sheet of stickers into its stickers, each along its outline.
- **Zoom on the preview**: the mouse wheel zooms, the middle button moves the picture, a double click
  shows it whole.
- **Enhance** — a new checkbox: clear contrast for documents, photos and stickers. **Remove paper color**
  keeps stamps and colored marks in their colors.
- **Which way up** is decided by reading the page for Cyrillic, Greek and Asian text (Windows 10 and 11).
- **Straighten** fixes pages laid up to 15 degrees off; a crooked colored receipt still gets white paper.
- **Separate photos**: frames fit photos lying close together or against the glass edge, in the preview too.
- **Turning photos** with an online service is faster.
- The preview follows the Color list and the checkboxes at once; the selected tab in Settings stands out.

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
