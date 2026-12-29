# Kadri — Project Plan

> All your family photos, in one place.

**Kadri** (Latvian for "frames") (`Kadri` repo, `Kadri.exe`) is a free, open-source Windows app that gathers photos and videos from phones, USB drives and folders, removes duplicates, sorts everything into date folders on your PC, and then backs the library up to Google Photos (and optionally Google Drive). It is made to be simple enough for the whole family: plug in a phone, press one button.

- **Language:** C# 13 / .NET 10 (LTS)
- **UI:** Avalonia (latest stable 11.x), Fluent theme, MVVM with CommunityToolkit.Mvvm
- **Platform:** Windows 10 and 11
- **UI language:** Latvian and English, switchable in Settings (default follows Windows)
- **License:** MIT
- **Distribution:** portable single `.exe` (self-contained, single-file publish) via GitHub Releases

---

## 1. Goals and non-goals

### Goals
- **Dead simple for family:** three steps, big buttons, plain words, clear hints when a phone isn't showing up.
- **One library on the PC** (for example `D:\Photos`) sorted as `2019\2019-07\…`.
- **Never lose or overwrite anything.** Sources (phones, USB drives, folders) are only ever read.
- **No duplicates**, even when the same photo comes from three phones and a USB stick.
- **Only new photos next time:** each phone remembers what was already imported.
- **Backed up to Google** with one click: Google Photos (main backup, album per year), with Google Drive as an optional extra copy.

### Non-goals (for now)
- Never deletes anything from phones or other sources (no "free up space" feature).
- No photo editing, face recognition or AI tagging.
- No Linux or macOS version.
- Uploads go only to the owner's Google account, not each family member's.
- Deletes no similar photos either: it only shows them (5.4).

---

## 2. User flow

```mermaid
flowchart LR
    P[Phones<br/>iPhone / Android] --> I
    U[USB drives] --> I
    F[Folders] --> I
    I[Import] --> L[(Library on PC<br/>D:\Photos\2019\2019-07)]
    L --> H[Back up now]
    H --> GP[Google Photos<br/>album per year]
    H -.->|optional| D[Google Drive<br/>My Drive\Photos]
```

### Screens
1. **Home** answers "are my photos safe?"
   - A sentence with the answer, the newest photos that are only on this PC, and one **Back up now** button. It uploads to
     Google Photos and then copies to Google Drive, whichever are set up, and shows sign-in problems in place.
   - **Where your photos are:** how many are on this PC, in Google Photos and in Google Drive, and when that last changed.
   - **Phones:** the ones connected now with the number of new photos and an *Import* button, and the ones imported before.
   - **On this day:** photos taken on today's date in earlier years. Hidden when there are none.
2. **Library**
   - Every photo and video by month, newest first, with a ruler of years to jump by. Photos not backed up carry an arrow.
   - Filters: all, videos, not backed up, and files that were already in the folder. A click opens the photo in Windows.
   - A Live Photo from an iPhone (a picture and a short video with one name and moment) is one tile and one item in every
     count. Both files stay, and both are backed up.
   - **Similar photos** opens a page with groups of photos that look nearly the same, to open or show in their folder.
   - Only the rows on screen are drawn; thumbnails come from Windows, so HEIC and videos look as they do in File Explorer.
3. **Import**
   - Tick phones, USB drives and folders, then one **Import** button. New ones appear when plugged in.
   - If no phone shows up, a help box: *iPhone: unlock it and tap "Trust". Android: swipe down and choose "File transfer".*
     One that is there but shows no photos, or does not hand them over, gets tips of its own.
   - While it runs: a progress ring, a bar per source, the photo just sorted and the last ones added, and **Stop**.
   - Then a summary: photos added, duplicates skipped, photos without a date, a bar chart by year, and the names of
     photos that could not be copied, with the reason.
   - The library folder is chosen on first run (Home and Import ask for it) and can be changed in Settings.
4. **Needs a date** (with a count in the menu)
   - Photos from `_No date`, where each came from, and a year and month to pick. One button moves the selected ones to that
     month. *I don't know* leaves them where they are and stops asking.
5. **Settings**
   - Language (Latviešu / English), library location, folder style, file naming, use modified date as fallback, Google Drive target folder, Google Photos album naming, automatic backup, running in the background, About (version, GitHub link, update check).

