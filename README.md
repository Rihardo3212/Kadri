<div align="center">

<img src="assets/logo.svg" width="88" alt="Kadri logo">

# Kadri

**All your family photos, in one place.**

**Visas ģimenes fotogrāfijas vienuviet.**

A free, open-source Windows app that gathers photos and videos from phones, USB drives and folders,
removes duplicates, sorts them into date folders on your PC and backs them up to Google Photos.

[![License: MIT](https://img.shields.io/badge/license-MIT-4ADE80.svg)](LICENSE)
![Platform: Windows](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4.svg)
![C#](https://img.shields.io/badge/C%23-.NET%2010-512BD4.svg)
![UI: Avalonia](https://img.shields.io/badge/UI-Avalonia-8B44AC.svg)

</div>

> [!NOTE]
> **Kadri 0.4 is an early version.** The import engine is covered by automated tests, but phone import has not yet
> been tried with many phone models. Please [open an issue](https://github.com/Rihardo3212/Kadri/issues) if your phone or camera does something unexpected.

<p align="center">
  <img src="docs/screenshots/home-en.png" width="49%" alt="Home: 36 photos are only on this PC, with a Back up now button">
  <img src="docs/screenshots/library-en.png" width="49%" alt="Library: photos by month with a ruler of years">
</p>

## What it does

Family photos end up everywhere: on three phones, a few USB sticks and some old folders, with half of them copied twice.
Kadri puts them all in one tidy library:

1. **Plug in** a phone or USB drive, or pick a folder.
2. **Import:** one button copies everything new to your PC, skips duplicates and sorts it into `2019\2019-07` folders.
3. **Back up now:** one button sends new photos to Google Photos, in an album per year.

| | Feature | How |
|---|---|---|
| 📱 | **Phones** | iPhone and Android over USB, no apps needed on the phone. Only new photos are copied next time |
| 💾 | **USB drives and folders** | Detected automatically, or pick any folder |
| 🧹 | **No duplicates** | The same photo from three phones ends up in the library once |
| 📅 | **Sorted by date** | Date taken from the photo itself, the video, or names like `IMG_20190712_143005` |
| 🖼️ | **Library** | Browse everything by month, jump between years and see what is not backed up yet |
| 👯 | **Similar photos** | Shows copies and near-copies side by side, so that you can choose which to keep. Kadri deletes nothing itself |
| ❓ | **Needs a date** | Pick the month for old scans and photos without a date, several at a time |
| ☁️ | **Google Photos** | Uploads new photos into an album per year, and never uploads the same photo twice |
| 🗂️ | **Google Drive (optional)** | An extra copy through Google Drive for desktop |
| ⏰ | **Automatic (optional)** | Back up once a day or week, and wait next to the clock for a phone to be plugged in. Off until you turn it on |
| 🇱🇻 | **Latviešu / English** | Switch the language any time in Settings |

<p align="center">
  <img src="docs/screenshots/import-en.png" width="49%" alt="Import: progress ring and the photos just added">
  <img src="docs/screenshots/dates-en.png" width="49%" alt="Needs a date: pick a year and month for photos without one">
</p>

<p align="center">
  <img src="docs/screenshots/library-en-dark.png" width="49%" alt="Library in dark mode">
  <img src="docs/screenshots/home-lv.png" width="49%" alt="Home in Latvian">
</p>

## Principles

- **Your originals are safe.** Kadri only reads from phones, USB drives and folders. It never deletes or changes anything there.
- **Nothing is overwritten.** Different files with the same name get `(1)`, identical files are skipped.
- **Simple enough for the whole family.** Big buttons, plain words, help when a phone doesn't show up.
- **Portable.** A single `.exe`, no install needed.
- **No telemetry.** The only network calls are the Google uploads that you start or schedule yourself and the check for a new version.

## Download

1. Download `Kadri.exe` from the [newest release](https://github.com/Rihardo3212/Kadri/releases)
   (Windows 10 or 11, 64-bit). `Kadri.exe.sha256` next to it is its checksum.
2. Put it anywhere, for example in `Documents`, and double-click it. Nothing is installed.
3. Windows may say it *protected your PC*, because the app is not signed. Click **More info → Run anyway**.

### Updates

When a new version is out, Kadri shows a banner at the top. **Update now** downloads it, checks it against the
published checksum and restarts Kadri; your photos, library and settings stay as they are. You can turn off the
check at start-up in **Settings → About**, and check by hand there too.

On first start Kadri suggests `Pictures\Kadri` as the library folder; you can pick another one, for example on a bigger drive.

### Where things are kept

| What | Where |
|---|---|
| Your photos | The library folder, sorted into `2019\2019-07` (and `_No date` for photos without a date) |
| What was imported and uploaded | `_kadri\index.db` inside the library |
| A log of every import | `_kadri\logs\import-….csv` inside the library (opens in Excel) |
| What photos look like, for finding similar ones | `_kadri\looks.txt` inside the library (safe to delete; Kadri makes it again) |
| Settings | `%APPDATA%\Kadri\settings.json` |
| Google sign-in | `%APPDATA%\Kadri\google`, encrypted for your Windows user |

## Phones

- **iPhone:** unlock it and tap **Trust** when it asks. If many photos are only small previews, turn off
  *Settings → Photos → Optimise iPhone Storage* or let the originals download from iCloud first; Kadri warns you when it sees this.
  If photos fail to copy, set *Settings → Photos → Transfer to Mac or PC* to **Keep Originals**
  (on newer iPhones, *Photos* is under *Settings → Apps*).
- **Android:** after plugging in, pull down the notification bar, tap the USB notification and choose **File transfer**.
- Use a cable that carries data (some charging cables don't).

Photos are first copied into `_kadri\staging` in the library and then sorted, so a phone can be unplugged halfway
without harm: the next import only copies what is still missing.

## Google Photos setup

Google lets personal apps upload to your own Google Photos, but you need your own free "OAuth client" for it.
This takes about ten minutes, once:

1. Open the [Google Cloud Console](https://console.cloud.google.com/) and create a project (any name, for example *Kadri*).
2. Go to **APIs & Services → Library**, search for **Photos Library API** and click **Enable**.
3. Go to **Google Auth Platform** (or *OAuth consent screen*) and set it up: app name *Kadri*, your e-mail address,
   audience **External**.
4. Under **Audience → Test users**, add your own Google account.
5. Under **Clients**, click **Create client**, choose **Desktop app**, and create it. Copy the **Client ID** and **Client secret**.
6. In Kadri, open **Settings → Google Photos**, paste both and click **Save**.
7. Open **Home** and click **Sign in**. Your browser opens; choose your account and allow access.
   Google warns that the app is unverified, because it is your own: click **Continue**.

Kadri asks only to *add* photos and create albums (`photoslibrary.appendonly`), so it cannot see, change or delete
anything already in your Google Photos. While the project is in *Testing*, Google asks you to sign in again about
once a week; Kadri then shows **Sign in again** and continues where it stopped.

The client secret is stored encrypted for your Windows user, never in plain text.

### Google Drive (optional)

If you use [Google Drive for desktop](https://www.google.com/drive/download/), Kadri can also copy the library into
`My Drive\Photos`, and Drive uploads it in the background. Turn it on in **Settings → Google Drive**. It uses the same
Google storage as Google Photos, so the library then takes about twice the space.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows.

```powershell
git clone https://github.com/Rihardo3212/Kadri.git
cd Kadri
dotnet test
dotnet run --project src/Kadri.App
```

Single-file release build (the same as the GitHub release):

```powershell
dotnet publish src/Kadri.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

`tools/Kadri.Screenshots` renders the app icon from the logo and the screenshots above from a demo import:
`dotnet run --project tools/Kadri.Screenshots`. Add `-- --try` to open the app with a demo library and a demo phone.

## How it's put together

C# on .NET 10 with [Avalonia](https://avaloniaui.net/) for the UI. See [PLAN.md](PLAN.md) for the full design.

| Project | What it does |
|---|---|
| `src/Kadri.Core` | The engine: scanning, date taken, duplicates, sorting, the SQLite index, logs, settings, Drive mirror. No UI and no Windows-only code, so it is fully tested |
| `src/Kadri.Devices` | Finds USB drives and reads phones through Windows Portable Devices ([MediaDevices](https://github.com/Bassman2/MediaDevices)) |
| `src/Kadri.Google` | Google sign-in and the Google Photos upload (albums per year, batches of 50, retries) |
| `src/Kadri.App` | The Avalonia app: screens, view models, Latvian and English texts |
| `tests/` | xUnit tests for the engine, the Google upload (against a fake API) and the texts |

Dates come from EXIF (via [MetadataExtractor](https://github.com/drewnoakes/metadata-extractor-dotnet)), the MP4/MOV
header, or file names like `IMG_20190712_143005.jpg`, `PXL_20230101_120000123.jpg` and `Screenshot_2021-05-03-10-11-12.png`.
Two files are the same photo when their size and the SHA-256 of their first and last 64 KB match.

## License

MIT. See [LICENSE](LICENSE).
