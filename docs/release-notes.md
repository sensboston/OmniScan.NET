**What's new in 1.2.1**

- **ID cards and other cards full of text** are no longer taken for store receipts: a receipt is long
  and narrow and printed in black on one-colored paper. A card alone on the glass is cut along its
  edges, without a white margin around it.
- **Saving to PDF** no longer closes the program on systems without Windows text recognition.
- **An unexpected error** is now shown, and its details are written to `OmniScan-errors.log` next to
  `OmniScan.ini`, so that it can be reported.

For what came in 1.2.0 (store receipts, TIFF, and more) see the
[1.2.0 release](https://github.com/sensboston/OmniScan.NET/releases/tag/v1.2.0).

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