**When a phone is plugged in** while Kadri is open, a small window in the corner of the screen says how many photos are new
and offers *Import and back up*. It does not take the keyboard. With *Always import from this phone* ticked, the import
starts by itself from then on, also for a phone that is there when Kadri starts. It only imports.

**By itself, only when turned on in Settings** (all off by default, see 5.11): a backup once a day or week, and staying next to
the clock when the window is closed. Without these a backup is always started by the user and closing the window ends Kadri.

---

## 3. Architecture

### Solution layout
```
Kadri.sln
src/
  Kadri.App/        Avalonia UI: views, view models, localization, app startup (net10.0-windows)
  Kadri.Core/       Scanning, dates, duplicates, sorting, index, logs, settings, Drive mirror (no UI, testable, net10.0)
  Kadri.Devices/    Phones (Windows Portable Devices) and USB drive detection (net10.0-windows)
  Kadri.Google/     Google sign-in and Google Photos upload (net10.0-windows)
tests/
  Kadri.Core.Tests/   xUnit tests for the engine (fake folders, sample files, a fake phone)
  Kadri.Google.Tests/ Google Photos upload against a fake API, encrypted token storage
  Kadri.App.Tests/    Both languages have the same texts; Latvian plurals; the layout of the library
tools/
  Kadri.Screenshots/  Renders src/Kadri.App/Assets/Kadri.ico and docs/screenshots from a demo import
assets/               logo.svg, logo-256.png
```

### Packages
| Package | Used for |
|---|---|
| `Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent` | UI |
| `CommunityToolkit.Mvvm` | View models, commands |
| `MetadataExtractor` | Date taken from JPEG, HEIC, PNG, RAW and MP4/MOV |
| `MediaDevices` | Reading iPhones and Android phones over USB (wraps Windows Portable Devices) |
| `Microsoft.Data.Sqlite` | Library index (what's imported, what's uploaded) |
| `Google.Apis.Auth` | Google sign-in (OAuth, loopback redirect) and token refresh |
| `System.Security.Cryptography.ProtectedData` | Encrypting the OAuth client secret and tokens for the Windows user (DPAPI) |
| `System.Management` | Finding USB hard drives (WMI), not only USB sticks |
| `Avalonia.Headless`, `Avalonia.Skia` | Rendering the icon and screenshots in `tools/Kadri.Screenshots` |
| `xunit.v3` | Tests (run by Microsoft.Testing.Platform, set in `global.json`) |

Google Photos uploads use plain `HttpClient` against the REST API (upload bytes, then `mediaItems:batchCreate`), since only the auth part needs a library.

### Threading rule
All scanning, copying and uploading runs on background tasks with `IProgress<T>` and `CancellationToken`. The UI thread only updates view models. Every long operation has a **Stop** button.

---

## 4. Data

### Library layout
```
D:\Photos\
  2019\
    2019-07\
      IMG_20190712_143005.jpg
  _No date\
  _kadri\
    index.db            Library index (SQLite)
    staging\            Temporary phone downloads (emptied after each import)
    looks.txt           What photos look like, to find similar ones (a cache, can be deleted)
    logs\               One CSV per import: from, to, date, where the date came from, result
```
The index lives inside the library, so the library can be moved to another drive or PC with its history intact.

### Index (`_kadri\index.db`)
- `files`: fingerprint, library path, size, date taken, date source (also *sorted by hand* and *skipped*), first seen from (source name)
- `phone_imports`: phone id/serial, object path on phone, size, imported at (so only new photos are copied next time)
- `uploads`: fingerprint, target (`drive` / `photos`), Google media item id, album, uploaded at

### Settings
`%APPDATA%\Kadri\settings.json`: language, library path, layout, naming, Google targets, known phones (name, always import). Google tokens are stored with Windows DPAPI (`ProtectedData`), never in plain text.

---

## 5. Features in detail

### 5.1 Sources
- **Folders:** any folder, scanned recursively. Skip hidden and system folders (`.thumbnails`, `$RECYCLE.BIN`, `System Volume Information`) and the library itself.
- **USB drives:** `DriveInfo.GetDrives()` for removable drives, plus external disks that aren't the system drive. Shown as cards with label and size.
- **Phones:** `MediaDevice.GetDevices()`. Works for iPhone (shows as *Apple iPhone*; photos are in `Internal Storage\DCIM` or, on newer iOS versions, in folders such as `Internal Storage\202401_a`, so everything in the storage is scanned) and Android (`Internal shared storage`). On Android scan `DCIM`, `Pictures`, `Movies` and `Android\media` (WhatsApp, Telegram); skip `Android\data` and `Android\obb`.
- Media types: jpg, jpeg, png, heic, heif, gif, webp, tif, tiff, bmp, dng, cr2, cr3, nef, arw, orf, rw2, raf, mp4, mov, m4v, 3gp, avi, mkv, mts, m2ts, wmv.

