# Changelog

## [0.4.0] - 2026-12-29

### Added
- **Similar photos** (a button in the Library): finds photos that look nearly the same, such as copies from WhatsApp or
  several shots of one moment, and shows them side by side. Kadri deletes none of them.
- **Settings → Automatic → Automatic backup**, once a day or once a week. Off by default.
- **Settings → Automatic → Keep Kadri running when I close the window:** Kadri stays next to the clock and notices when
  you plug in a phone. It can also start with Windows. Both are off by default.
- **Live Photos:** the photo and its short video are one item in the Library, with a *LIVE* mark. Both files are kept and
  backed up.
- After an import, Kadri names the photos that could not be copied and says why. The import log lists them too.
- Tips for a phone that is connected but shows no photos or does not hand them over, such as **Keep Originals** on an iPhone.

### Changed
- Copying from a phone is faster: Kadri stays connected and goes straight to each photo.
- Photos that were already imported are recognised when the phone moves them to another folder, as iPhones do after an
  iOS update.
- Starting Kadri while it is already open brings its window to the front instead of opening a second one.

### Fixed
- Photos on iPhones with a newer iOS are found. They no longer have a `DCIM` folder, so Kadri said "No photos found".
- A photo or video that the phone refuses to hand over no longer ends the import without a message: it is counted as
  failed and the rest is copied. The same goes for **Stop** in the middle of a file.

## [0.3.0] - 2026-12-21

### Added
- **Home:** shows at a glance whether every photo is backed up, with one **Back up now** button for Google Photos and
  Google Drive, your phones, and photos taken on this day in earlier years.
- **Library:** all your photos and videos by month, with a ruler to jump between years and filters for videos and
  for what is not backed up yet.
- **Needs a date:** pick the year and month for photos that came without one, several at a time, and Kadri moves them
  to the right folder. The photo itself is not changed.
- A small window when you plug in a phone while Kadri is open, with the number of new photos and **Import and back up**.
  Tick **Always import from this phone** to have the import start by itself.
- The import shows the photo it just sorted, the last ones added, progress for each source and the space needed.

### Changed
- New menu: Home, Library, Import and Needs a date, in place of the Connect, Import and Upload steps.
- Text is easier to read and buttons are bigger, in both the light and the dark theme.

## [0.2.3] - 2026-12-21

### Added
- **Settings → Library → Also back up photos that were already in the library folder.** Off by default: it covers every
  picture and video in that folder, and Kadri cannot remove anything from Google Photos again.
- Before copying from a phone, Kadri checks that the new photos fit on the library's drive.

### Changed
- Every import starts with a quick look through the library, so photos you moved, renamed, added or deleted there
  yourself are noticed. The first time can take a while in a big folder.
- A photo you deleted from the library comes back if you import a folder or USB drive that still has it. Photos
  already imported from a phone are still not copied from that phone again.

### Fixed
- A photo that was lost from the library can be imported again. Before, it was skipped as a duplicate.
- Photos sorted by hand out of `_No date`, or moved anywhere else in the library, are backed up. Before, they counted
  as missing.
- Photos that were in the library folder before Kadri are recognised as duplicates.
- A long video no longer blocks the Google Photos upload. There is no time limit now, only a limit on standing still,
  and a file, batch or album that fails no longer stops the rest. The message says what Google answered.
- When a phone is unplugged halfway, the photos copied so far are added to the library straight away.
- A full drive is reported as such, not as a phone that stopped responding, and ends the import.
- **Stop** works in the middle of a long video on a phone.
- Importing MKV and AVI films is quicker: Kadri no longer goes through the whole film looking for a date.
- An edited photo is sorted by the date in its file name rather than the date it was edited.
- Two different files with the same size, start and end are no longer taken for the same photo.

## [0.2.2] - 2026-12-21

### Fixed
- The page no longer slides over the "new version" banner when you scroll.

## [0.2.1] - 2026-12-21

