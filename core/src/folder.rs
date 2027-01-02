//! What is in a folder: photos, raw files and videos, with a raw file and its JPEG as one item.

use serde::Serialize;
use std::collections::BTreeMap;
use std::path::{Path, PathBuf};

use crate::exiftool::usable_name;
use crate::save::TEMP_PREFIX;

#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum Kind {
    Photo,
    Raw,
    Video,
    /// A video format that cannot be written.
    VideoReadOnly,
}

pub fn kind(path: &Path) -> Option<Kind> {
    let ext = path.extension()?.to_str()?.to_ascii_lowercase();
    Some(match ext.as_str() {
        "jpg" | "jpeg" | "dng" | "tif" | "tiff" | "heic" | "heif" | "hif" | "png" => Kind::Photo,
        "orf" | "ori" | "cr2" | "cr3" | "crw" | "nef" | "nrw" | "arw" | "srf" | "sr2" | "rw2" | "rwl" | "raf" | "pef" | "srw" | "erf"
        | "3fr" | "iiq" | "x3f" | "mos" | "mrw" => Kind::Raw,
        "mp4" | "mov" | "m4v" | "3gp" | "3g2" => Kind::Video,
        "mts" | "m2ts" | "avi" => Kind::VideoReadOnly,
        _ => return None,
    })
}

/// The file that carries the metadata of a raw file.
pub fn sidecar(raw: &Path) -> PathBuf {
    let upper = raw.with_extension("XMP");
    let lower = raw.with_extension("xmp");
    if !lower.exists() && upper.exists() { upper } else { lower }
}

/// One photo as the user sees it.
#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct Item {
    pub name: String,
    /// Extensions of the files, for example `ORF+JPG`.
    pub badge: String,
    pub kind: Kind,
    /// One of the files is raw, also when a JPEG is shown for it.
    pub raw: bool,
    /// The file shown comes first.
    pub files: Vec<PathBuf>,
}

#[derive(Clone, Debug, Default, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Listing {
    pub items: Vec<Item>,
    /// Files that exist only in the cloud; opening them would download them.
    pub online_only: usize,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct Dir {
    pub name: String,
    pub path: PathBuf,
}

#[cfg(windows)]
fn attributes(m: &std::fs::Metadata) -> u32 {
    std::os::windows::fs::MetadataExt::file_attributes(m)
}

fn hidden(name: &str, _m: &std::fs::Metadata) -> bool {
    #[cfg(windows)]
    if attributes(_m) & (0x2 | 0x4) != 0 {
        return true;
    }
    name.starts_with('.') || name.starts_with(TEMP_PREFIX)
}

fn online_only(_m: &std::fs::Metadata) -> bool {
    #[cfg(windows)]
    return attributes(_m) & (0x1000 | 0x4_0000 | 0x40_0000) != 0;
    #[cfg(not(windows))]
    false
}

fn natural(a: &str, b: &str) -> std::cmp::Ordering {
    a.to_lowercase().cmp(&b.to_lowercase()).then_with(|| a.cmp(b))
}

pub fn dirs(path: &Path) -> std::io::Result<Vec<Dir>> {
    let mut v: Vec<Dir> = std::fs::read_dir(path)?
        .flatten()
        .filter_map(|e| {
            let m = std::fs::metadata(e.path()).ok()?;
            let name = e.file_name().to_str()?.to_string();
            (m.is_dir() && !hidden(&name, &m) && !name.starts_with('$') && usable_name(&e.path())).then(|| Dir { name, path: e.path() })
        })
        .collect();
    v.sort_by(|a, b| natural(&a.name, &b.name));
    Ok(v)
}

/// Lists a folder, optionally with its subfolders. A subfolder that cannot be read is left out.
pub fn list(path: &Path, subfolders: bool) -> std::io::Result<Listing> {
    let mut out = Listing::default();
    one(path, &mut out)?;
    if subfolders {
        // Links are not followed: they could lead in a circle.
        let mut todo: Vec<PathBuf> = plain_dirs(path);
        while let Some(dir) = todo.pop() {
            let _ = one(&dir, &mut out);
            todo.extend(plain_dirs(&dir));
        }
    }
    Ok(out)
}

fn plain_dirs(path: &Path) -> Vec<PathBuf> {
    let mut v = dirs(path).unwrap_or_default();
    v.retain(|d| std::fs::symlink_metadata(&d.path).is_ok_and(|m| m.is_dir()));
    v.into_iter().rev().map(|d| d.path).collect()
}