### 5.2 Phone import
1. List media on the phone, compare with `phone_imports` and keep only new files. A file at another path counts as imported
   when it has the name and size of one that is gone from its old place: an iOS update moves photos to other folders.
2. Copy them into `_kadri\staging\<phone name>\` (same drive as the library, so the later move is instant).
3. Sort from staging by **moving** (not copying), then record each file in `phone_imports`.
   A phone that stops answering (5 files in a row) or a full drive ends the copying; what was copied is still sorted.
   Nothing is copied when the new files would not fit on the library's drive.
   Kadri stays connected from the listing to the end; a file that fails is named in the summary and the log.
4. Empty the staging folder: moved files are gone already, duplicates (already in the library) are deleted, files that failed stay. A stopped import resumes where it left off.

iPhone notes: photos must be on the phone, not only in iCloud ("Optimise iPhone Storage" keeps only previews locally); show a hint if many files are tiny. HEIC is kept as is (Google Photos and Windows read it).

### 5.3 Date taken (in this order)
1. EXIF `DateTimeOriginal` → `DateTimeDigitized` (photos, HEIC, RAW)
2. QuickTime/MP4 creation date (videos), converted from UTC to local time
3. File name patterns: `IMG_20190712_143005`, `IMG-20190712-WA0001`, `Screenshot_2021-05-03-10-11-12`, `PXL_20230101_120000123`, `VID_…`
4. EXIF `DateTime`. Photo editors overwrite it, so it comes after the file name; on the same day it adds the time.
   (MKV, WebM and AVI are never opened for a date: they have none Kadri uses, and looking takes 10 seconds per film.)
5. Optional: file modified date (off by default, it's often wrong)
6. Otherwise → `_No date`

Dates before 1980 or in the future are ignored.

Photos in `_No date` can be given a year and month on the *Needs a date* screen. They move to that month's folder with the same
rules as an import (never over another file), and the index remembers that the date was picked by hand. The photo itself
is not changed.

### 5.4 Duplicates
- Fingerprint = file size + SHA-256 of the first and last 64 KB (the whole file when it is 128 KB or less). Checked against the scan **and** the library index, so re-imports are free.
- The whole file is compared where a mistake would lose a photo: before a phone's staging copy is deleted as a duplicate,
  and when a folder's file has another name than the library's copy. A different file gets a longer fingerprint
  (`…-full-<SHA-256 of the whole file>`).
- A file that is in the index but gone from the library is not a duplicate: it is imported again.
- **Library check** (`LibraryRefresher`), at the start of every import: files that were moved or renamed get their new path
  in the index, and files the index does not know are added with the source name `(library)`. Those count as duplicates
  but are backed up only when *Also back up photos that were already in the library folder* is on, because a library at
  the root of a drive also holds pictures that are no photos. Importing the same photo from a source makes it a normal one.
  Before an upload or Drive copy, only missing files are looked for.
- **Similar photos** (resized copies from WhatsApp, edits, several shots of one moment) are only shown, never skipped or
  deleted. A difference hash of 128 bits is made from the preview Windows has of each photo (`PictureLook`); two are similar
  when at most 10 bits differ and they have the same shape. Plain pictures are left out, and so are videos. The hashes are
  kept in `_kadri\looks.txt` by fingerprint, apart from the index, so older versions can still open the index.

### 5.5 Sorting
- Folder style: `2019\2019-07` (default), `2019\07 Jūlijs` / `07 July`, or `2019`.
- File names: keep original (default) or rename to `2019-07-12 14.30.05.jpg`.
- Never overwrite: same name but different file → `IMG_1234 (1).jpg`; identical file already there → skip.
- Copy to a temporary `.part` name, then rename, so a stopped copy never leaves half a file.
- Write a CSV log per run.

### 5.6 Google Drive (optional, off by default)
- Drive and Photos share the same Google storage, so turning this on roughly doubles the space the library uses. Settings says so next to the switch.
- Detect Google Drive for desktop's *My Drive* folder (drive letter or `%USERPROFILE%\My Drive`); let the user pick if not found.
- Mirror the library into `My Drive\Photos` (configurable): copy files that are missing or have a different size. Never delete anything in Drive. Skip `_kadri`.
- Drive for desktop does the actual uploading in the background; show a hint that it needs to be running.

### 5.7 Google Photos
- One-time setup (documented in the README with screenshots): create a Google Cloud project, enable the **Photos Library API**, create an OAuth client (*Desktop app*), add your own account as a test user, paste the client ID and secret into Settings. Not committed to the repo.
- Scope: `photoslibrary.appendonly` (the scope Google still allows for uploading and creating albums).
- Upload flow: upload bytes → get upload token → `mediaItems:batchCreate` in batches of up to 50 → store the media item id in `uploads`.
- **Album per year**, created by the app ("Kadri 2019" by default; the name pattern is set in Settings); album ids stored in the index.
- Only files not in `uploads` are sent. Retries with backoff on errors and rate limits; resumes after a restart.
- No time limit per file (long videos), only 3 minutes without any bytes sent. A failed file, batch or album is counted and
  the rest goes on; after 5 files or 2 batches in a row that fail because Google or the network is down, the upload stops.
- In testing mode Google's sign-in expires after about a week: catch the auth error, show *Sign in again*, then continue.

### 5.8 Localization
- All UI text in `Kadri.App/Resources/Strings.resx` (English, the fallback) and `Strings.lv.resx`, switched live from Settings.
- Month names in folder names follow the chosen language when the *07 July* style is used.

### 5.9 Safety rules (apply everywhere)
- Never delete or change anything on a phone, USB drive or source folder.
- Never overwrite a file in the library or in Google Drive.
- Only Kadri's own staging files are ever deleted, and only after they were moved into the library successfully.
- Everything that is copied is logged.

### 5.10 Updates
- Checks GitHub Releases for a newer version at start-up (can be turned off) and from Settings → About.
- **Update now:** downloads `Kadri.exe` from the release (only `https://github.com/Rihardo3212/Kadri/releases/download/…`
  links are accepted), checks it against `Kadri.exe.sha256`, saves it as `Kadri.exe.new` and starts it with
  `--finish-update <pid>`, then closes. The helper waits for that process, keeps the old exe as `Kadri.exe.old`,
  copies itself to `Kadri.exe` (putting the old one back if that fails), starts it and closes. The new Kadri deletes
  `.old` and `.new`.
