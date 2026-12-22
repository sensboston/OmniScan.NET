**What's new in 1.3.4**

- **Remove paper color** works on PDF pages, in Grayscale with any scanner and sets clean levels: pale
  print comes out black and clear. The option is now remembered.
- **Faint print** (dot-matrix invoices, carbon copies, faded receipts) is made darker.
- **With an OpenAI key**, faint print the program cannot make readable is redrawn sharp in the background;
  **AI result** on the preview switches back to the scan. See [Online services](https://github.com/sensboston/OmniScan.NET/blob/main/docs/ASSIST.md).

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
