# Shotcase

_Formerly PhotoTools (until 0.16)._

Adds what cameras leave out: the **time zone** and the **position** of photos and videos.

Cameras store the time without saying where it applies, so photos from a journey sort wrongly next to those from a phone. Shotcase fills in the zone, corrects a clock that was wrong, and puts photos on a map. It never changes anything else.

It is a companion to photo editors that lack these things, such as Lightroom with local folders, which has no map of the whole collection and only a flat list of keywords. Shotcase also adds **keywords** in a tree, as Lightroom Classic does.

A desktop app for Windows and Linux in English and Czech, with a light and a dark theme.

**Download:** the [latest release](../../releases/latest). On Windows unpack the zip and run `Shotcase.exe`; ExifTool is included. The program is not signed, so Windows may warn about an unknown publisher.

## How it works

1. **Open a folder.** Every photo shows its time zone and whether it has a position. A raw file and its JPEG are one photo.
2. **Set the zone** of the folder, for example `Asia/Kolkata`. Subfolders take it over, unless they have their own; with *With subfolders* each subfolder is listed with its zone and can get another one. A zone taken over from a parent folder never questions a zone that a photo already has, and where phone photos of a subfolder show another zone, nothing is added until you choose. Each photo gets the offset that applied at that place when it was taken. With `Europe/Prague`, photos from January get +01:00 and photos from July +02:00; EXIF stores this offset, not the name of the zone.
3. **Place photos on the map**: drag them there, right-click the place, or look for a city or coordinates. Cities are known in many languages and need no network. All photos without a position can be dragged at once. Photos in a larger selection that already have a position keep it, unless you say otherwise. Or let Shotcase match them with photos taken at the same time by your phone, from one folder or from all favorite folders.
4. **Review and save.** The list shows every change before anything is written.

If photos were taken where the clock shows something else than the zone of the folder, Shotcase says so. The choice stays yours.

**Order by time** shows the photos as a phone or a photo service will sort them: by the moment they were taken, whatever the time zone, with the changes you are about to save.

| Key | |
|---|---|
| Space or double click | Large picture, arrows go on |
| Ctrl+C, Ctrl+V | Copy a position to other photos |
| Delete | Remove the position |
| Alt+1 … Alt+9 | Place at a favorite place |
| Ctrl+Z, Ctrl+Y | Take back a step that is not saved yet, repeat it |
| Ctrl+K | Add keywords to the selected photos |
| Ctrl+Shift+C, Ctrl+Shift+V | Copy the keywords of a photo to other photos |
| Ctrl+S | Review and save |
| Right click | All of this and more |

## Correcting the time

*Correct the time* is for photos that a phone or a photo service puts in the wrong order, including photos already exported from an editor. It works for the selected photos, or for the cameras of the folder that you tick, because every camera has its own clock. Say where the photos were taken and what the camera showed:

- **the right local time**, only the zone in the file is wrong or missing: the time stays and the zone changes
- **the time of another zone**, for example from home: 08:30 +02:00 becomes 12:00 +05:30
- **a wrong time**: move it by hand, or set the right time of one photo and the others move by the same difference

No phone photo and no position is needed. If there are positions, Shotcase also points out photos whose zone does not fit their place.

## Map of photos

See where the photos of a folder were taken, subfolders included. The map starts with the open folder; while it is open, a click on a folder on the left shows the photos of that folder. Click a number to see the photos of that place and to open their folder. The bars below show years and months; a click leaves only those photos on the map. The line at the top says how many photos have a position and opens those that have none.

The folders are only read. What was found is remembered, so the next time only new and changed photos are read.

**Favorite places** put the selected photos where you often take them with one click, or with Alt+1 to Alt+9. Save one from the position of a photo, from a found city, or by right-clicking the map with nothing selected; the name of the nearest town is offered. Right-click a place to rename or move it. Their names stay in the settings and are never written to photos.

## Keywords

Select photos and the panel shows their keywords; one that only some of them have shows how many, and a click gives it to all. Type to add one: the library and the keywords of the folder are offered, and `Animals > Birds > Blackbird` makes a new keyword with its parents. The library can be imported from Lightroom Classic (*Metadata › Export Keywords*) and exported back, in the settings.

Photos get each keyword as a path in `lr:hierarchicalSubject`, which Lightroom Classic reads, and every name on the path in `dc:subject`, which Lightroom with local folders and other programs read. IPTC `Keywords` are rewritten only where a file already has them.

## Stars, flags and color labels

In *View*, 0 to 5 give stars, P, X and U pick, reject or take the flag away, and 6 to 9 give the color labels red, yellow, green and blue, as in Lightroom; purple is in the panel. The same key again takes a label away. Filters find photos by stars and by label.

