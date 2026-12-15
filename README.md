# PhotoTools

A cross-platform desktop app (Windows primary, Linux supported) that does two things with photo and video metadata,
using [ExifTool](https://exiftool.org/):

- **Time zone**: adds the **missing time zone** to the capture time of photos, raw files and videos.
- **Location**: shows photos on a **map** and **adds or removes GPS coordinates**.

It is deliberately small: no editing of pixels, no catalog, just these two jobs done carefully and clearly.

![PhotoTools main window](docs/screenshot.png)

Most cameras store the capture time (`DateTimeOriginal`) as local time without a time zone. Software that needs the
real instant (Lightroom, photo libraries, sorting photos from several cameras or trips) then has to guess. PhotoTools
writes the offset that was in force when each photo was taken, based on a time zone **you** choose per folder.

## Window

One window with two tabs at the top, **Time zone** and **Location**, around the same folder and photos:

- **Folder tree** (left): favorites (★) on top, then Pictures, Videos, OneDrive, Desktop, the home folder and the
  drives. **★** pins the current folder, **⟳** (F5) reloads, **Browse…** opens any folder, dropping a folder onto the
  window opens it. The last folder opens at start.
- **Filmstrip** (bottom): the photos and videos of the folder with thumbnails, filtered to all / photos / videos. A raw
  file and a photo with the same name (`P1010001.ORF` + `P1010001.JPG`) are **one item** (`ORF+JPG`); *Settings → Show
  RAW and JPEG separately* lists them as two. Double-click opens a file in the default application. Each thumbnail
  shows the zone or position it will get.
- **Info panel** (right): preview and the basic data of the one selected file: date and time, time zone, GPS position
  and altitude, camera, lens, exposure, size, file type. A missing zone or position is shown as missing.
- **Status bar**: the last thing the app did (click it for the full log, Ctrl+L) and the ExifTool version.
- **Settings** (top right, Ctrl+,): language, theme, default time zone, ExifTool path, backups, `-P`, OneDrive, RAW+JPEG
  grouping, video extensions, map provider. Changes apply and save immediately.
- **Ctrl+S** saves the active tab's changes (after a confirmation). Closing the window with unsaved changes asks first.

## Time zone tab

1. Open a folder. The tab reads it by itself and says how many files miss a time zone.
2. Check the folder's zone at the top (searchable IANA zone, e.g. `Asia/Kolkata`). It comes from the folder itself, a
   parent folder, or the default zone in the settings; **Use inherited** goes back to the parent or default zone. *Include subfolders*
   reads the whole subtree.
3. **Add time zone (N)** writes it after a confirmation. With files selected in the filmstrip only those are written;
   **Select files without a zone** selects them for you. *Only files without a zone* shortens the table.
4. Afterwards the files are read again and the tab says whether every file now has the expected zone.

### Raw files: XMP sidecars

Raw files (ORF, CR2, NEF, ARW, …) are never modified. Like Lightroom Classic, PhotoTools writes the time zone into the
XMP sidecar `NAME.xmp` next to the raw file instead: `XMP-exif:DateTimeOriginal` and `XMP-photoshop:DateCreated` with
the offset appended (`2026:07:15 12:00:00+05:30`), which is how Lightroom stores the zone of a raw photo.

- An existing sidecar is edited in place (its other content, such as titles or keywords, is kept).
- A missing sidecar is created with `-o NAME.xmp -tagsFromFile @ -all`, so it starts with the raw file's metadata
  (like Lightroom's own sidecars) and the zone-carrying dates override the copied ones.
- A raw file counts as "already has a zone" when its sidecar's `DateTimeOriginal` already carries one.

### Videos

MP4, MOV, M4V and 3GP get the zone too (MTS, M2TS and AVI cannot be written by ExifTool and are skipped). QuickTime
stores `CreateDate` in **UTC** by the standard, so PhotoTools converts it to the local time of the zone and writes
`Keys:CreationDate` (what Apple Photos, Lightroom and phones use) and `XMP-exif:DateTimeOriginal`, both with the offset:
a clip with `CreateDate` `2026:07:15 10:00:00` in `Europe/Prague` gets `2026:07:15 12:00:00+02:00`. Some cameras write
local time into `CreateDate` instead; for them set *Settings → Time stored in videos → Local time of the camera*. A video that already
has a `CreationDate` with a zone is not touched.

### Rules (strict, no guessing)

- **Zone per file:** the nearest ancestor folder with an explicit zone; otherwise the default zone (`Europe/Prague`,
  configurable in the settings). There is no GPS lookup and no heuristic of any kind.
- **Offset per file:** the offset of that zone *at that file's capture time* (`DateTimeOriginal`, falling back to
  `CreateDate`). Summer/winter time is therefore correct per file, even inside one folder that spans a DST change.
- A photo that already has **any** of `OffsetTimeOriginal` / `OffsetTime` / `OffsetTimeDigitized` is **never
  modified**. Photos without an offset get all three tags.
- Files are **skipped** (with the reason in the table) when:
  - there is no usable date (missing, or `0000:00:00 00:00:00`);
  - the local time is **nonexistent** (DST start gap, e.g. 2026-03-29 02:30 in Prague);
  - the local time is **ambiguous** (DST end, e.g. 2026-10-25 02:30 in Prague). *Settings → Hour that occurs twice* chooses
    *Skip the photo* (default), *Earlier* (e.g. `+02:00`) or *Later* (e.g. `+01:00`);
  - ExifTool reports an error for the file;
  - Windows only: the file is a OneDrive **online-only** placeholder (see below).

### Guarantees

- **Never overwrites:** existing offsets are excluded from the plan, and photo writes run with `-wm cg` (create-only
  write mode). If a file received an offset between reading and writing, ExifTool leaves it untouched.
- **Backups by default:** `-overwrite_original` is off by default, so ExifTool keeps `<name>_original` copies.
- **Timestamps kept:** `-P` (on by default) preserves each file's modification time.
- Reading never writes. Reading and writing run off the UI thread and can be cancelled.

## Location tab

- The map (OpenStreetMap by default) shows the folder's photos as pins; **Whole folder** zooms to all of them and
  **Select files without position** selects the rest.
- To **add** a position: select items in the filmstrip and drag them onto the map, drag files straight from the file
  manager, right-click a place on the map, or type coordinates (`50.087465, 14.421253`) and press **Set**.
- To **remove** the position of the selected files: **Remove position**.
- Nothing is written yet: changed items show `●` and the map an accent pin. **Save** (Ctrl+S) asks for confirmation,
  writes, and reads the files back to verify. **Undo** forgets the changes of the selection, **Discard all** all of
  them.
- *Settings → Map provider* picks another key-free provider or a custom tile URL (`{z}`, `{x}`, `{y}`, optional `{s}`).
  Map tiles are cached in `TileCache` next to the settings file.

What is written where:

| File | Where the position goes | Tags |
|---|---|---|
| JPEG, DNG, TIFF, HEIC, PNG | into the file | `EXIF:GPSLatitude/Ref`, `EXIF:GPSLongitude/Ref`; XMP GPS tags are refreshed only if the file already has them |
| Raw (ORF, CR2, CR3, NEF, ARW, RW2, RAF, …) | XMP sidecar `NAME.xmp` next to it (Lightroom Classic convention); the raw file is never modified | `XMP-exif:GPSLatitude/Longitude` |
| MP4, MOV, M4V, 3GP | into the file | `XMP-exif:GPSLatitude/Longitude`, `Keys:GPSCoordinates`, `UserData:GPSCoordinates` |
| MTS, M2TS, AVI | not writable by ExifTool; listed but skipped | – |

A new sidecar is created with `-o %d%f.xmp -tagsFromFile @ -all`, which copies the raw file's metadata into it (so that
a camera GPS position in the raw file cannot override the new one) and never overwrites an existing file.

