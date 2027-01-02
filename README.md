# Skimmer

**A fast, portable photo browser for folders with tens of thousands of pictures.**
One `.exe`, no installer, no database server, no bloat.

[**Download Skimmer.exe · Windows x64**](https://github.com/D3vil787/Skimmer/releases/latest/download/Skimmer.exe) · [Release notes](CHANGELOG.md) · [Русская версия](README.ru.md)

[![Build and tests](https://github.com/D3vil787/Skimmer/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/D3vil787/Skimmer/actions/workflows/build.yml)
[![Latest release](https://img.shields.io/github/v/release/D3vil787/Skimmer)](https://github.com/D3vil787/Skimmer/releases/latest)

![Skimmer in Fluent Light with a sample landscape gallery](docs/light.png)

[View the dark theme](docs/dark.png)

Skimmer looks like a classic file manager: folder tree on the left, thumbnails on the right.
While a folder is open it quietly builds thumbnails for *every* file in it, stores them in a
compact on-disk cache and reuses the previews on subsequent visits. [Benchmarks for up to 200,000 pictures](tests/Skimmer.Bench/README.md).

New photos become available while viewing full-screen without changing the current frame. Background indexing resumes when you close the viewer.

**Settings → Open folder updates** has two independent options, both off by default:

- **Append new photos to the end of the list** keeps existing items in place and sorts each new batch separately. `F5`, changing the sort order or reopening the folder sorts the entire list.
- **Show new photo count** displays arrivals in the status bar and `I` overlay. Click the counter in the grid or change folders to reset it.

## Features

- **Explorer-style layout** – folder tree + thumbnail grid, clickable breadcrumb address bar (› lists subfolders, click the empty part to type a path), back / forward / up, thumbnail size by the toolbar slider or Ctrl + mouse wheel, drag & drop a folder or photo onto the window.
- **Subfolders as tiles** with a preview of the first photos inside; going *Up* selects the folder you came from.
- **Explorer-style selection** - rubber-band drag over the empty space (Ctrl adds/removes, Shift adds to the current selection), Ctrl+click, Shift+click, Shift+arrows, Ctrl+A; `Del` sends to the Recycle Bin, `Shift+Del` deletes permanently (Windows asks). Works in the full-screen viewer too, handy for culling.
- **Live updates** – new, deleted, renamed or rewritten photos show up by themselves (a file still being copied gets its thumbnail once it is complete); scroll position and selection stay put.
- **Virtual grid** – only visible tiles and nearby previews need to be rendered. Listing and sorting still depend on folder size.
- **Instant thumbnails from a persistent cache** – open a folder a second time and all previews are already there.
- **Photo indexing** – one folder list for one-time thumbnail preparation and recurring scans.
- **Full-screen viewer** – double-click or `Enter`. Neighbouring photos are pre-decoded, a cached thumbnail is shown immediately, so paging with the arrow keys feels instant.
- **EXIF orientation**, natural sorting (`img2` before `img10`), sort by name / date / size.
- **Portable** – settings (`Skimmer.settings.json`, `theme-settings.json`, `update-state.json`) and cache (`SkimmerCache\`) live next to `Skimmer.exe`. If that folder is read-only, `%LOCALAPPDATA%\Skimmer` is used.
- **Self-cleaning cache** – cache of folders you have not opened for N days (default 30) is deleted automatically, plus a total size cap (default 4 GB).
- **Self-update from GitHub Releases** – a banner under the toolbar announces a new version (checked at start and once a day); the new exe is downloaded, verified by SHA-256 and swapped in place.
- Look and feel follow the [UiKit brand book](https://github.com/D3vil787/UiKit): light (Fluent Light), dark (Graphite Dark) or *Same as Windows*, switched on the fly; six accent colours; list density; Russian and English UI.

Supported formats: JPEG, PNG, BMP, GIF, TIFF, ICO, JPEG XR and – if the corresponding Windows codecs are installed – WebP and HEIC.

## Resume and archive

`Skimmer.positions.json` remembers the selected and visible item names and scroll offset per folder. If the photo is gone, Skimmer looks for the next filename or the last remaining file. **Settings → Reopening folders** lets you disable resume or separately enable per-folder sort and thumbnail size (off by default).

`Ctrl+G` and the scrollbar tooltip use the timestamp in names such as `Camera_01_20270101143015987_EVENT.jpg` (14:30:15.987 on January 1, 2027), falling back to file modification time. Jump selects the earliest photo at or after the requested second regardless of sort order.

Choose one or two destinations in **Settings → Move to archive**. `M` and `Shift+M` **immediately move** the selected photos or the current frame. The viewer advances to a neighbour. Leave a field empty to disable its shortcut. Windows handles name conflicts.

## Keys

| Where | Key | Action |
|---|---|---|
| Grid | hold `Space` | expand the thumbnail, browse with arrows and release to collapse back to the original selection |
| Grid | `Tab` / `F11` / `Esc` | toggle tree / toggle full-screen grid / leave full-screen grid |
| Grid | `F3` / `Ctrl+I` | find by name / invert selection |
| Grid | `Ctrl+V` | paste files into the current folder |
| Grid and viewer | `Ctrl+G` / `F2` | jump by time or number / rename one photo |
| Grid and viewer | `Ctrl+C` / `Ctrl+X` / `Ctrl+Shift+C` | copy / cut / copy paths |
| Grid and viewer | `M` / `Shift+M` | move photos to the first / second archive |
| Viewer | `Ctrl` + wheel | smoothly zoom at the pointer up to 800%; one notch zooms in by 12%, continuous scrolling passes through 100% without stopping |
| Grid | arrows, `PgUp`/`PgDn`, `Home`/`End` | move selection |
| Grid | Ctrl + wheel | zoom thumbnails |
| Grid | `Enter`, double click | open photo / open folder |
| Grid | drag on empty space | select a group with the rubber band (Ctrl adds/removes, Shift adds) |
| Grid | Ctrl+click, Shift+click, `Shift`+arrows, `Ctrl+A` | multiple selection |
| Grid | `Del` / `Shift+Del` | to Recycle Bin / delete permanently (asks, "No" by default) |
| Grid | right click, `Menu`, `Shift+F10` | the standard Explorer menu (Open with, Send to, Copy, Properties…) plus *View in Skimmer* and *Copy path* |
| Anywhere | `F5` | refresh folder |
| Anywhere | `Alt+←` / `Alt+→` / `Alt+↑` | back / forward / up |
| Anywhere | `Ctrl+L` | focus address bar |
| Viewer | `→` `↓` `PgDn` `Space` / mouse wheel down | next photo |
| Viewer | `←` `↑` `PgUp` `Backspace` / mouse wheel up | previous photo |
| Viewer | `Home` / `End` | first / last photo |
| Viewer | `Z` or middle click | toggle 100 % (drag to pan) |
| Viewer | `I` | toggle info bar |
| Viewer | right click, `Menu` | the Explorer menu for the photo on screen |
| Viewer | `Del` / `Shift+Del` | delete the current photo and go to the next one |
| Viewer | `Esc`, `Enter`, double click | close |

You can also start it as `Skimmer.exe "D:\Photos"` or `Skimmer.exe "D:\Photos\img.jpg"` (handy for *Open with*).

## Download

Grab `Skimmer.exe` from [**Releases**](../../releases) (or from the *Actions* artifacts of any commit).
It is fully self-contained: nothing to install. Windows 10 / 11, x64.

## Updates

Skimmer checks `github.com/D3vil787/Skimmer/releases/latest` a few seconds after start and then once a day
(can be turned off in *Settings*, there is also *Check now*). When a newer version exists, an accent banner appears
under the toolbar (*What's new*, *Update*, *Later*, ×) and a link in the status bar; *Later* and × hide the banner
for that version. Without internet access nothing is shown. *Update and restart* downloads the new `Skimmer.exe`,
checks it against `SHA256SUMS.txt` from the release, renames the running exe to `*.old`, puts the new one in its
place and restarts. Settings and cache are kept. If the program folder is read-only, the release page is opened instead.

## How the cache works

In **Settings → Photo indexing**, add a folder or select a row and choose a mode:

- **Recurring** — when automatic scans are enabled, Skimmer prepares thumbnails at startup and repeats at the specified interval. Existing scheduled folders keep this mode.
- **One-time** — the default for new folders. The path is saved and you trigger each run with **Start**.

**Start** immediately processes the selected folder in either mode. **Stop** interrupts the current pass and keeps completed thumbnails. After stopping a scheduled pass, the next scan runs on schedule. **OK** saves the list and settings. Removing a row keeps the files and cache.

**Include subfolders** applies to both modes. Scanning a parent includes its subfolders even if listed separately. Hidden and system subfolders, directory links and junctions are skipped. The grid still shows one folder at a time.

**Settings → Data and cache → Manage cache** lists folders by size with thumbnail counts and last use. Select rows with `Ctrl` or `Shift` to clear specific folders, or use Clear all. Remove stale checks all accessible folders by filename, modification time and file size. Disconnected or unreadable folders are skipped. Cleanup takes effect upon confirmation and keeps the originals. Thumbnails for the open folder are rebuilt after leaving Settings.

The defaults are 4096 MB and 30 days. The least recently used folder caches are evicted first. Busy folders are protected, so usage may temporarily exceed the limit. Save a sufficient limit with OK before preparing a large archive.

For every folder Skimmer keeps two files in `SkimmerCache\` (named by a hash of the folder path):

- `*.dat` – the thumbnails (256 px JPEG, quality 80) appended one after another,
- `*.idx` – a small index: file name, modification time, size, position in `.dat`.

On opening a folder the index is read into memory; a thumbnail is valid while the file's name,
modification time and size are unchanged, so edited or replaced photos are regenerated
automatically. Thumbnails of deleted files are dropped when they make up a large part of the
cache. Only cached thumbnails and their indexes expire after the configured number of days.

Thumbnails are decoded through Windows Imaging Component with DCT scaling, which is several
times faster than decoding the whole JPEG.

## Build

Requires the .NET 10 SDK on Windows. Run `dotnet test tests/Skimmer.Tests -c Release` to run the tests.

```bat
build.bat
```

or

```bat
dotnet publish Skimmer.csproj -c Release -p:PublishSingleFile=true -o out
```

The result is `out\Skimmer.exe`.

**Releases** are automatic: every push to `main` is built by GitHub Actions, and when `<Version>` in `Skimmer.csproj`
has no matching `vX.Y.Z` tag yet, the workflow creates that release with `Skimmer.exe` and
`SHA256SUMS.txt`. So releasing = bumping the version.

## License

[MIT](LICENSE)
