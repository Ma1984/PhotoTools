# Shotcase

A small photo and video browser for Windows and Linux, in the spirit of Adobe Bridge. It shows a folder of photos and videos, lets you sort them out with stars, flags, color labels and keywords, and fills in what cameras leave out: the **time zone** and the **position**.

Shotcase works on your folders as they are. There is no catalog and no import: everything goes into the files themselves, or into `.xmp` sidecars next to raw files, where Lightroom Classic, Lightroom with local folders, Bridge and other programs read it. It never edits the picture itself.

In English and Czech, with a light theme and a dark one in the colors of Lightroom.


![Shotcase](docs/screenshots/view.png)

## Download and first start

Get the [latest release](../../releases/latest).

**Windows 10 and 11:** unpack the zip anywhere and run `Shotcase.exe`. ExifTool is included; nothing is installed. Shotcase is not signed yet, so Windows shows *Windows protected your PC* the first time: click *More info* and then *Run anyway*. The file `SHA256SUMS.txt` of the release lets you check that the download is the one published here.

**Linux:** unpack the archive and run `shotcase`. It needs WebKitGTK 4.1 and ExifTool 13 or newer (on Debian and Ubuntu `libwebkit2gtk-4.1-0` and `libimage-exiftool-perl`; Ubuntu 22.04 ships an older ExifTool, so take the current one from [exiftool.org](https://exiftool.org) and choose it in the settings). Videos open in your player.

On the first start Shotcase asks for your home time zone, offers the one of your computer, and shows a short tour, which Help (F1) can start again.

## What it does

**Browse.** A folder tree with favorite folders, a grid, a list with columns, or a map. Everything is on one screen: the folders and filters on the left, the photos in the middle, and on the right only what belongs to the selected photos. Filters on the left count what the folder holds: what the photos lack (a position, a time zone, a copyright…), flags, stars, labels, kind, camera, lens, ISO, date and keywords. Several values of one filter can be chosen at once. Filters can be saved under a name. Space shows a photo large; videos play in the window and can be scrubbed by moving the mouse over their thumbnail. A raw file and its JPEG are one photo.

![Filters](docs/screenshots/filters.png)

**Sort out.** 0 to 5 give stars, P, X and U pick, reject or take the flag away, 6 to 9 give the color labels red, yellow, green and blue, as in Lightroom. Keywords live in a tree like in Lightroom Classic; `Animals > Birds > Blackbird` makes a keyword with its parents, and Ctrl+K gives keywords to all selected photos. The keyword library can be imported from Lightroom Classic and exported back.

**Time.** *Date and time* on the right says when the selected photos were taken and whether they have a time zone; one click gives them the zone of their folder. Each photo gets the offset that applied there when it was taken: with `Europe/Prague`, January photos get +01:00 and July photos +02:00. *Correct the time* fixes a camera clock that was wrong or set to another zone, by a fixed difference or from one photo whose right time you know. A zone a photo already has is never changed unless you correct its time.

**Fix folder.** Changes for many photos at once have a screen of their own: add the missing time zones (the zone of the folder and of each subfolder is set there, for example `Asia/Kolkata`), correct the camera clock, take positions from phone photos taken at the same time, or give your copyright to photos without one. On the right you see every change, photo by photo, and nothing is written until you save.

![Fix folder](docs/screenshots/fix-folder.png)

![Time](docs/screenshots/time.png)

**Position.** Drag photos onto the map on the right, right-click a place, or look for a city or coordinates; cities are known in many languages without a network. Favorite places put photos where you often take them with Alt+1 to Alt+9. The Map view shows where the photos of a folder and its subfolders were taken.

![Position](docs/screenshots/position.png)

![The dark theme](docs/screenshots/position-dark.png)

**Describe.** A title, a description and your copyright for the selected photos, written as Lightroom and Bridge read them (`dc:title`, `dc:description`, `dc:rights`, with the IPTC twins where a file has them). The copyright text is kept in the settings and given to photos with one click, never by itself.

**Archive check.** The shield next to Help and Settings lists the subfolders of a folder, such as years and months, with how many of their photos lack what you chose to watch: a position, a time zone and a copyright by default, an author, a title or description, keywords or stars if you want, and rejected photos. A click on a number opens the folder with those photos. The same choice decides what the status line and the *Missing* filter count.

![Archive check](docs/screenshots/overview.png)

**Edit elsewhere.** Choose your editor in the settings, such as Lightroom or Photoshop; the pencil, Ctrl+E or a double-click (if you want it so) opens the selected photos in it. Shotcase itself never changes the pixels.

**Tidy up.** Drag photos to another folder, create, rename and delete folders, and move photos to the trash. Their sidecars (`.xmp`, `.acr`) go with them.

## When things are written

- **Small edits are written at once:** stars, flags, labels, keywords and a position set by hand.
- **A time zone for the selected photos** is written at once too, and the line above the photos offers to undo it.
- **Changes for the whole folder are reviewed first:** in *Fix folder*, time zones, corrections of the time, positions from the phone and your copyright are listed photo by photo, and written only after you save them.
- Shotcase asks before it closes with changes that are not written yet.

## What is written

| Files | Time zone | Position | Stars, flags, labels, keywords |
|---|---|---|---|
| JPEG, HEIC, HEIF, TIFF, DNG, PNG | EXIF `OffsetTime`, `OffsetTimeOriginal`, `OffsetTimeDigitized` | EXIF GPS; XMP only if it is already there | XMP in the file |
| MP4, MOV, M4V, 3GP | QuickTime `CreationDate` and XMP `DateTimeOriginal` | XMP, QuickTime `GPSCoordinates` | XMP in the file |
| Raw files (ORF, CR3, NEF, ARW, RAF, …) | XMP `DateTimeOriginal`, `DateCreated` in the sidecar `NAME.xmp` | XMP in the sidecar | XMP in the sidecar |

- Stars, flags and labels are written as Lightroom Classic writes them: `xmp:Rating`, `xmpDM:pick` and `xmpDM:good`, and the label as its English name in `xmp:Label`. A Lightroom in another language shows such a label as white. Labels of Bridge and of a Czech or German Lightroom are read as their colors.
- Keywords go as paths into `lr:hierarchicalSubject` and as single names into `dc:subject`. IPTC `Keywords` are rewritten only where a file already has them.
- Raw files are **never written**; only their sidecar is. In Lightroom Classic use *Metadata › Read Metadata from Files* afterwards.
- Photos without a date, and from the hour that occurs twice when summer time ends, get no zone. For the latter you can choose summer or winter time in the settings.
- MTS and AVI cannot be written.

## Phones and cameras

Photos of an iPhone (HEIC, HEIF, ProRAW DNG) keep everything in the file, as Lightroom Classic does with them. Shotcase has been used on Olympus and iPhone photos; the tests cover samples of many other cameras (see *Safety*). Reports about other cameras are welcome.

On Windows, HEIC previews need the *HEIF Image Extensions* and iPhone videos (HEVC) the *HEVC Video Extensions* from the Microsoft Store. Without them such a file has no preview or does not play, but everything else works. ProRes videos never play in the window; double-click opens them in their program. On Linux HEIC previews need libheif (`heif-dec`).

## Safety

- ExifTool writes a **copy** next to the photo. The copy must have the same picture data and the same metadata except for the change you asked for. Only then does it take the place of the original, in one step.
- The original goes to the backups, outside the folder with photos. **Any save can be undone**, the latest one also later from the settings. On the same disk a backup needs no copying.
- **Backups do not grow for ever.** Backups older than 30 days are deleted when Shotcase starts, and the oldest go first when all of them take more than 20 GB; both can be changed in the settings, down to *for ever*. The latest save always stays. Small edits of one photo written at once, such as stars clicked several times, are joined into one backup after a day.
- A file that changed between the review and the save is left alone. So is a file that changed between a save and its undo.
- If anything fails, the photo stays as it was and is listed with the reason.

`core/tests/integrity.rs` tries to break this on Windows, Linux and macOS with every change:

- over 50 photos and videos from various cameras (the sample files of ExifTool) are saved and taken back, and compared byte by byte and as decoded pictures
- the program is killed at various moments of saving
- an ExifTool that cuts files short, changes one byte of the picture, or loses or adds a tag
- damaged files, write-protected files, strange names, files changed by another program, no room for backups

A power failure cannot be tested this way: data are written out to the disk before a photo is replaced, but the rest is up to the disk.

If your photos sit on a network drive or an external disk, backups are full copies on the disk of your user folder. Keep an eye on their size in the settings, or lower the limit.

## Privacy

Photos never leave your computer. Shotcase connects to the internet only for:

- **map tiles** from OpenStreetMap or OpenTopoMap, so the part of the map on the screen is known to them; tiles are kept for 30 days
- **the check for a new version** on GitHub at start, which can be turned off in the settings

Nothing else is sent, and there is no tracking.

## Reporting a problem

*Help › Report a problem* (also in the settings, and offered after an error or a crash) opens a short form. Shotcase adds its version, the system, the ExifTool version and the last errors, with names of photos and folders taken out; you see all of it and can change it. The report then opens as a new [issue on GitHub](../../issues) in your browser, where you send it with your GitHub account. Without an account, copy the text and send it another way.

## Keys

| Key | |
|---|---|
| Space or double click | Large picture, arrows go on |
| 0 … 5, P · X · U, 6 … 9 | Stars, flags, color labels |
| Ctrl+K | Add keywords to the selected photos |
| Ctrl+Shift+C, Ctrl+Shift+V | Copy the keywords of a photo to other photos |
| Ctrl+C, Ctrl+V | Copy a position to other photos |
| Alt+1 … Alt+9 | Place at a favorite place |
| Ctrl+Z, Ctrl+Y | Take back a step, repeat it |
| Del | Move the selected photos to the trash |
| F1 | Help, keys and the tour |
| Right click | All of this and more |

## Where things are

| | Windows | Linux |
|---|---|---|
| Settings | `%APPDATA%\PhotoTools\config.json` | `~/.config/PhotoTools/config.json` |
| Backups and caches | `%LOCALAPPDATA%\PhotoTools` | `~/.local/share/PhotoTools` |

The folders keep the earlier name of the program, PhotoTools, so that settings, favorites, keywords and backups carry over.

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