Removing a position deletes all GPS tags of a photo (`-gps:all=` and the XMP GPS tags), the XMP, Keys, UserData and
ItemList positions of a video, and the GPS tags of a raw file's sidecar (the sidecar itself stays). A raw file whose
position is inside the raw file itself (from the camera) is skipped with a note, because raw files are never modified.

## Speed

ExifTool runs once per batch of files (up to 500), never once per file. Thumbnails come from the JPEG previews
embedded in photos and raw files (raw data is never decoded) and are cached on disk (`Thumbnails` next to the settings
file, at most about 300 MB); they load in chunks, so the first ones show quickly even in a folder of thousands of
files. Videos use the Windows Explorer thumbnail on Windows and `ffmpeg` on Linux when it is installed. The info panel
reads the selected file at once and the rest of the folder in one background call, and reads a file again after it
was written.

## Requirements

- **ExifTool**:
  - Windows: **included** in the release zip (`exiftool\exiftool.exe` next to `PhotoTools.exe`, found automatically).
    To use another copy, set its full path in *Settings*.
  - Linux (Debian/Ubuntu): `sudo apt install libimage-exiftool-perl` (default setting `exiftool` on `PATH`).
  - The version found is shown in the status bar and in *Settings*.
- To run a release build: nothing else. Release builds are self-contained single-file executables.
- To build from source: .NET SDK 11.0.1xx (pinned in `global.json`).

## ExifTool integration