- A running single-file exe is never renamed: .NET reads parts of itself from its own file while it runs.
- **Every future version must keep supporting `--finish-update`**, because the helper is always the new version.
  v0.1.0 has no updater, so updating from it is a manual download.
- Builds from source (with `Kadri.dll` next to the exe) and read-only folders open the release page instead.

### 5.11 Automatic, when turned on
- **Automatic backup** (`BackupSchedule`): once a day or week, counted in calendar days, while Kadri is running. It does
  what *Back up now* does and never opens the browser to sign in. When Google or the network is down it tries again after
  an hour.
- **Keep Kadri running when I close the window:** closing hides the window and an icon stays next to the clock, with *Open
  Kadri* and *Quit*. Windows shutting down and an update still end it.
- **Start Kadri with Windows** (only with the one above): a value in `HKCU\…\Run` with `--background`, which starts without
  a window. Written again at every start, because the exe may have moved, and removed when turned off.
- One Kadri at a time: starting it again shows the window of the one that runs (`SingleInstance`).

---

## Decisions made
- C# + Avalonia instead of Rust + Slint: ready-made libraries for phones (MediaDevices), photo dates (MetadataExtractor) and Google sign-in.
- Windows only.
- Google Photos is the main backup (owner's account only, album per year); Google Drive is an optional extra copy, off by default.
- Built in Claude Code from this plan, like NGplus.
- Never delete from phones.
- Latvian and English, switchable.
- Avalonia stays on 11.x for now (12.x is out; upgrading is a separate decision).
- Package versions are kept in `Directory.Packages.props`; the SDK is pinned to 10.0.x in `global.json`.
- LF line endings everywhere (`.gitattributes`), so `dotnet format` gives the same result locally and on CI.
- The Drive mirror lives in `Kadri.Core` (`Backup/DriveMirror`), not `Kadri.Google`: it is plain file copying into the
  Google Drive for desktop folder, so it can be tested anywhere.
- `Kadri.Devices`, `Kadri.Google` and `Kadri.App` target `net10.0-windows`; only `Kadri.Core` is cross-platform.
- Import problems (source missing, unreadable, phone not responding) are returned as data and worded by the app,
  so they appear in the chosen language.
- Album names use a configurable pattern (`Kadri {year}` by default) rather than following the UI language, so
  switching language does not create a second set of albums.
- The "iCloud previews" hint is shown only for iPhones (and unknown phones), since it is about iPhone storage.
- The icon and README screenshots are generated by `tools/Kadri.Screenshots`, so they stay in step with the logo and UI.
- The look follows Apple's apps ("Warm" scheme, picked from Blue, Graphite and Warm previews): warm greys, one
  accent colour (an orange from the logo, which reads less like an error than red), white cards with soft shadows, a
  translucent sidebar (Mica on Windows 11, solid elsewhere), line icons in coloured tiles, Segoe UI Variable, and light
  and dark themes that follow Windows. The window draws its own title bar; the top strip drags the window.
- The app is built around Home and Library (2026-12-21, from a set of designs the owner approved) instead of the three steps
  Connect, Import and Upload: most days the question is "is everything safe?", not "what is step 1?". Connect became the
  first part of Import, and uploading a button on Home.
- *Always import from this phone* does not back up by itself: nothing goes to Google unless the user presses a button or
  turned on the automatic backup.
- Similar photos have no delete button: deleting stays something people do in their own folder.
- Text keeps a contrast of at least 4.5 to 1 on pages and cards, and buttons are 44 pixels high. The orange of the logo is too light for
  white text, so filled buttons are a darker orange in the light theme and have dark text in the dark one.
- `tools/Kadri.Screenshots`: `--palettes <folder>` renders alternative colour schemes (`Palettes.cs`) for comparison,
  `--compare` and `--check` render every screen, also in the smallest window, and `--try [n]` opens the real app with a
  demo library and a demo phone, without touching the user's own.
- In-app updates use the new exe as a helper (`--finish-update`), see 5.10. Every later version must keep that argument.

---

## 6. Milestones
1. **M1 Engine:** `Kadri.Core` with scanning, dates, duplicates, sorting, index, logs. Full xUnit tests.
2. **M2 Basic app:** Connect + Import screens with folders and USB drives, Settings, LV/EN.
3. **M3 Phones:** iPhone and Android import with staging and "only new photos".
4. **M4 Google Photos** sign-in, upload, albums per year, resume.
5. **M5 Google Drive** optional mirror.
6. **M6 Polish and v0.1.0:** icons, help texts, update check, README with screenshots, release build.
   *Status (2026-12-21): M1–M6 are built and tested automatically and released as v0.x pre-releases; the manual test
   list in section 7 is still to do with real phones.*
7. **M7:** similar photos, automatic backup, running in the background to notice phones, Live Photos.

## 7. Testing
- Unit tests for date parsing (EXIF samples, MP4 header samples, file name patterns), duplicate detection, naming conflicts, re-runs (nothing copied twice), staging cleanup.
- Manual test list: iPhone 17, an Android phone, a USB stick, a folder with WhatsApp images, a stopped import, re-import, Drive mirror, Photos upload of 100+ items.

## 8. GitHub setup
- Public repo `Rihardo3212/Kadri`, MIT, `.editorconfig`, `.gitignore` (bin/obj, CLAUDE.md, .claude/), `CHANGELOG.md`.
- **CI** (`windows-latest`): `dotnet format --verify-no-changes`, build, test.
- **Release** on `v*` tags: `dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true`, attach `Kadri.exe`.
- Dependabot monthly for NuGet and GitHub Actions.
- README in the same style as NGplus/LumaRGB: logo, badges, feature table, Download, Build from source, How it's put together.

## 9. Notes for Claude Code (copy into `CLAUDE.md`)
- Build: `dotnet build`. Test: `dotnet test`. Run: `dotnet run --project src/Kadri.App`.
- Keep `Kadri.Core` free of UI and Windows-only code so it can be tested anywhere.
- Every long operation takes `IProgress<T>` and `CancellationToken`.
- Follow the safety rules in 5.9 in every change. Add a test for each bug fixed in Core.
- All user-facing text goes through the string resources, in both Latvian and English.
