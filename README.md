# PhotoTools

A cross-platform desktop tool (Windows primary, Linux supported) that adds the **missing EXIF time-zone offset tags**
(`OffsetTimeOriginal`, `OffsetTime`, `OffsetTimeDigitized`) to photos, using [ExifTool](https://exiftool.org/).

![PhotoTools main window](docs/screenshot.png)

Most cameras store the capture time (`DateTimeOriginal`) as local time without a time zone. Software that needs the
real instant (Lightroom, photo libraries, sorting photos from several cameras or trips) then has to guess. PhotoTools
writes the offset that was in force when each photo was taken, based on a time zone **you** choose per folder.

## What it does

1. Switch to the **Time zone** tool and open a folder in the shared folder tree on the left.
2. Pick the folder's IANA time zone on the right (searchable, e.g. `Asia/Kolkata`), or "Reset to inherited".
   Folders with an explicit zone show it in blue next to their name in the tree.
3. Choose what to scan: the photos selected in the filmstrip, otherwise all photos of the folder; with
   *Include subfolders* the whole subtree is scanned (videos are never touched by this tool).
4. **Scan** reads capture dates and existing offsets (read-only) and shows a plan in the *Files* tab; the filmstrip
   marks the files that will get an offset with 🕓.
5. Review the exact commands in the *ExifTool command* tab, then **Apply** (or Ctrl+S) and confirm.
6. After writing, the tool re-scans automatically and verifies that every written file now has the expected offsets.

### Raw files: XMP sidecars

Raw files (ORF, CR2, NEF, ARW, …) are never modified. Like Lightroom Classic, PhotoTools writes the time zone into the
XMP sidecar `NAME.xmp` next to the raw file instead: `XMP-exif:DateTimeOriginal` and `XMP-photoshop:DateCreated` with
the offset appended (`2026:07:15 12:00:00+05:30`), which is how Lightroom stores the zone of a raw photo.

- An existing sidecar is edited in place (its other content, such as titles or keywords, is kept).
- A missing sidecar is created with `-o NAME.xmp -tagsFromFile @ -all`, so it starts with the raw file's metadata
  (like Lightroom's own sidecars) and the zone-carrying dates override the copied ones.
- A raw file counts as "already has an offset" when its sidecar's `DateTimeOriginal` already carries a zone.

### Rules (strict, no guessing)

- **Zone per file:** the nearest ancestor folder with an explicit zone; otherwise the default zone (`Europe/Prague`,
  configurable at the top). There is no GPS lookup and no heuristic of any kind.
- **Offset per file:** the offset of that zone *at that file's capture time* (`DateTimeOriginal`, falling back to
  `CreateDate`). Summer/winter time is therefore correct per file, even inside one folder that spans a DST change.
- A file that already has **any** of `OffsetTimeOriginal` / `OffsetTime` / `OffsetTimeDigitized` is **never modified**.
  Files without an offset get all three tags.
- Files are **skipped** (with a status in the grid and a count in the summary) when:
  - there is no usable date (missing, or `0000:00:00 00:00:00`);
  - the local time is **nonexistent** (DST start gap, e.g. 2026-03-29 02:30 in Prague);
  - the local time is **ambiguous** (DST end, e.g. 2026-10-25 02:30 in Prague). The *Ambiguous time* option chooses
    `Skip` (default), `Earlier` (first occurrence, e.g. `+02:00`) or `Later` (second occurrence, e.g. `+01:00`);
  - ExifTool reports an error for the file;
  - Windows only: the file is a OneDrive **online-only** placeholder (see below).

### Guarantees

- **Never overwrites:** existing offsets are excluded from the plan, and every write runs with `-wm cg`
  (create-only write mode). If a file somehow received an offset between the scan and the apply step, ExifTool leaves it
  untouched.
- **What you see is what runs:** the preview in the *ExifTool command* tab and the actual execution are built by the
  same argument builders from the same objects. "Copy full argfile" copies the exact file content that is passed to ExifTool.
- **Backups by default:** `-overwrite_original` is off by default, so ExifTool keeps `<name>_original` copies.
- **Timestamps kept:** `-P` (on by default) preserves each file's modification time.
- Scanning is read-only. Scan and apply run off the UI thread and can be cancelled.

## Window layout (shell)

PhotoTools is one window with several tools, switched at the top (**Import**, **GPS**, **Time zone**, **Time shift**, **Keywords**, **Rating & caption**, **Address**, **Check**, **Duplicates**, **Backups**).

- **Folder tree** (left): favorites (★) on top, then Pictures, Videos, OneDrive, Desktop, the home folder and the
  drives, like the file manager. **★** pins the current folder to the favorites (click again to unpin), **⟳** (F5)
  reloads, **Browse…** opens any folder. Dropping a folder onto the window opens it. The last folder opens at start.
- **Filmstrip** (bottom): the photos and videos of the folder with thumbnails, filtered to all / photos / videos.
  A raw file and a photo with the same name (`P1010001.ORF` + `P1010001.JPG`) are **one item** (`ORF+JPG`) and both
  files get the metadata; *Settings → Show RAW and JPEG separately* lists them as two items, like Lightroom Classic.
  Double-click opens a file in the system's default application (videos in the default player). Drag the height of the
  filmstrip to make the thumbnails bigger.
- **Thumbnails** come from the preview the camera embedded (EXIF thumbnail, else `PreviewImage`/`JpgFromRaw`, many files
  per ExifTool call), else from decoding the JPEG/PNG itself, rotated by the EXIF orientation. Videos use the Windows
  Explorer thumbnail on Windows and `ffmpeg` on Linux when it is installed (nothing is bundled; without it a video
  icon is shown). Thumbnails are cached in `Thumbnails` next to the settings file (at most about 300 MB).
- **Settings** (top right, Ctrl+,): language and theme, ExifTool path, backups, `-P`, OneDrive, RAW+JPEG grouping, video
  extensions, map provider. Changes apply and save immediately.
- **Log** (top right or Ctrl+L): ExifTool output and what the tools did; the newest line is in the status bar.
- **Ctrl+S** saves the active tool's unsaved changes (after a confirmation). Closing the window with unsaved changes
  asks first.

Each tool works on the folder open in the tree and on the filmstrip selection.

### Copy and paste location and metadata

**Ctrl+Shift+C** copies the GPS position, rating, color label, keywords, title and caption of the one selected item; **Ctrl+Shift+V**
pastes them into the selection after asking which of them to use. Pasting writes nothing: the values become unsaved
changes of the **GPS**, **Rating & caption** and **Keywords** tools (their tabs show a dot), saved there with Ctrl+S and the
usual confirmation. Keywords are added to the ones the files already have; title and caption are pasted only when
checked.

## Speed

ExifTool runs once per batch of files (up to 500), never once per file. Thumbnails come from the JPEG previews
embedded in photos and raw files (raw data is never decoded) and are cached on disk; they load in chunks, a small
first one (about one screen) and then 300 at a time, so the first thumbnails show quickly even in a folder of
thousands of files. The smart filter and the info panel share one index that is re-read only for files that changed;
the first click in the info panel reads that file at once and the rest of the folder in one background call.

## Guided tour

At the first start a small card walks through the window and every tool (18 steps), outlining the part it talks
about; the window stays usable meanwhile. **F1** or the **?** button at the top right starts it again any time.
To change it, edit `TourViewModel.Steps` (text key, `x:Name` of the control to outline, tool to switch to) and the
`Tour*` strings; `TourTests` fails when a step points at a control that does not exist or a tool is missing.

## Smart filter

The **Filter** button above the filmstrip (next to All/Photos/Videos) opens a small panel: minimum
rating, color label (or no label), part of a keyword (case and accents ignored, hierarchy paths
included, so `praha` finds `Místa|Praha`), with/without position, camera and lens (choices come from
the current folder). When a filter is active, its summary with a ✕ stands next to the button and the
filmstrip says "2 of 3 items (filtered)"; the filter stays when you switch folders. Metadata is read
with one ExifTool call when the filter is first used and re-read only for files that changed on
disk; a raw file's XMP sidecar gives its rating, label and keywords (as in Lightroom). Tools work on
the filtered items.

## Info panel

Under the folder tree a collapsible **Info** panel shows the selected photo: date taken, camera,
lens, exposure (time, aperture, ISO, focal length), size, rating and label, keywords, whether it has
a position, file type and size. **All metadata…** lists every tag ExifTool reads, with a search box
(e.g. `lens`). Collapsed, the panel reads nothing; its state is remembered.

## Import tool

The **Import** tool copies photos and videos from a memory card (or any folder) into the photo library, sorted by capture
date: `DEST/2026/2026-07-14/P1010001.JPG` with the default pattern `yyyy/yyyy-MM-dd` (a .NET date format, `/` between
folders; the destination defaults to Pictures).

- **Preview** reads the capture times (photos: `DateTimeOriginal`, videos: QuickTime `CreateDate`; without one the
  file date is used and marked `*`) and lists where each file goes. A raw file and its JPEG stay together.
- Nothing is overwritten and the card is only read: a name already taken gets `_1`, `_2` …; a file already imported
  (same content, or same name and capture time, e.g. after its time zone was written) is skipped.
- **Import** asks first, copies (keeping the modification time, checking the size), gives the new date folders the chosen
  time zone (as in the **Time zone** tool) and, when checked, writes the offsets into the photos right away.
  **Open imported folder** shows them in the filmstrip.

## GPS tool

The **GPS** tool places photos and videos on a map.

- Select items in the filmstrip and drag them onto the map, or drag files straight from the file manager, or paste
  coordinates (`50.087465, 14.421253`) in the right panel and press **Set**. Each item shows its current position
  under the thumbnail. Positions are **not written yet**: items show `●` and an accent frame, and the map shows an
  accent pin until you press **Save** (Ctrl+S), check the confirmation and the exact ExifTool commands, and confirm.
  After writing, positions are read back to verify.
- The map is OpenStreetMap by default (with its attribution); *Settings → Map provider* picks another key-free
  provider or a custom tile URL (`{z}`, `{x}`, `{y}`, optional `{s}`).

What is written where:

| File | Where the position goes | Tags |
|---|---|---|
| JPEG, DNG, TIFF, HEIC, PNG | into the file | `EXIF:GPSLatitude/Ref`, `EXIF:GPSLongitude/Ref`; XMP GPS tags are refreshed only if the file already has them |
| Raw (ORF, CR2, CR3, NEF, ARW, RW2, RAF, …) | XMP sidecar `NAME.xmp` next to it (Lightroom Classic convention); the raw file is never modified | `XMP-exif:GPSLatitude/Longitude` |
| MP4, MOV, M4V, 3GP | into the file | `XMP-exif:GPSLatitude/Longitude`, `Keys:GPSCoordinates`, `UserData:GPSCoordinates` |
| MTS, M2TS, AVI | not writable by ExifTool; listed but skipped | – |

A new sidecar is created with `-o %d%f.xmp -tagsFromFile @ -all`, which copies the raw file's metadata into it (like
Lightroom's own sidecars, and so that a camera GPS position in the raw file cannot override the new one) and never
overwrites an existing file; an existing sidecar is edited in place. `-P` and the backup setting
apply as in the time zone tool. Map tiles are cached in `TileCache` next to the settings file.

## Time shift tool

Fixes a camera clock that was wrong (wrong time set, or not switched to summer time), like Lightroom Classic's
*Edit Capture Time*. It works on the photos selected in the filmstrip, otherwise on all photos of the folder.

- **By a fixed amount:** later or earlier by days, hours, minutes and seconds.
- **By a reference photo:** select one photo whose correct time you know, click *Use selected photo*, type its
  correct time (`2024-07-15 14:30:00`, `2024-07-15 14:30` or `15.7.2024 14:30`); the difference is the shift.
  Then select the photos to shift (or none for the whole folder).
- **Read dates** shows the current and the new time of every file; the filmstrip marks the files that change with ⏱.
  **Apply** (or Ctrl+S) asks for confirmation, writes, re-reads and verifies. The shift then goes back to zero, so the
  same photos cannot be shifted twice by accident.

Every date that is present moves by the same amount: `DateTimeOriginal`, `CreateDate` and `ModifyDate` in EXIF, and
the XMP dates (`XMP-exif:DateTimeOriginal`, `XMP-xmp:CreateDate`/`ModifyDate`, `XMP-photoshop:DateCreated`) keeping
their zone suffix. Raw files are not modified: their dates go to the XMP sidecar (created with
`-o NAME.xmp -tagsFromFile @ -all` when missing), where Lightroom reads them. One ExifTool call with an `-execute`
block per file writes the absolute new values, so the preview shows exactly what is written. Time zone offsets are
not changed, so a shift across a summer/winter time change keeps the old offset. Videos are not shifted.

## Keywords tool

Hierarchical keywords like Lightroom Classic, for photos, raw files and MP4/MOV videos.

- **Keyword library** (center): your own list, kept in the settings. Search it, double-click a keyword (or *Assign to
  selection*) to give it to the selected filmstrip items. ✓ means all selected files have it, – some of them; the
  number counts the files of the folder. *Add keywords from this folder* collects the keywords the photos already have.
  *Import from Lightroom…* / *Export for Lightroom…* use Lightroom's keyword text file (Metadata → Import/Export
  Keywords: one keyword per line, one tab per level); synonyms (`{…}`) are skipped, `[…]` brackets removed.