ExifTool is always started as `exiftool -@ <temp argfile>`. The argfile is UTF-8 (no BOM) with one argument per line, so
paths with spaces, diacritics or other non-ASCII characters work on every platform. The process starts with
`UseShellExecute=false` and `CreateNoWindow=true`. stdout and stderr are read asynchronously, and the argfile is deleted
afterwards. ExifTool's stderr and the write output appear in the log panel.

### Scan command (read-only)

Files are scanned in batches of 500 per call so progress can be reported.

| Argument | Explanation |
|---|---|
| `-charset filename=utf8` | File names in the argfile are UTF-8, so non-ASCII paths work (needed on Windows). |
| `-json` | Output one JSON object per file, keyed by tag name. Nothing is written. |
| `-n` | Print raw values without formatting; dates come back as `yyyy:MM:dd HH:mm:ss`. |
| `-DateTimeOriginal` | Read the capture time, used to compute the offset. |
| `-CreateDate` | Read the fallback capture time when `DateTimeOriginal` is missing. |
| `-OffsetTimeOriginal` | Read the existing offset of `DateTimeOriginal`; if present the file is never modified. |
| `-OffsetTime` | Read the existing offset of `ModifyDate`; if present the file is never modified. |
| `-OffsetTimeDigitized` | Read the existing offset of `CreateDate`; if present the file is never modified. |
| `-CreationDate` | Videos: read `Keys:CreationDate`; if it carries a zone the video is never modified. |
| *file paths* | Absolute paths, one per line. |

The JSON is parsed by key. Values may be strings or numbers. For dates only the first 19 characters are used
(sub-seconds and zone suffixes are ignored). `0000:00:00 00:00:00` means "no date". Files that ExifTool does not return
are shown as read errors.

### Write command (one call per distinct offset)

| Argument | Explanation |
|---|---|
| `-charset filename=utf8` | File names in the argfile are UTF-8. |
| `-wm cg` | Write mode **create-only**: create tags that do not exist, never overwrite an existing tag. Safety net if a file changed after the scan. |
| `-P` | *(option "Preserve file modification time", default on)* Keep the file system modification date/time unchanged. |
| `-overwrite_original` | *(only when "Keep backups" is off; default off)* Replace files in place without creating `<name>_original` backups. |
| `-OffsetTimeOriginal=+02:00` | Create `OffsetTimeOriginal` with the group's offset. |
| `-OffsetTime=+02:00` | Create `OffsetTime` with the same offset. |
| `-OffsetTimeDigitized=+02:00` | Create `OffsetTimeDigitized` with the same offset. |
| *file paths* | All files of this offset group. |

Offsets are formatted as EXIF expects: `+02:00`, `-04:00`, `+05:30`.

Raw files get one more command, one block per file separated by `-execute`: `-o NAME.xmp -tagsFromFile @ -all`
for a new sidecar (or the existing sidecar path), then `-XMP-exif:DateTimeOriginal=…` and
`-XMP-photoshop:DateCreated=…` with the offset appended. Videos get one block per file with `-Keys:CreationDate=…` and
`-XMP-exif:DateTimeOriginal=…`, the local time with the offset appended.

## Notes

### `_original` backups and cleanup

With "Keep backups" on (the default), ExifTool leaves a copy of every modified file next to it, named
`<name>_original` (e.g. `P1010001.JPG_original`, or `P1010001.xmp_original` for a sidecar).

When you are happy with the changes, delete them in the file manager, or from the command line with
`exiftool -delete_original! -r "<dir>"` (permanent). To undo every change, `exiftool -restore_original -r "<dir>"` puts
each backup back over its file. Turn *Settings → Keep backups* off to write without them.

### Lightroom

Lightroom Classic does not notice metadata changed outside it. After applying, select the photos in Lightroom and run
**Metadata → Read Metadata from Files**. Do this before you edit metadata in Lightroom, or Lightroom may later write its
own catalog values back to the files.

### OneDrive online-only files (Windows)

Files that OneDrive keeps only in the cloud are placeholders. Reading them, even just the metadata, triggers a download.
With "Skip OneDrive online-only files" on (the default), such files are detected by their attributes and skipped, and
the summary counts them. The attributes checked are `FILE_ATTRIBUTE_OFFLINE` (0x1000), `FILE_ATTRIBUTE_RECALL_ON_OPEN`
(0x40000) and `FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS` (0x400000); the latter two are not in .NET's `FileAttributes`
enum and are cast. To include them, mark the folder "Always keep on this device" in OneDrive first, and scan again.

### Settings

Settings, favorites and per-folder zones are stored as JSON in the user's app data directory:

- Windows: `%APPDATA%\PhotoTools\settings.json`
- Linux: `~/.config/PhotoTools/settings.json`

The app was called ExifOffsetTool before. Settings saved under the old `ExifOffsetTool` folder are not read any more:
PhotoTools starts with default settings, and the old folder can be deleted.

