<div align="center">

<img src="assets/logo.svg" width="88" alt="Kadri logo">

# Kadri

**All your family photos, in one place.**

A free, open-source Windows app that gathers photos and videos from phones, USB drives and folders,
removes duplicates, sorts them into date folders on your PC and backs them up to Google Photos.

[![License: MIT](https://img.shields.io/badge/license-MIT-4ADE80.svg)](LICENSE)
![Platform: Windows](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4.svg)
![C#](https://img.shields.io/badge/C%23-.NET%2010-512BD4.svg)
![UI: Avalonia](https://img.shields.io/badge/UI-Avalonia-8B44AC.svg)

</div>

> [!IMPORTANT]
> **Kadri is in planning.** Nothing is ready to download yet. See [PLAN.md](PLAN.md) for the full plan and roadmap.

## What it will do

Family photos end up everywhere: on three phones, a few USB sticks and some old folders, with half of them copied twice.
Kadri puts them all in one tidy library in three steps:

1. **Connect:** plug in a phone or USB drive, or pick a folder.
2. **Import & sort:** one button copies everything to your PC, skips duplicates and sorts it into `2019\2019-07` folders.
3. **Upload:** one button backs up new photos to Google Photos, in an album per year.

| | Feature | How |
|---|---|---|
| 📱 | **Phones** | iPhone and Android over USB, no apps needed on the phone. Only new photos are copied next time |
| 💾 | **USB drives and folders** | Detected automatically, or pick any folder |
| 🧹 | **No duplicates** | The same photo from three phones ends up in the library once |
| 📅 | **Sorted by date** | Date taken from the photo itself, the video, or names like `IMG_20190712_143005` |
| ☁️ | **Google Photos** | Uploads new photos into an album per year, and never uploads the same photo twice |
| 🗂️ | **Google Drive (optional)** | An extra copy through Google Drive for desktop |
| 🇱🇻 | **Latviešu / English** | Switch the language any time in Settings |

## Principles

- **Your originals are safe.** Kadri only reads from phones, USB drives and folders. It never deletes or changes anything there.
- **Nothing is overwritten.** Different files with the same name get `(1)`, identical files are skipped.
- **Simple enough for the whole family.** Big buttons, plain words, help when a phone doesn't show up.
- **Portable.** A single `.exe`, no install needed.
- **No telemetry.** The only network calls are Google uploads you start yourself and the update check.

## License

MIT.
