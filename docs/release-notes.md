**What's new in 1.2.0**

- **Store receipts.** Tick **Detect store receipts** in **Settings → Scanning**: each receipt on the
  glass is saved on its own as `rcpt_005.jpg`, numbered together with the scans, while a business card
  next to it stays a picture. With an API key (see [Online services](https://sensboston.github.io/OmniScan.NET/ASSIST.html))
  the store, date, total, tax, payment and a category are read too, in the language of the receipt:
  into `descript.ion` (`Market Basket, 2026-12-03, 17.78 USD (groceries)`) and into a `receipts.csv`
  next to the receipts, for Excel or Google Sheets.
- **TIFF**: lossless, LZW compressed; black & white scans in G4, which is far smaller.
- **"Looks like photos"**: when PDF is chosen and the scan shows photos, a card offers to save them as
  pictures instead (JPEG, or the picture format chosen last), one file per photo.
- **Receipts, cards and photos laid close together** are cut out one by one; before, a card next to a
  receipt could make both one "document".
- **Buttons drawn instead of taken from a symbol font**, so they show on systems without the Windows 10
  icon fonts; there OmniScan uses the classic look.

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