fn one(path: &Path, out: &mut Listing) -> std::io::Result<()> {
    let mut groups: BTreeMap<String, Vec<(Kind, PathBuf)>> = BTreeMap::new();
    for e in std::fs::read_dir(path)?.flatten() {
        let (p, name) = (e.path(), e.file_name());
        let (Some(kind), Some(name)) = (kind(&p), name.to_str()) else { continue };
        // Links are left out: replacing one would cut it off from its target.
        let Ok(m) = std::fs::symlink_metadata(&p) else { continue };
        if !m.is_file() || hidden(name, &m) || !usable_name(&p) {
            continue;
        }
        if online_only(&m) {
            out.online_only += 1;
            continue;
        }
        let stem = p.file_stem().unwrap_or_default().to_string_lossy().to_lowercase();
        groups.entry(stem).or_default().push((kind, p));
    }
    let mut items = vec![];
    for mut files in groups.into_values() {
        files.sort();
        let raws = files.iter().filter(|f| f.0 == Kind::Raw).count();
        let photos = files.iter().filter(|f| f.0 == Kind::Photo).count();
        // Only a clear pair belongs together; two raw files of one name do not.
        if raws == 1 && photos > 0 {
            let (pair, rest): (Vec<_>, Vec<_>) = files.into_iter().partition(|f| matches!(f.0, Kind::Raw | Kind::Photo));
            let (raw, mut photo): (Vec<_>, Vec<_>) = pair.into_iter().partition(|f| f.0 == Kind::Raw);
            photo.extend(raw);
            items.push(item(photo));
            files = rest;
        }
        items.extend(files.into_iter().map(|f| item(vec![f])));
    }
    items.sort_by(|a, b| natural(&a.name, &b.name));
    out.items.extend(items);
    Ok(())
}

fn item(files: Vec<(Kind, PathBuf)>) -> Item {
    let ext = |p: &Path| p.extension().unwrap_or_default().to_string_lossy().to_uppercase();
    let main = &files[0].1;
    Item {
        name: if files.len() > 1 { main.file_stem() } else { main.file_name() }.unwrap_or_default().to_string_lossy().into_owned(),
        badge: files.iter().rev().map(|f| ext(&f.1)).collect::<Vec<_>>().join("+"),
        kind: files[0].0,
        raw: files.iter().any(|f| f.0 == Kind::Raw),
        files: files.into_iter().map(|f| f.1).collect(),
    }
}

/// Opens a file in the application that the user has for it.
pub fn show(path: &Path) -> std::io::Result<()> {
    #[cfg(windows)]
    {
        use std::os::windows::ffi::OsStrExt;
        use windows::core::{w, PCWSTR};
        use windows::Win32::UI::{Shell::ShellExecuteW, WindowsAndMessaging::SW_SHOWNORMAL};
        let name: Vec<u16> = path.as_os_str().encode_wide().chain([0]).collect();
        // SAFETY: the name ends with a zero and lives until the call returns.
        let r = unsafe { ShellExecuteW(None, w!("open"), PCWSTR(name.as_ptr()), None, None, SW_SHOWNORMAL) };
        if r.0 as usize > 32 { Ok(()) } else { Err(std::io::Error::other("no application for this file")) }
    }
    #[cfg(not(windows))]
    std::process::Command::new(if cfg!(target_os = "macos") { "open" } else { "xdg-open" }).arg(path).spawn().map(|_| ())
}

/// How an editor is started with photos: a program gets them as arguments; an application bundle of macOS is
/// started by `open -a`, which hands them to it also when it runs already.
pub fn edit_command(editor: &Path, files: &[PathBuf]) -> std::process::Command {
    let bundle = editor.extension().is_some_and(|e| e.eq_ignore_ascii_case("app"));
    let mut c = if bundle {
        let mut c = std::process::Command::new("open");
        c.arg("-a").arg(editor);
        c
    } else {
        std::process::Command::new(editor)
    };
    c.args(files);
    if let Some(dir) = files.first().and_then(|f| f.parent()) {
        c.current_dir(dir);
    }
    c
}

/// Opens photos in the editor that the user chose.
pub fn edit(editor: &Path, files: &[PathBuf]) -> std::io::Result<()> {
    if editor.as_os_str().is_empty() {
        return Err(std::io::Error::other("no editor chosen"));
    }
    if !editor.exists() {
        return Err(std::io::Error::new(std::io::ErrorKind::NotFound, "the editor is not there any more"));
    }
    edit_command(editor, files).spawn().map(|_| ())
}

