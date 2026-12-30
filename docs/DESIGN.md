# OmniScan — Design

OmniScan is a small, fast Windows desktop app for scanning documents and photos.
It is a single-window tool that starts instantly, remembers everything, and post-processes
every scan automatically. It ships as one portable executable with settings in an INI file
next to it.

It also shares a USB scanner over the home network: one PC with the scanner runs OmniScan
as a server (tray icon, starts with Windows), and OmniScan on any other PC in the LAN
sees that scanner in its device list and uses it exactly like a local one.

- Platform: Windows 10/11 only, `net10.0-windows`, WPF.
- Assembly name: `OmniScan`, root namespace: `OmniScan.Net`.
- Image processing: fully managed ([Leptonica.Managed](https://github.com/sensboston/Leptonica.Managed)),
  no native imaging DLLs.

---

## 1. Principles

1. **Responsive start.** The main window appears without waiting for scanners, drivers or
   the network. Device enumeration and server discovery run in the background after the
   window is shown; the device list fills in as results arrive.
2. **One screen.** Every control needed for a scan is on the main window. No wizards,
   no start pages, no modal dialogs in the normal flow.
3. **Remember everything.** Device, DPI, color mode, source, output format, root folder,
   processing flags and window placement are restored on the next start (`OmniScan.ini` next to
   the executable, or `%AppData%\OmniScan` when that folder is read-only).
4. **Managed imaging, in memory.** Crop, deskew, rotation, segmentation and encoding run
   in-process on managed code, without temporary files.
5. **Simple and transparent.** No background services besides the optional tray server,
   no telemetry, no auto-updater, no DI containers, no custom protocols where plain HTTP
   does the job, and nothing the user has to configure to make the network part work.

---

## 2. Scanning backends (`IScannerBackend`)

Only current, widely supported Windows interfaces:

| Backend | Purpose |
|---|---|
| **WIA 2.0** | Locally attached (USB) scanners through their WIA driver. Primary backend. |
| **Remote** | A scanner shared by another OmniScan instance in the LAN (see §7). |
| **eSCL (AirScan)** | Planned: network scanners that speak eSCL over HTTP. |

Not supported: TWAIN, SANE, ISIS.

Common capabilities exposed by every backend: flatbed / ADF (where present), DPI,
color mode (Color / Grayscale / Black & White), scan area, preview scan.

---

## 3. Saving

- The user chooses a root folder (default `Pictures\Scans`).
- Each save goes into a per-day subfolder `YYYY-MM-DD`, created on demand.
- File names are `scan_001.png`, `scan_002.jpg`, `scan_003.pdf` … One counter runs through all
  formats (one number is one scan, and sorting by name follows the order of scanning); it continues
  after the highest number in that folder, and existing files are never overwritten. The check and the file
  creation are atomic (`FileMode.CreateNew` with retry), so several photos cut from one
  scan, or a local and a remote scan finishing at once, never collide.
- Store receipts (see below) are named `rcpt_004.jpg` and take their number from the same counter:
  `scan_003.jpg`, `rcpt_004.jpg`, `scan_005.pdf`.
- The date of the folder is taken when the scan (or a multi-page session) starts.
- Output formats: PNG, JPEG, TIFF (lossless: LZW, G4 for black & white), PDF (single or multi-page).

---

## 4. Processing pipeline

Each acquired frame goes through a configurable chain of stages
(`IProcessingStage`, each can be toggled on the main window):

1. **Bed analysis** — the lid surface is modelled and subtracted, so items are found by
   their content, not by the shadow at the glass edge.
2. **Crop margins** — remove the empty glass/lid area around the document or photo.
   A document also loses the dark bands along its edges where paper does not reach them: a book's cover
   and the shadow of its thickness, the dark strip at the edge of the glass (up to 12% of a side, and only
   where paper begins within that, so a colored card or a dark sheet is kept whole).
3. **Separate photos** — if several photos lie on the glass and their outlines separate
   with confidence, each is cut out and saved as its own file. If the confidence
   threshold is not met, the whole sheet is saved as is — a wrong cut is worse than no cut.
   The detected frames are shown on the preview and can be moved, resized, added or removed.
   Cards put closer than the grouping gap (5 mm) show as one thing; looked at finer, it falls apart into
   solid card-sized pieces that fill it nearly whole, and each is cut on its own (a page falls apart into words).
4. **Straighten and turn upright** — skew correction plus page orientation (0/90/180/270) for text pages. Lines of
   text are counted both ways, so a book spread lying sideways is a page, not a photo of its cover.
   When the letter shapes cannot tell which way up a page is (a yellowed spread, two languages on it),
   the page is read in the four turns by the text recognition of Windows.
5. **Turn scans upside down** — a per-scanner option for devices whose frames come out
   rotated by 180 degrees when a page is placed the usual way.
6. **Encode** — PNG / JPEG / TIFF / PDF. Every result can still be rotated or deleted in the strip
   below the preview.

**Processing switch.** A switch in the Processing heading turns all of the stages above off at once
(except the per-scanner 180-degree turn, which only undoes how the device delivers frames): the scan
is saved as the scanner gave it, and no hint is offered. The checkboxes keep their state, grayed, and
come back as they were. Switching applies at once to the preview, the PDF pages so far or the last
scan saved, like the checkboxes.

**Document hint.** When an image format is chosen and a preview or scan is clearly a document
(a sheet with many lines of text, whatever its colors), a bar over the preview offers PDF. Accepting
it continues as a multi-page PDF: after a preview the sheet is scanned as page 1, after a saved scan
that scan becomes page 1 instead of the image file.
Photos standing apart on the glass never count as a document, and an unclear case gets no hint.
The hint is shown at most once per run.

**Photos hint**, the reverse: when PDF is chosen and a preview or the first page of a new PDF shows
photos or cards (and nothing that reads as a page: a sheet on colored paper is a solid "photo" to the
layout, but as large as a page), the bar offers the image format chosen last (JPEG by default). After
a preview the frames are shown for the scan; after the first page, that page is dropped and the same
scan is saved as pictures, one file per photo. Declined, the page card follows as usual. Once per run.

**Colored paper** ("Remove paper color", a checkbox kept between runs, disabled for black & white): sheets and PDF
pages printed on colored paper get a white background. A flatbed lights the sheet evenly, so the paper
has one color all over: it is found once (the most common light color of the sheet) and every pixel is
taken relative to it, then set like a copier does (near the paper: white, the rest stretched; the black
level follows the darkest print of the sheet, as auto levels do, and a pale print gets straight levels with
white only near the paper, so a light toner comes out black and its light strokes stay). Unlike a
background estimated piece by piece, this keeps large tinted panels (a heading on a dark band). On
clearly colored paper the result is gray: under yellow paper blue and black print look the same, so
its colors cannot be told, and the channels are mixed in the measure the paper reflects them; paper
that is only tinted keeps the colors of the print. A whole colored sheet that the layout takes for a
photo is recognized by its paper (half of it or more one even color). Photos and stickers are left
alone. The switch works on what is on screen right away: the preview, the PDF pages (each keeps the
page as scanned), and the files of the last scan (made again from it, kept in memory).

The paper color of a whole bed (a PDF page, the preview) is taken inside the content area found by
the bed analysis, never over the white lid around a smaller sheet. **Faint print** is darkened in the
same pass (`FaintPrint`): darkness is measured against the local background (the lightest level
nearby), and a mark is darkened only when it is part of a group of dots with one clearly dark dot,
away from strong print, in a sparse area, and not on a straight run of 0.3" or more (the rules of a
form). Print that reads by itself (its darkest dot clearly visible: a light toner) is darkened less
and less and then not at all, gradually, so that letters do not come out black and gray in patches. Below 150 dpi (the preview, whose frames are sampled, not averaged) a soft stretch is used
instead. The pass also reports where it darkened marks, as a coarse map.

**Stickers** (PNG only, a checkbox that is off at every start). Each picture that is not a rectangle
is cut along its outline with a white border, onto a transparent background. A sticker's own white
border can hardly be told from the white lid (a few levels apart, and the lid is shaded along the
sticker's edge), while the colored picture stands out clearly; so the outline is found around the
picture (thin light neutral gray, the cut edge of the sticker's border, does not count; wider light
gray areas, such as a silvery object on a photo, do) and a plain white
border of a fixed width (about 1.5 mm) is drawn anew around it. The dark band along the edges of the
glass is whitened before looking, so a sticker lying close to it does not take it in. Photos and cards stay rectangles:
they fill their frame, or run along its sides, or lift the lid (a gray lid around them). Pictures
the layout keeps together as one sheet are taken one by one when each of them is solid. When two or
more stickers lie on the glass in an image format (a sheet of them counts when each is small on it, not
two cards put close together), a hint like the document hint offers the mode;
the preview then shows each sticker's outline instead of its frame. Stickers are not sent to the
online services: they are kept as they lie.

**Solid documents.** A card or a colored bill full of text (an ID card lying straight, a bill on
colored paper) is a document, but its edges show: it is cut along them and turned straight, without the
margin a white sheet gets. Not when it touches the edge of the glass, where what shows may end before the
paper does: then it gets the sheet's margin.

**Receipts** (one checkbox in the settings, "Detect store receipts", off by default; no mode of its
own). A receipt is a slip: a strip of text 1.2 to 4.5 inches wide (57 or 80 mm thermal paper, a delivery
ticket) and at least 3 inches long, measured along its own turn, with at least 8 lines of text. A receipt
is also long (at least twice its width; real ones 2.7 to 3.8) and printed in black or gray on white or
one-colored paper: at most 15% of its print is more colorful than its own paper (the edges of black letters
on pink paper are not). An ID card is a slip full of text too, but 1.6 times longer than wide and colorful
(30% of its print). A page is wider, a note or a label shorter, a business card is a solid picture to the
layout. The white paper of a receipt hardly shows on the white lid, so the slip is its column of text.
Receipts and cards are laid out
close together, so a photo or a card never joins a slip as "a picture on the sheet" (it does join a page:
an ID card on a letter); this holds with the setting off too, and the receipts are then plain pictures,
one file each. With the setting on they are saved under their own name. Frames adjusted on the preview
are checked again on the full scan: the small print of a crumpled receipt does not read at 75 dpi.
With a key for an online service each receipt is also read: the store, date, total, tax, currency, how it
was paid (never a card number) and a category, all in the language of the receipt (not translated). The line
`Market Basket, 2026-12-03, 17.78 USD (groceries)` goes to descript.ion (and into a JPEG's comment), and
a row to `receipts.csv` next to the receipts, in the day folder, with the receipt's file name:
comma-separated, numbers with a dot, ISO dates, UTF-8 with a byte order mark for Excel. When the file is
open in another program (Excel locks it), the row waits in memory and is written before the next
receipt's saved into the same folder. No other setting: receipts found and a key entered is enough.

The pipeline always runs on the machine where the user sits (the client), including for
remote scanners: the server only acquires and returns the raw frame (lossless).
This keeps a single place for processing settings and keeps the server trivial.

---

## 5. Multi-page PDF

- Selecting the PDF format starts a session on the first scan.
- After each page a card shows the new page and counts down to the next scan
  (adjustable, 10 s by default): **Scan now** (`Enter`), **Save PDF** (`Ctrl+S`), **Stop** (`Esc`).
- Pages appear in the strip; a marker sets where the next page goes, and any page can be
  rescanned in place, rotated or removed.
- A page that is nearly blank is skipped (the user can keep it).
- The session can also be appended to the last saved PDF.

### Pages turned upright by reading them

Each page is read by the text recognition built into Windows (`Windows.Media.Ocr`, on the computer,
nothing is sent anywhere) as soon as it is added, in the background, to tell which way up it is when
its letter shapes did not (tables, figures, sparse text): text read upside down or sideways comes out
as garbage without the short common words every text has, so the page is read turned over (and
sideways) too, and the clearly better reading wins. The page then turns itself in the strip.

Windows 7 and 8 have no such recognizer and are not asked for one (reaching for the missing types can
end the program instead of failing): there the letter shapes alone decide.

The recognized text is **not** put into the PDF. An invisible text layer was tried and dropped: viewers
such as Chrome recognize the text of a scanned page themselves, on the computer, and better than the
Windows recognizer (minus signs, absolute values, the parts of fractions), but only when the file has
no text of its own.

- **Languages.** A recognizer reads one language, and Windows has those of its installed language packs.
  A language written in Latin letters (German, French) is read by its own recognizer alone. For another
  script (Russian, Greek) the page is read twice, in that language and in English: on a page mostly in
  that script each line is taken from the reading that has mostly such letters, otherwise from the
  English one (a Russian letter with an English address); a page mostly in Latin letters is English, and
  the few look-alike letters of the other reading (Cyrillic "Раде" for "Page") are ignored. Without a
  recognizer for the language, the page is saved without text, as before.
- **PDF writer.** Pages are written by our own small writer, the image compressed as Leptonica does for
  its PDFs (G4 for black and white, JPEG for gray and color). It can also draw words in invisible mode
  with a generated glyphless TrueType font (Unicode through Identity-H and a ToUnicode map); that is
  kept for a better recognizer, unused for now.

---

## 6. Settings dialog

Rarely changed options live in a separate dialog (gear button next to the scanner list):

- UI language: "same as Windows" or any of the bundled translations (Localization/*.json,
  English fallback for missing keys);
- theme: light (default) or dark. The Fluent theme draws check marks and arrows with Segoe Fluent
  Icons or Segoe MDL2 Assets, fonts that came with Windows 10; before that (Windows 7 and 8, not
  supported but working) the classic look is used, light only. Button icons are drawn paths, not glyphs;
- JPEG quality (50–100, default 75), also used for gray and color images inside PDFs;
- turn scans upside down, per scanner;
- auto-continue delay for multi-page PDF;
- sharing scanners on the network (server role, below);
- the online services tab: API key, turning photos upright, describing photos and PDFs (section 9).

---

## 7. Scanner sharing in the LAN

One executable, two roles that can be active at the same time:

- **Server role** (option in the settings dialog; autostart passes `--server`): a tray icon, no main window.
  Enabling it registers autostart at logon (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`,
  `OmniScan.exe --server`); disabling removes it. Closing the main window then only hides it.
- **Client role**: the normal main window. Remote scanners appear in the same device list
  as local ones, marked with the host name.

**Single instance per user.** Starting `OmniScan.exe` while it already runs brings the existing
window forward (named mutex + event), so the scanner is never driven by two processes.

**Command line.** `/scan` and `/preview` (also with `-` or `--`) scan or preview once a scanner is
found; started while OmniScan runs, the second process sets a named event for the first one and
leaves. The Store package has the execution alias `omniscan.exe`.

**Discovery.** UDP broadcast on port 18524: the client sends a probe, servers answer with
host name, HTTP port and their device list.

**Transport.** Plain HTTP/1.1 on port 18523, served by a small built-in server
(one request per connection, strict limits and timeouts):

| Request | Meaning |
|---|---|
| `GET /api/v1/info` | host name and shared devices |
| `GET /api/v1/capabilities?deviceId=` | resolutions, color modes, sources, bed size |
| `POST /api/v1/scan` | scan parameters (JSON) → raw lossless frame, gzip-compressed |
| `POST /api/v1/rotation` | set the per-scanner "upside down" option on the server |
| `POST /api/v1/release` | ask the person at the server to let the scanner go |

**One glass, two people.** The person at the scanner's computer always comes first: they can see
what lies on the glass, a remote user cannot. The scanner counts as *in use* there while a scan runs,
or while the main window is open (not minimized) and was opened or used to scan within the last
3 minutes. A remote scan is then refused at once — never queued, since a queued scan would take
whatever sheet lies on the glass when its turn comes. The device list shows a dot next to shared
scanners (green: free, red: in use), refreshed every 5 s (the server lists its scanners at most every 30 s; in use or not is always fresh). A refused client offers to ask for the
scanner: the server's window shows a card with OK (closes the window; sharing goes on from the tray)
and Refuse. Without an answer it closes by itself after 15 s, unless unsaved PDF pages would be lost.

No authentication: the server answers only clients from the local network.
Windows asks once to allow the app through the firewall.

---

## 8. Solution layout

```text
OmniScan.Net.slnx
├── src/
│   ├── OmniScan.Net.Core/       # settings (INI), naming/folders, IScannerBackend
│   ├── OmniScan.Net.Imaging/    # bed analysis, photo splitting, deskew, orientation, encoding, PDF writer (Leptonica.Managed)
│   ├── OmniScan.Net.Ocr/        # page text with the recognition built into Windows (Windows.Media.Ocr,
│   │                            #   through a C#/WinRT projection of only the types it needs: the whole
│   │                            #   Windows SDK projection would add 25 MB to the program)
│   ├── OmniScan.Net.Assist/     # online services: key → service, model choice, photo turn and captions
│   ├── OmniScan.Net.Scanning/   # WIA backend
│   ├── OmniScan.Net.Remote/     # discovery, HTTP server, remote backend (client side)
│   └── OmniScan.Net.App/        # WPF windows, tray, single instance, translations (AssemblyName: OmniScan)
└── tests/
    └── OmniScan.Net.Tests/      # naming/auto-increment, pipeline on sample scans, protocol round-trip
```

### Unexpected errors

An error nothing caught is added to `OmniScan-errors.log` next to `OmniScan.ini` (time, version,
Windows version, the full error), shown in a message with the path of that file, and the program
ends: going on after an unknown error could save a damaged file. The file is for a user to send.

---

## 8a. Updates

A checkbox in the general settings, on by default: at most once a day, after the window is shown,
OmniScan asks GitHub for the latest release (`/repos/sensboston/OmniScan.NET/releases/latest`;
drafts and pre-releases are never offered). A newer version is offered in a Yes/No dialog; "No" is
remembered for that version in `OmniScan.ini` (`[App] SkipVersion`), a later one is offered again.

"Yes" downloads the file of the same kind as the running one (`OmniScan.exe` or `OmniScan-lite.exe`,
fixed at build time) next to it, as `OmniScan.exe.new`, and checks its size and the SHA-256 digest
GitHub gives for it. Windows does not let a running program be overwritten, but it does let it be
renamed: the running file becomes `OmniScan.exe.old`, the new one takes its name and is started with
`--after-update <pid>`; it waits for the old process to end (the single-instance lock), then removes
the `.old` file. The path stays the same, so the autostart entry of a shared scanner keeps working.
Unsaved PDF pages or a running scan put the update off to the next start. A copy in a folder without
write access gets the release page opened instead. For trying an update before publishing it, the
environment variable `OMNISCAN_UPDATE_FEED` points the check to another "latest release" address.

Releases therefore keep their tag format (`vX.Y.Z`) and the two file names.

---

## 9. Online services (optional)

With an API key (OpenAI, Google AI Studio, DeepSeek; Anthropic, xAI and OpenRouter untested) photos are
turned upright and photos and PDFs described after saving, in the background; a running bar under a
result shows it is being looked at. The user-facing side is in [ASSIST.md](ASSIST.md).

- **No SDKs:** plain `HttpClient` and JSON; OpenAI-style chat completions for all but Anthropic.
  The service is told by the key's prefix and checked by listing its models; the model is chosen
  from a preferred list per service (`[Assist] Model` in the INI goes first). A busy model (429/5xx)
  gives way to the next one for two minutes, one answering 404 for half an hour.
- **Turn:** the photo is sent as 4 copies (512 px, JPEG 70: one tile of the image pricing, as 384 px is)
  turned 4 ways, and the service picks the upright one (more reliable than asking for an angle); a turn
  is applied only when a second question with the copies in another order, asked at the same time,
  agrees. Then the file is written again from the in-memory image.
- **Captions** are asked in the UI language, with words to search by and never numbers, addresses or
  dates of birth. They go to `descript.ion` (UTF-8 with BOM, hidden, as Total Commander makes it), to
  the JPEG's Exif XPSubject/XPComment (read and indexed by Windows), and to a PDF's title.
- **Key:** stored DPAPI-encrypted for the Windows user; an INI copied elsewhere just loses it.
- **Faint print redrawn (OpenAI):** a PDF page with faint print that the Windows recognizer cannot
  read (it covers less than half of the darkened marks with words) has its area of faint print redrawn
  by the newest `gpt-image` model, in bands cut between lines so that each goes at nearly full size,
  all at once and with a careful reading of the scan by the newest `astra` model at the same time.
  The redrawn area is read by the Windows recognizer and matched to the careful reading column by
  column, in order; a number not confirmed digit for digit is replaced by the scan's own pixels. Both
  pages are kept, and the choice on the preview rewrites the file.

---

## 10. Roadmap

- **v1.0:** everything above except eSCL.
- **v1.1:** the online services (section 9), the built-in viewer, the document hint, photos laid at any angle.
- **Later:** eSCL backend for network scanners.
- **Done:** searchable PDFs, with the text recognition built into Windows (section 5).