- **Keywords of the selection** (right): type a new keyword (`Places|Europe|Norway` or `Places > Norway`, also added to
  the library) and *Add*, or remove one with ✕. Changes stay pending (bold) until **Save** (Ctrl+S) and its
  confirmation; the written files are re-read and verified.

What is written (Lightroom convention): the full path to `XMP-lr:HierarchicalSubject`, every level of it to
`XMP-dc:Subject`. Each value is added as `-TAG-=value -TAG+=value`, so it is never listed twice. Removing a keyword
removes its path, and from `dc:Subject` only the levels no other keyword of the file still uses. JPEG/TIFF files that
already have IPTC keywords get the same changes in `IPTC:Keywords` (UTF-8). Raw files are not modified: keywords go to
the XMP sidecar (created with `-o %d%f.xmp -tagsFromFile @ -all` when missing). MP4/MOV/M4V get XMP in the file;
MTS/M2TS/AVI cannot be written.

## Rating & caption tool

The **Rating & caption** tool sets the star rating (1–5), the color label, the title and the caption of the filmstrip
selection, as in Lightroom Classic.

- Click the stars or a color, or use Lightroom's keys: **0–5** stars, **6** red, **7** yellow, **8** green, **9** blue
  (purple has no key). A color that every selected file already has is removed. Each item shows its stars and label
  under the thumbnail. Nothing is written until **Save** (Ctrl+S) and its confirmation; values are read back to verify.