/// Shows a file in the file manager.
pub fn reveal(path: &Path) -> std::io::Result<()> {
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        let explorer = Path::new(&std::env::var_os("SystemRoot").unwrap_or_else(|| "C:\\Windows".into())).join("explorer.exe");
        // Explorer has its own rules for quotes; a name of a file cannot contain them.
        std::process::Command::new(explorer).raw_arg(format!("/select,\"{}\"", path.display())).spawn().map(|_| ())
    }
    #[cfg(not(windows))]
    show(path.parent().unwrap_or(path))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn an_editor_gets_the_photos() {
        let c = edit_command(Path::new("/opt/gimp/gimp"), &[PathBuf::from("/photos/a.orf"), PathBuf::from("/photos/b.jpg")]);
        assert_eq!(c.get_program(), "/opt/gimp/gimp");
        assert_eq!(c.get_args().collect::<Vec<_>>(), ["/photos/a.orf", "/photos/b.jpg"]);
        assert_eq!(c.get_current_dir(), Some(Path::new("/photos")));
        let c = edit_command(Path::new("/Applications/Adobe Photoshop 2026.App"), &[PathBuf::from("/p/a.jpg")]);
        assert_eq!(c.get_program(), "open");
        assert_eq!(c.get_args().collect::<Vec<_>>(), ["-a", "/Applications/Adobe Photoshop 2026.App", "/p/a.jpg"]);
        assert!(edit(Path::new(""), &[]).is_err());
        assert_eq!(edit(Path::new("/no/such/editor"), &[]).unwrap_err().kind(), std::io::ErrorKind::NotFound);
    }

    #[cfg(unix)]
    #[test]
    fn an_editor_is_started() {
        use std::os::unix::fs::PermissionsExt;
        let dir = tempfile::tempdir().unwrap();
        let (editor, out) = (dir.path().join("editor.sh"), dir.path().join("out.txt"));
        std::fs::write(&editor, format!("#!/bin/sh\nprintf '%s\\n' \"$@\" > '{}'\n", out.display())).unwrap();
        std::fs::set_permissions(&editor, std::fs::Permissions::from_mode(0o755)).unwrap();
        let photo = dir.path().join("a photo.orf");
        edit(&editor, &[photo.clone()]).unwrap();
        for _ in 0..100 {
            if std::fs::read_to_string(&out).is_ok_and(|s| !s.is_empty()) {
                break;
            }
            std::thread::sleep(std::time::Duration::from_millis(50));
        }
        assert_eq!(std::fs::read_to_string(&out).unwrap().trim_end(), photo.display().to_string());
    }

    #[test]
    fn pairs_filters_and_subfolders() {
        let dir = tempfile::tempdir().unwrap();
        std::fs::create_dir(dir.path().join("sub")).unwrap();
        for f in ["a.JPG", "a.orf", "b.jpg", "c.CR2", "d.mp4", "d.jpg", "e.nef", "e.orf", "e.jpg", "notes.txt", "a.xmp", ".hidden.jpg", "a.JPG_original", "sub/z.heic"] {
            std::fs::write(dir.path().join(f), "x").unwrap();
        }
        std::fs::write(dir.path().join(format!("{TEMP_PREFIX}1.jpg")), "x").unwrap();
        let show = |l: Listing| l.items.iter().map(|i| format!("{} {}", i.name, i.badge)).collect::<Vec<_>>();
        let top = ["a ORF+JPG", "b.jpg JPG", "c.CR2 CR2", "d.jpg JPG", "d.mp4 MP4", "e.jpg JPG", "e.nef NEF", "e.orf ORF"];
        assert_eq!(show(list(dir.path(), false).unwrap()), top);
        let all = show(list(dir.path(), true).unwrap());
        assert_eq!((all.len(), all.last().unwrap().as_str()), (9, "z.heic HEIC"));
        let a = &list(dir.path(), false).unwrap().items[0];
        assert!(a.files[0].ends_with("a.JPG") && a.files[1].ends_with("a.orf"));
        assert_eq!(dirs(dir.path()).unwrap().len(), 1);
        assert!(list(&dir.path().join("missing"), true).is_err());
    }

    #[cfg(unix)]
    #[test]
    fn links_are_left_out() {
        let dir = tempfile::tempdir().unwrap();
        std::fs::write(dir.path().join("a.jpg"), "x").unwrap();
        std::os::unix::fs::symlink("a.jpg", dir.path().join("b.jpg")).unwrap();
        std::os::unix::fs::symlink(".", dir.path().join("loop")).unwrap();
        assert_eq!(list(dir.path(), true).unwrap().items.len(), 1);
    }
}
