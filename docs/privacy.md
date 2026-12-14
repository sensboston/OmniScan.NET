---
layout: default
title: Privacy policy
---

# OmniScan privacy policy

*Last updated: December 14, 2026*

OmniScan is a scanning program for Windows. It does not collect, store or send any personal data to
its author. There are no accounts, no analytics, no advertising and no tracking of any kind.

## What stays on your computer

- **Scans.** Images and PDF files are saved only to the folder you choose.
- **Settings.** They are kept in `OmniScan.ini`, next to the program or in your `AppData` folder.
  An API key you enter is stored there encrypted for your Windows user account (Windows DPAPI).
- **Text recognition.** Turning PDF pages upright uses the text recognition built into Windows, on
  your computer.

## Network use

- **Scanners on your home network.** When you turn on sharing, OmniScan answers other copies of
  OmniScan in your local network and sends them the scans they ask for. Nothing goes beyond the local
  network.
- **Update check** (the version downloaded from GitHub only). Once a day OmniScan asks GitHub whether
  a newer release exists. GitHub sees the request as it sees any visit to its site. The Microsoft Store
  version does not do this: the Store updates it.
- **Online services, only if you set them up.** With your own API key of an AI service (OpenAI,
  Google AI Studio, DeepSeek and others), OmniScan sends small copies of photos, the first page of a
  PDF or a store receipt to that service, to turn photos upright, describe them or read the receipt.
  What exactly is sent is listed on the [Online services](ASSIST.html) page. These requests go
  directly from your computer to the service you chose and fall under that service's privacy policy.
  Without a key nothing is sent.

## Microsoft Store

When OmniScan is installed from the Microsoft Store, Microsoft handles the purchase and the license
under its own privacy statement. OmniScan only asks Windows whether the license is a trial or the
full version.

## Children

OmniScan is not directed at children and collects no data from anyone.

## Changes and contact

Changes to this policy are published on this page. Questions: open an issue at
[github.com/sensboston/OmniScan.NET](https://github.com/sensboston/OmniScan.NET/issues).
