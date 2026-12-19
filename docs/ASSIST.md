---
layout: default
title: Online services
---

**English** · [Русский](ASSIST.ru.html) · [Українська](ASSIST.uk.html)

# Online services: turning photos upright and describing scans

OmniScan works fully offline. With an API key of an online AI service it can also:

- **Turn photos upright.** A print put on the glass sideways or upside down is turned the right way
  after it is saved, even when there is no text on it to tell which way is up.
- **Describe photos and PDFs** with a short line and a few words to find them by, for example
  `Massachusetts ID card (Mass ID, driver's license, identity card)` or
  `Electric bill, October 2026 (electricity, utility bill)`.

Both are off until you enter a key and tick them in **Settings → AI**. The key is checked when you
paste it; it is stored encrypted for your Windows user (DPAPI) in `OmniScan.ini` and cannot be read by
another user or on another computer.

## Where the descriptions go

| | Photos (JPEG) | PDFs | Other images |
|---|---|---|---|
| `descript.ion` in the folder (shown and searched by Total Commander and Far Manager) | ✓ | ✓ | ✓ |
| File properties: *Subject*, *Comments* (shown by Explorer, indexed by Windows Search) | ✓ | — | — |
| The document's title (shown by PDF viewers on their tab or title bar) | — | ✓ | — |

To find a scan: in Far Manager, search the `Scans` folder for text (`Alt+F7`, with hidden files shown:
`descript.ion` is hidden, as Total Commander makes it); in Explorer, the photo's comments are searchable.
File names are never changed.

Descriptions are written in the language of the program and never contain numbers of accounts, cards
or documents, addresses, phone numbers or dates of birth: they end up in plain text next to the file.

Store receipts are the exception. With **Detect store receipts** on (**Settings → Scanning**), each
receipt is read for its store, date, total, tax, payment and a category, all in the language of the
receipt; the line and a row of `receipts.csv` next to the receipt keep the total, never a card number.

## What is sent, and what is not

| Use | What leaves your computer |
|---|---|
| Turning a photo upright | 4 small copies of the photo (384 pixels on the long side), turned 4 ways; when the answer is "turn it", a second time in another order, to confirm |
| Describing a photo | one small copy (384 pixels), in the same request |
| Describing a PDF | its first page, 1280 pixels on the long side |
| Reading a store receipt | the receipt, 2000 pixels on the long side |
| Making faint print sharp (OpenAI) | the area of faint print of a PDF page that OmniScan could not make readable, in strips up to 1536 pixels, twice |

Nothing else is sent: not the other PDF pages (but for pages of faint print, see below), not the full-size scans, not the file names, not
anything about your computer. PDF pages are never turned by a service: they are turned upright on
your computer, by the text recognition built into Windows.

**Think before turning "Describe photos and PDFs" on** if you scan papers that strangers must not see:
the first page of each PDF is sent to the service you chose.

## Faint print made sharp (OpenAI only)

A worn dot-matrix invoice, a carbon copy or a faded receipt is often too pale to read even after
**Remove paper color** has darkened its faint print. With an **OpenAI** key, such a page of a PDF is
redrawn sharp by OpenAI's image model, in the background, about 15–20 seconds after it is saved:

- only pages where the program found faint print **and** could not make it readable itself (the text
  recognition built into Windows does not read most of it) are sent — a usual document never is;
- the redrawn page is checked: the scan is read once more, by a careful model told to mark what it
  cannot make out, and **a number that this reading does not confirm digit for digit is shown as
  scanned**: a wrong digit drawn sharp would read as true. Words are left as redrawn;
- **AI result** on the preview switches between the redrawn page and the page as OmniScan made it;
  the file keeps the one chosen. Switching does not ask the service again.

What is sent: the area of faint print of that page, in a few strips (up to 1536 pixels each), and the
same area once more for the check. The redrawing is not perfect: a name or a word can still come out
wrong. For a document that matters, look at the scan itself too (untick **AI result**).

## Services

The service is recognized from the key. Tested in November 2026:

| Service | Key starts with | Model chosen | Notes |
|---|---|---|---|
| [OpenAI](https://platform.openai.com/api-keys) | `sk-` | `gpt-6-luna` | Costs a fraction of a cent per photo; 2–10 s per photo. Leaves more hard photos as they were (see below). |
| [Google AI Studio](https://aistudio.google.com/apikey) | `AIza…` or `AQ.` | `gemini-3.5-flash-lite` | **The most accurate in our tests**, and there is a free tier (mind the privacy note below). 1–8 s per photo. |
| [DeepSeek](https://platform.deepseek.com/api_keys) | `sk-` (32 hex digits) | `deepseek-flash` | Accurate descriptions; once turned a photo the wrong way in our tests. |
| Anthropic, xAI, OpenRouter | `sk-ant-`, `xai-`, `sk-or-` | chosen from the key's model list | Supported, not tested yet. |

How the tested models did on our set of scans: 24 turned photos, and two hard cases where hardly
anything shows which way is up — a spacecraft lying on its side with only an upside-down sign, and a
museum photo of a space capsule taken from below (each asked several times):

| Model | Photos turned right (of 24) | Hard case 1 (of 4) | Hard case 2 (of 16) |
|---|---|---|---|
| gemini-3.5-flash-lite | 24 | 4 | 16 |
| deepseek-flash | 23 | 0–2, once a wrong turn | — |
| gpt-6-luna | 23 | 1 (otherwise "not sure") | 12 (3 "not sure", 1 wrong) |
| gpt-6.1-terra | 24 | 4 | — |

"Not sure" leaves the photo as it was; you can still turn it with the buttons under its thumbnail.
**For turning photos, Gemini is the best choice** — if its free tier's terms suit you (see below).

A photo is turned only when two answers with the copies in a different order agree; otherwise it
is left as it was. Stickers (cut out along their outline) are never sent: they are kept as they lie.

### Privacy: what each service may do with what you send

This depends on the service and on your plan, and their terms change; read them before you choose.
In short, at the time of writing:

- **OpenAI (paid API):** data sent through the API is not used to train their models by default;
  it may be kept for a limited time for abuse monitoring.
- **Google AI Studio, free tier:** what you send **may be used to improve Google's products and may be
  seen by human reviewers.** Fine for postcards and holiday photos; think twice for documents and
  photos of people. The paid tier does not use your data that way.
- **DeepSeek:** the service is run from China, under Chinese law, and its privacy policy allows using
  what you send to improve the service. We would not send personal documents to it.
- **OpenRouter** passes requests on to models of other companies, under their terms.

OmniScan shows a short version of this in **Settings → AI** for the service of the key you entered.

## Choosing the model by hand

The model is chosen for the service of your key. To use another one, set it in `OmniScan.ini`
(next to `OmniScan.exe`):

```ini
[Assist]
; Model: the model to use first; empty = chosen by the program for the key's service.
Model = gpt-6.1-terra
```

The file lists the tested models, and a commented-out line for `gpt-6.1-terra`: it turns more photos
right than `gpt-6-luna` (also those where only a sign shows which way is up), at about ten times the price.

When a model is busy (common for new models on free tiers), the request goes to the next model of
the service and the busy one is left alone for two minutes; a model that is no longer available to
your key is skipped for half an hour.