### Changed
- Warmer colours: an orange from the logo replaces the red (which looked like an error), on warm greys, with orange
  and amber icon tiles. Light and dark.

### Fixed
- Icons now sit in the middle of their tiles and in the sidebar. Tall icons such as the phone were pushed to the left.

## [0.2.0] - 2026-12-21

Coming from 0.1.0? Download `Kadri.exe` below once and replace your old copy. From 0.2.0 on, Kadri updates itself.

### Added
- A new look, in the style of Apple's apps: a translucent sidebar with icons, calmer colours with one accent, cards
  with soft shadows, coloured icons for phones, drives and folders, grouped settings, and a dark mode that follows
  Windows.
- Kadri updates itself: it looks for a new version on GitHub when it starts (can be turned off in Settings) and
  shows a banner. **Update now** downloads the new `Kadri.exe`, checks it against the release's SHA-256 checksum,
  and restarts into it. Photos, the library and settings are not touched. Copies that cannot replace themselves
  (a build from source, or a folder Kadri cannot write to) open the release page instead. Problems are written to
  `%APPDATA%\Kadri\update.log`.

### Fixed
- Long texts on phone, drive and folder cards, and next to buttons, now wrap instead of running past the edge.
- A phone that showed "No photos found" while it was locked now updates by itself once it is unlocked and trusted,
  without unplugging it.

## [0.1.0] - 2026-12-21

First version.

### Import and sort
- Imports photos and videos from folders, USB drives (found automatically) and phones over USB
  (iPhone and Android, through Windows Portable Devices). Nothing on a phone, drive or folder is ever changed.
- Phones: only photos not imported before are copied. Files go through `_kadri\staging` first, so an unplugged
  phone loses nothing; the next import copies only what is missing. Warns when an iPhone seems to hold only
  small iCloud previews.
- Finds the date taken from EXIF, MP4/MOV creation time (converted to local time) or the file name
  (`IMG_20190712_143005`, `IMG-20190712-WA0001`, `Screenshot_2021-05-03-10-11-12`, `PXL_20230101_120000123`);
  dates before 1980 or in the future are ignored. Optionally falls back to the file's modified date.
- Skips exact duplicates (size + SHA-256 of the first and last 64 KB), across sources and earlier imports.
- Sorts into `2019\2019-07`, `2019\07 July` (month names in the chosen language) or `2019`; files without a date
  go to `_No date`. Optional date-and-time file names.
- Never overwrites: copies through a `.part` file, skips identical files, numbers different ones `name (1).ext`.
- Library index in `_kadri\index.db` (SQLite) and a CSV log of every file in `_kadri\logs`.

### Back up
- Google Photos: sign in with your own OAuth client (see the README), upload new photos into an album per year
  (`Kadri 2019`, name configurable), in batches of 50 with retries. Asks only for permission to add photos.
  Shows *Sign in again* when Google's sign-in expires, then continues where it stopped.
- Google Drive (optional, off by default): copies the library into Google Drive for desktop's `My Drive\Photos`,
  never deleting or overwriting anything there.
- The OAuth client secret and Google sign-in are stored encrypted for the current Windows user.

### App
- Connect, Import, Upload and Settings screens in Latvian and English, switched live; follows Windows by default.
- Each phone, drive and folder card shows how many (new) photos it has. Help when a phone does not show up.
- Import progress per source, a Stop button, and a summary with a chart of photos added per year and plain-language
  problems (for example a phone that stopped responding).
- Settings: language, library folder, folder style, file names, modified-date fallback, Google Photos, Google Drive,
  and About with an update check against GitHub Releases.
- Portable single-file `Kadri.exe` with its own icon; no install needed.

### Project
- CI (format, build, test on Windows) and a release workflow that builds `Kadri.exe` and its checksum on `v*` tags.
- `tools/Kadri.Screenshots` renders the app icon and the README screenshots from a demo import.
