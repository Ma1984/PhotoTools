# PhotoTools

Adds what cameras leave out: the **time zone** and the **position** of photos and videos.

Cameras store the time without saying where it applies, so photos from a journey sort wrongly next to those from a phone. PhotoTools fills in the zone and puts photos on a map. It never changes anything else.

A desktop app for Windows and Linux in English and Czech, with a light and a dark theme.

**Download:** the [latest release](../../releases/latest). On Windows unpack the zip and run `PhotoTools.exe`; ExifTool is included. The program is not signed, so Windows may warn about an unknown publisher.

## How it works

1. **Open a folder.** Every photo shows its time zone and whether it has a position. A raw file and its JPEG are one photo.
2. **Set the zone** of the folder, for example `Asia/Kolkata`. Subfolders take it over. Each photo gets the offset that applied at that place when it was taken. With `Europe/Prague`, photos from January get +01:00 and photos from July +02:00; EXIF stores this offset, not the name of the zone.
3. **Place photos on the map**: drag them there, right-click the place, or type coordinates. All photos without a position can be dragged at once. Photos in a larger selection that already have a position keep it, unless you say otherwise. Or let PhotoTools match them with photos from your phone taken at the same time.
4. **Review and save.** The list shows every change before anything is written.

If photos were taken where the clock shows something else than the zone of the folder, PhotoTools says so. The choice stays yours.

## What is written

| Files | Time zone | Position |
|---|---|---|
| JPEG, HEIC, TIFF, DNG, PNG | EXIF `OffsetTime`, `OffsetTimeOriginal`, `OffsetTimeDigitized` | EXIF GPS; XMP only if it is already there |
| MP4, MOV, M4V, 3GP | QuickTime `CreationDate` and XMP `DateTimeOriginal` | XMP, QuickTime `GPSCoordinates` |
| Raw files (ORF, CR3, NEF, ARW, …) | XMP `DateTimeOriginal`, `DateCreated` in the sidecar `NAME.xmp` | XMP in the sidecar |

- A time zone that a file already has is **never changed**.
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