They are written as Lightroom Classic writes them: `xmp:Rating`, `xmpDM:pick` and `xmpDM:good`, and the label as its English name in `xmp:Label` (`Red`, `Yellow`, `Green`, `Blue`, `Purple`). Lightroom knows a label only by that text, so a Lightroom in another language shows it as a white label. Labels of Bridge and of a Czech or German Lightroom are read as their colors, and are kept until you change them.

## Phones and cameras

Photos of an iPhone (HEIC, HEIF, DNG) keep everything in the file, as Lightroom Classic does with them. Olympus raw files (ORF) get a sidecar. HEIC previews need the system decoder: on Windows the *HEIF Image Extensions* and *HEVC Video Extensions* from the Microsoft Store, on Linux libheif (`heif-dec`). Without them a HEIC photo has no preview, but everything else works.

## What is written

| Files | Time zone | Position |
|---|---|---|
| JPEG, HEIC, HEIF, TIFF, DNG, PNG | EXIF `OffsetTime`, `OffsetTimeOriginal`, `OffsetTimeDigitized` | EXIF GPS; XMP only if it is already there |
| MP4, MOV, M4V, 3GP | QuickTime `CreationDate` and XMP `DateTimeOriginal` | XMP, QuickTime `GPSCoordinates` |
| Raw files (ORF, CR3, NEF, ARW, …) | XMP `DateTimeOriginal`, `DateCreated` in the sidecar `NAME.xmp` | XMP in the sidecar |

- A time zone that a file already has is **never changed**, unless you correct the time of that photo.
- Correcting the time changes the date of taking and of digitizing with their zones, wherever the file has them: EXIF, XMP and IPTC. The date of the last edit stays.
- Raw files are **never written**. For Lightroom Classic, use *Metadata › Read Metadata from File* afterwards.
- Photos without a date, and from the hour that occurs twice when summer time ends, are left out. For the latter you can choose summer or winter time in the settings.
- MTS and AVI cannot be written.

## Safety

- ExifTool writes a **copy** next to the photo. The copy must have the same picture data and the same metadata except for the change you confirmed. Only then does it take the place of the original, in one step.
- The original goes to the backups, outside the folder with photos. **Any save can be undone**, the latest one also later from the settings. On the same disk a backup needs no copying; it takes the space of the original until you delete it.
- A file that changed between the review and the save is left alone. So is a file that changed between a save and its undo.
- If anything fails, the photo stays as it was and is listed with the reason.

`core/tests/integrity.rs` tries to break this on Windows, Linux and macOS with every change:

- over 50 photos and videos from various cameras are saved and taken back, and compared byte by byte and as decoded pictures
- the program is killed at various moments of saving
- an ExifTool that cuts files short, changes one byte of the picture, or loses or adds a tag
- damaged files, write-protected files, strange names, files changed by another program, no room for backups

A power failure cannot be tested this way: data are written out to the disk before a photo is replaced, but the rest is up to the disk.

## Where things are

| | Windows | Linux |
|---|---|---|
| Settings | `%APPDATA%\PhotoTools\config.json` | `~/.config/PhotoTools/config.json` |
| Backups and caches | `%LOCALAPPDATA%\PhotoTools` | `~/.local/share/PhotoTools` |

The folders keep the old name PhotoTools, so that nothing is lost after the rename.

The map comes from OpenStreetMap or OpenTopoMap, so the part of the map on the screen is known to them. Photos never leave the computer.

## Development

| Folder | Content |
|---|---|
| `core/` | All logic without any UI. Returns codes instead of sentences. |
| `app/` | Tauri shell connecting the core and the UI. |
| `ui/` | HTML, CSS and JavaScript without a build step. All texts are in `i18n.js`. |
| `e2e/` | Drives the real application window. |

Tests need [ExifTool](https://exiftool.org) on the `PATH` or its location in `EXIFTOOL`. `PHOTOTOOLS_SAMPLES` can name a folder with photos of many cameras, for example `t/images` of the ExifTool sources.

    cargo test

The application (Linux needs `libwebkit2gtk-4.1-dev`):

    cargo run -p phototools
    cargo build --release -p phototools --features custom-protocol

End-to-end test (Linux needs `tauri-driver` and `WebKitWebDriver`):

    node e2e/run.mjs target/debug/phototools

A release is made by running the *CI* workflow by hand on `main`. The version comes from `app/Cargo.toml`, the notes from `docs/releases/`.

## License

[MIT](LICENSE). Other software and data in use: [THIRD-PARTY.md](THIRD-PARTY.md).