Changing a folder zone, the default zone, the ambiguous-time policy or the video time re-plans immediately without
re-reading the files.

### Language and theme

The UI is in English and Czech. *Language* and *Theme* are in the settings window and apply immediately, without a
restart:

- Language: *System default* (Czech when the operating system's UI language is Czech, otherwise English), English or
  Čeština. Saved as `Language` (`System`, `English`, `Czech`).
- Theme: *Follow system*, *Light* or *Dark* (muted mid-grey, in the style of Lightroom Classic). Saved as `Theme`
  (`System`, `Light`, `Dark`; the `Lightroom` value of version 0.2 is read as `Dark`).

Texts live in `.resx` files: `src/PhotoTools.App/Localization/Strings.resx` (UI) and
`src/PhotoTools.Core/Localization/CoreStrings.resx` (plan statuses and ExifTool argument explanations), each with a
`.cs.resx` Czech twin. XAML uses `{l:Tr Key}`, code uses `Loc.Instance["Key"]` / `Loc.Format("Key", …)`. Tests fail
when a key is missing in either language, when placeholders differ, or when a view has a hard-coded text. Adding a
language means adding one `.<culture>.resx` per file and an entry in `UiLanguage.Supported`.

### Time zone data

Zone rules come from the IANA tz database bundled with [NodaTime](https://nodatime.org/), not from the operating
system, so results are identical on Windows and Linux. The bundled tzdb version is shown in the log at startup.

## Build, run, test

```bash
dotnet build
```

```bash
dotnet run --project src/PhotoTools.App
```

```bash
dotnet test
```

Tests use xUnit v3 on Microsoft.Testing.Platform (enabled in `global.json`). The integration tests create JPEGs in a temp
directory (including a folder with diacritics) and run scan → plan → write → re-scan with the real ExifTool. They are
**skipped** when `exiftool` is not on `PATH`.

GPS integration tests write to small real containers in `tests/PhotoTools.Core.Tests/TestData` (a JPEG, an MP4 and a
MOV made with ffmpeg, and a minimal ORF: an 8×8 TIFF with Olympus tags and the ORF header). To also test files from your
own camera or phone, point `PHOTOTOOLS_SAMPLES` at a folder with them; copies are written, the originals are not touched:

```bash
PHOTOTOOLS_SAMPLES=~/Pictures/samples dotnet test
```

`tests/PhotoTools.App.Tests` runs view models and views on the Avalonia headless platform (no display needed). Set
`PHOTOTOOLS_SCREENSHOTS` to a folder to save screenshots of both tabs (light and dark) there.

### Project layout

```
global.json                      SDK pin (11.0.1xx) and test runner
Directory.Build.props            net11.0, nullable, warnings as errors, analyzers
Directory.Packages.props         central package versions
PhotoTools.slnx
src/PhotoTools.Core/         no UI dependency: ExifTool runner, arg builders, planner, GPS, library index, settings
src/PhotoTools.App/          Avalonia UI (MVVM with CommunityToolkit.Mvvm)
tests/PhotoTools.Core.Tests/ unit + integration tests
tests/PhotoTools.App.Tests/  view model and headless UI tests
.github/workflows/               build-test.yml, release.yml
```

Code style rules are in `.editorconfig`: English code and comments, braces on every `if`/`for`/`foreach`/`while`
(one-line guard clauses at the start of a method and one-line `catch` blocks are allowed), max line length 160.

## Release

Pushing a version tag (`v1.0.0` or `1.0.0`) runs `.github/workflows/release.yml`:

```bash
git tag v1.0.0
```

```bash
git push origin v1.0.0
```

Alternatively create the release on GitHub (*Releases → Draft a new release*, new tag `v1.0.0`): creating the tag starts
the same workflow, which then attaches the packages to that release. For a tag that already exists, run the workflow by
hand (*Actions → release → Run workflow*, enter the tag); it builds that tag and attaches the packages.

The workflow runs the tests, then publishes a self-contained single-file build for **win-x64** (`.zip`) and
**linux-x64** (`.tar.gz`) with the version taken from the tag. The Windows zip also gets the current Windows ExifTool
from exiftool.org (`scripts/Get-ExifTool.ps1`), so `PhotoTools.exe` runs without installing anything. It then creates a GitHub Release with both files
attached; tags with a suffix such as `v1.1.0-rc.1` become pre-releases. The publish settings live in the App project,
so the same build can be made locally:

```bash
dotnet publish src/PhotoTools.App -c Release -r win-x64 -p:Version=1.0.0
```

The `build-test` workflow runs on every push and pull request on Windows and Ubuntu. Ubuntu installs
`libimage-exiftool-perl` and Windows the same ExifTool the release bundles, so the integration tests run on both.

## License

[MIT](LICENSE)
