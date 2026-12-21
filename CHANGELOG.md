# Changelog

## Unreleased

- Project plan (`PLAN.md`) and repository setup.
- Solution layout: `Kadri.App` (Avalonia, empty window for now), `Kadri.Core`, `Kadri.Devices`,
  `Kadri.Google` and `Kadri.Core.Tests`.
- Import engine in `Kadri.Core` (milestone M1):
  - Scans folders for photos and videos, skipping hidden and system folders and the library itself.
  - Finds the date taken from EXIF, MP4/MOV creation time (converted to local time) or the file name;
    dates before 1980 or in the future are ignored.
  - Skips exact duplicates (size + SHA-256 of the first and last 64 KB), across sources and earlier imports.
  - Sorts into `2019\2019-07` (or `2019\07 July` / `2019`), files without a date into `_No date`.
  - Never overwrites: copies through a `.part` file, skips identical files, numbers different ones `name (1).ext`.
  - Phone staging files are moved and the staging folder is emptied afterwards.
  - Library index in `_kadri\index.db` (SQLite) and one CSV log per import in `_kadri\logs`.
- The app (milestone M2): Connect, Import, Upload and Settings screens in Latvian and English, switched live.
  Phones and USB drives appear by themselves; each card shows how many (new) photos it has. The import
  shows progress per source, can be stopped, and ends with a summary and a chart of photos added per year.
  Google Photos sign-in and upload, the optional Google Drive copy, and an update check in Settings.
- App icon made from the logo, and README screenshots, both rendered by `tools/Kadri.Screenshots` from a demo import.
- CI (format, build, test on Windows) and release workflow (single-file `Kadri.exe` on `v*` tags).