- Written to `XMP-xmp:Rating` and `XMP-xmp:Label`, which Lightroom reads (*Metadata → Read Metadata from Files*).
  Photos are written in place (and `EXIF:Rating`, as written by Windows Explorer, is kept in step when the photo has it),
  raw files through their XMP sidecar, MP4/MOV in place.
- **Title and caption**: the boxes show the selection's common text (or "differs"); **Set for selection** applies the
  edited box(es), an emptied box removes the text. Written to `XMP-dc:Title` and `XMP-dc:Description` (caption may have
  several lines; ExifTool's `-E` carries them), and to `IPTC:ObjectName` / `IPTC:Caption-Abstract` when the photo
  already has IPTC data.
- **Author and copyright** templates (Lightroom's metadata presets): name a template with author, copyright
  (`{year}` = current year), e-mail, website and phone, then **Apply to selection** sets them in one click (empty fields
  are left alone). Written to `XMP-dc:Creator`, `XMP-dc:Rights` and IPTC Core contact info
  (`XMP-iptcCore:CreatorWork*`), plus `IPTC:By-line` / `IPTC:CopyrightNotice` when the photo has IPTC. Templates are
  kept in the settings file.
- Labels use the names of Lightroom's default English label set (`Red`, `Yellow`, `Green`, `Blue`, `Purple`); Czech
  names written by a Czech Lightroom (`Červená` …) are recognized when reading. A label of a custom set is shown and kept.

## Address tool

Fills the IPTC location fields Lightroom Classic shows (**Sublocation, City, State/Province, Country, ISO country
code**) from each file's GPS position, using OpenStreetMap [Nominatim](https://nominatim.org/) (no API key).

- Scope: the selected items, otherwise the whole folder. **Look up addresses** asks Nominatim for every position, in
  the UI language (Czech or English place names). Following the Nominatim usage policy there is at most **one request
  per second**; positions within **100 m** of one already looked up reuse its address, and results are cached in
  `AddressCache.json` next to the settings file, so the same place is never asked twice.
- *Fill only empty fields* (default on) keeps values that are already there; off replaces them.
- The grid shows the current and the new address; **Save** (Ctrl+S) writes after a confirmation, then re-reads and
  verifies. Written as XMP: `XMP-iptcCore:Location`, `XMP-photoshop:City`, `XMP-photoshop:State`,
  `XMP-photoshop:Country`, `XMP-iptcCore:CountryCode`. Raw files go through their XMP sidecar, MP4/MOV in place.
- The Nominatim server can be changed with `NominatimUrl` in `settings.json` (empty = the public server).

The **GPS** tool has a **Find a place** box (same service): pick a result to move the map there and fill its
coordinates, then *Set* gives them to the selected items.

## Check tool

The **Check** tool looks at the photos of the current folder (optionally with subfolders) and lists, without changing
anything:

- photos **without capture date** (neither `DateTimeOriginal` nor `CreateDate`) and **without time zone** (no offset tag;
  raw files are read together with their XMP sidecar, as in the Time zone tool),
- photos whose **offset differs** from the one most photos of the folder have,
- photos whose **time is out of the series**: ordered by file number per camera model, a shot more than the tolerance
  (default 60 minutes) before the previous or after the next shot, while those two are in order. A raw file and its JPEG
  are one shot.

Clicking a row (or **Select all listed**) selects the photos in the filmstrip, to fix them in the **Time zone** or
**Time shift** tool.

## Duplicates tool

The **Duplicates** tool finds duplicate photos and videos in the current folder (optionally with subfolders) when you
press **Find**:

- **Identical files**: same size and same SHA-256 of the content. In each group the file with the plainest name (copies
  get ` (1)`, ` - kopie` …), then the oldest, is suggested to keep; the others are checked for removal.
- **Same capture time and camera**: `DateTimeOriginal` with sub-seconds and camera model (videos: QuickTime
  `CreateDate`) – re-exported or edited copies. Nothing is checked; decide yourself. The files of one shot
  (`P1.ORF` + `P1.JPG`) are never duplicates of each other.
- Clicking a row selects the file in the filmstrip. Checked files go to the recycle bin / trash after a confirmation;
  a group can never lose all its files. OneDrive online-only files are skipped (reading them would download them).

## Updates

At start PhotoTools asks GitHub at most once a day whether a newer release than the running
version exists (`api.github.com/repos/Ma1984/phototools/releases/latest`, drafts and
pre-releases are ignored). If there is one, a slim banner offers **Download** (opens the
release asset for your platform, or the release page), **Later** and **Skip this version**.
Settings → Updates has the on/off switch and a **Check now** button. Nothing is downloaded or
installed automatically, and the request carries only the `PhotoTools/x.y.z` user agent.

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
`-XMP-photoshop:DateCreated=…` with the offset appended.

## Notes

### `_original` backups and cleanup

With "Keep backups" on (the default), ExifTool leaves a copy of every modified file next to it, named
`<name>_original` (e.g. `P1010001.JPG_original`, or `P1010001.xmp_original` for a sidecar).

The **Backups** tool lists them for the open folder (with subfolders by default), with size, date and whether the
edited file still exists. Check the ones to handle, then:

- **Move checked backups to the recycle bin** once you are happy with the changes (Windows recycle bin; on Linux the
  desktop trash, `~/.local/share/Trash`), so even this step can be undone from the bin;
- or **Restore checked (undo changes)**: `exiftool -restore_original` puts each backup back over its file, undoing
  every change written since, and removes the backup.

Both ask for confirmation first. From the command line the same is
`exiftool -delete_original! -r "<dir>"` (permanent) and `exiftool -restore_original -r "<dir>"`.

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

Changing a folder zone, the default zone or the ambiguous-time policy re-plans immediately from the last scan without
re-reading the files.

### Language and theme

The UI is in English and Czech. *Language* and *Theme* are in the settings window and apply immediately, without a
restart:

- Language: *System default* (Czech when the operating system's UI language is Czech, otherwise English), English or
  Čeština. Saved as `Language` (`System`, `English`, `Czech`).
- Theme: *Follow system*, *Light*, *Dark* (near-black) or *Lightroom* (muted mid-grey, in the style of Lightroom
  Classic). Saved as `Theme` (`System`, `Light`, `Dark`, `Lightroom`).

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
`PHOTOTOOLS_SCREENSHOTS` to a folder to save a screenshot of the GPS tool there.

### Project layout

```
global.json                      SDK pin (11.0.1xx) and test runner
Directory.Build.props            net11.0, nullable, warnings as errors, analyzers
Directory.Packages.props         central package versions
PhotoTools.slnx
src/PhotoTools.Core/         no UI dependency: ExifTool runner, arg builders, JSON parser, planner, settings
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
