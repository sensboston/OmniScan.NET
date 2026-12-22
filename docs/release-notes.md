**What's new in 1.3.4**

- **Remove paper color sets the levels as auto levels do**: the darkest print becomes black and a pale
  print (a light toner) comes out as clear as after auto levels in a photo editor, light strokes kept.
- **Remove paper color is remembered** between runs, for all formats (photos are recognized and left alone).

**What's new in 1.3.3**

- **Remove paper color sets the levels of a pale print**: the darkest print of a light toner or a pale
  copy becomes black, as auto levels do, so the text is clear, not washed out. Usual dark print is as before.
- In Grayscale a colored stamp or signature is as light as the paper and can fade with it: scan documents
  with stamps in Color.

**What's new in 1.3.2**

- **Remove paper color no longer blackens text of a light toner in patches**: print that reads by itself
  (a light toner, a gray font) is left as it is; only faint print is made darker.

**What's new in 1.3.1**

- **Remove paper color works in Grayscale with scanners that send gray with a palette** (for example
  Canon CanoScan): the paper of such scans stayed gray. Black and white scans are not affected.

**What's new in 1.3.0**

- **Remove paper color works in PDFs again**, also for a sheet smaller than the glass: the paper's
  color is now taken from the sheet itself, not from the white lid around it.
- **Faint print is made darker** when the paper is made white — a worn dot-matrix invoice, a carbon
  copy, a faded receipt — in the preview too. Even tints, colored panels, the rules of forms and what
  shows through from the back stay as they are.
- **With an OpenAI key, faint print the program cannot make readable is redrawn sharp** by OpenAI's
  image model, in the background, for PDF pages. Numbers the check does not confirm digit for digit
  are shown as scanned; **AI result** on the preview switches back to the page as OmniScan made it.
  Only such rare pages are sent; see [Online services](https://github.com/sensboston/OmniScan.NET/blob/main/docs/ASSIST.md).
- Switching **Remove paper color** right after saving a PDF now redoes that PDF.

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
