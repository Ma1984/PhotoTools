//! Moving photos to another folder, with the files that belong to them, and making new folders.
//!
//! A photo moves whole or not at all: its raw file and JPEG, its XMP sidecar and ExifTool's `_original` copy go
//! together. A file of the same name in the target folder is never replaced; the photo then stays where it is.

use serde::Serialize;
use std::collections::HashSet;
use std::fs;
use std::path::{Path, PathBuf};

use crate::backup::{copy_checked, copy_mode};
use crate::folder;
use crate::save::{sync_dir, Issue, Problem};
use crate::{Error, Result};

#[derive(Debug, Default, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Moved {
    /// Photos that moved.
    pub photos: usize,
    /// Every file that moved, with its new path.
    pub files: Vec<(PathBuf, PathBuf)>,
    /// Photos that stayed, by their first file.
    pub issues: Vec<Issue>,
    pub cancelled: bool,
}

fn lower(p: &Path) -> String {
    p.file_name().unwrap_or_default().to_string_lossy().to_lowercase()
}

fn stem(p: &Path) -> String {
    p.file_stem().unwrap_or_default().to_string_lossy().to_lowercase()
}

/// Files that other programs keep next to a photo: XMP sidecars (Lightroom, darktable), `.acr` with the masks of
/// Lightroom and Camera Raw, `.dop` of DxO, `.pp3` of RawTherapee, `.aae` with the edits of an iPhone, and `.thm`, the
/// thumbnail that a camera writes next to a video.
const SIDECARS: [&str; 6] = ["xmp", "acr", "dop", "pp3", "aae", "thm"];

/// Files next to a photo that belong to it: `name.xmp` and the like, `stem.xmp` and the like when no other photo has
/// that stem, and `name_original`.
pub fn companions(files: &[PathBuf]) -> Vec<PathBuf> {
    let Some(dir) = files.first().and_then(|f| f.parent()) else { return vec![] };
    let Ok(entries) = fs::read_dir(dir) else { return vec![] };
    let all: Vec<PathBuf> = entries.flatten().map(|e| e.path()).filter(|p| p.is_file()).collect();
    let mine: HashSet<String> = files.iter().map(|f| lower(f)).collect();
    let stems: HashSet<String> = files.iter().map(|f| stem(f)).collect();
    // A sidecar named by the stem only is shared by every photo of that stem; it moves only when it is not shared.
    let shared: HashSet<String> =
        all.iter().filter(|p| folder::kind(p).is_some() && !mine.contains(&lower(p)) && stems.contains(&stem(p))).map(|p| stem(p)).collect();
    let mut out: Vec<PathBuf> = all
        .into_iter()
        .filter(|p| {
            let name = lower(p);
            if mine.contains(&name) {
                return false;
            }
            let ext = p.extension().unwrap_or_default().to_string_lossy().to_lowercase();
            let sidecar = SIDECARS.contains(&ext.as_str());
            let by_name = files.iter().any(|f| (sidecar && name == format!("{}.{ext}", lower(f))) || name == lower(f) + "_original");
            let by_stem = sidecar && stems.contains(&stem(p)) && !shared.contains(&stem(p));
            by_name || by_stem
        })
        .collect();
    out.sort();
    out
}

/// Whether another program holds the file open (Windows: a virus scanner, the thumbnail cache, a viewer).
fn in_use(e: &std::io::Error) -> bool {
    cfg!(windows) && matches!(e.raw_os_error(), Some(5 | 32 | 33))
}

/// Tries again for a while when the file is in use: such locks usually go away within moments.
pub(crate) fn patiently(mut step: impl FnMut() -> std::io::Result<()>) -> std::io::Result<()> {
    let mut tries = 0;
    loop {
        match step() {
            Err(e) if in_use(&e) && tries < 20 => {
                tries += 1;
                std::thread::sleep(std::time::Duration::from_millis(150));
            }
            done => return done,
        }
    }
}

/// Moves one file; across disks it is copied, checked and then deleted.
fn move_file(from: &Path, to: &Path) -> std::io::Result<()> {
    if fs::symlink_metadata(to).is_ok() {
        return Err(std::io::Error::from(std::io::ErrorKind::AlreadyExists));
    }
    match patiently(|| fs::rename(from, to)) {
        Ok(()) => return Ok(()),
        Err(e) if in_use(&e) => return Err(e),
        Err(_) => {}
    }
    copy_checked(from, to)?;
    copy_mode(from, to);
    if let Err(e) = patiently(|| fs::remove_file(from)) {
        let _ = fs::remove_file(to);
        return Err(e);
    }
    Ok(())
}

/// Moves photos, each given by its files, into the folder `to`. `progress` gets the photos done and their total;
/// `stop` ends the work after the photo in progress.
pub fn run(items: &[Vec<PathBuf>], to: &Path, stop: &dyn Fn() -> bool, progress: &dyn Fn(usize, usize)) -> Result<Moved> {
    if !to.is_dir() {
        return Err(Error::Io { path: to.display().to_string(), text: "not a folder".into() });
    }
    let mut out = Moved::default();
    let target = to.canonicalize().map_err(|e| Error::io(to, e))?;
    for (n, files) in items.iter().enumerate() {
        if stop() {
            out.cancelled = true;
            break;
        }
        progress(n, items.len());
        let Some(first) = files.first() else { continue };
        let issue = |problem| Issue { path: first.clone(), problem };
        if files.iter().any(|f| fs::symlink_metadata(f).is_err()) {
            out.issues.push(issue(Problem::Missing));
            continue;
        }
        // Already there.
        if first.parent().and_then(|d| d.canonicalize().ok()).as_deref() == Some(&target) {
            continue;
        }
        let all: Vec<PathBuf> = files.iter().cloned().chain(companions(files)).collect();
        let pairs: Vec<(PathBuf, PathBuf)> = all.iter().map(|f| (f.clone(), to.join(f.file_name().unwrap_or_default()))).collect();
        if let Some((_, there)) = pairs.iter().find(|(_, t)| fs::symlink_metadata(t).is_ok()) {
            out.issues.push(issue(Problem::Exists { name: there.file_name().unwrap_or_default().to_string_lossy().into() }));
            continue;
        }
        let mut done = vec![];
        let mut failed = None;
        for (from, there) in &pairs {
            match move_file(from, there) {
                Ok(()) => done.push((from.clone(), there.clone())),
                Err(e) => {
                    failed = Some(e);
                    break;
                }
            }
        }
        match failed {
            None => {
                out.photos += 1;
                out.files.extend(done);
            }
            Some(e) => {
                // What moved goes back, so that the photo stays whole.
                for (from, there) in done.iter().rev() {
                    let _ = move_file(there, from);
                }
                out.issues.push(issue(Problem::Failed { text: e.to_string() }));
            }
        }
    }
    progress(items.len(), items.len());
    sync_dir(to);
    Ok(out)
}

/// Moves files back where they were, the last first. A file whose old place is taken stays.
pub fn back(files: &[(PathBuf, PathBuf)]) -> Vec<Issue> {
    let mut issues = vec![];
    for (old, new) in files.iter().rev() {
        if let Err(e) = move_file(new, old) {
            let problem = match e.kind() {
                std::io::ErrorKind::NotFound => Problem::Missing,
                std::io::ErrorKind::AlreadyExists => Problem::Exists { name: old.file_name().unwrap_or_default().to_string_lossy().into() },
                _ => Problem::Failed { text: e.to_string() },
            };
            issues.push(Issue { path: new.clone(), problem });
        }
    }
    if let Some(dir) = files.first().and_then(|f| f.0.parent()) {
        sync_dir(dir);
    }
    issues
}

#[derive(Debug, Default, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Deleted {
    /// Photos that went to the trash.
    pub photos: usize,
    /// Every file that went.
    pub files: Vec<PathBuf>,
    /// Photos that stayed, by their first file.
    pub issues: Vec<Issue>,
}

/// Puts photos, each given by its files, with their sidecars and `_original` copies into the trash by `discard`.
/// A photo goes whole: its files are discarded together.
pub fn delete(items: &[Vec<PathBuf>], discard: &dyn Fn(&[PathBuf]) -> std::io::Result<()>, progress: &dyn Fn(usize, usize)) -> Deleted {
    let mut out = Deleted::default();
    for (n, files) in items.iter().enumerate() {
        progress(n, items.len());
        let Some(first) = files.first() else { continue };
        if files.iter().any(|f| fs::symlink_metadata(f).is_err()) {
            out.issues.push(Issue { path: first.clone(), problem: Problem::Missing });
            continue;
        }
        let mut all = files.clone();
        all.extend(companions(files));
        match discard(&all) {
            Ok(()) => {
                out.photos += 1;
                out.files.extend(all);
            }
            Err(e) => out.issues.push(Issue { path: first.clone(), problem: Problem::Failed { text: e.to_string() } }),
        }
    }
    progress(items.len(), items.len());
    out
}

/// Gives a folder another name; returns its new path. An existing folder or file of that name is never replaced.
pub fn rename_dir(path: &Path, name: &str) -> Result<PathBuf> {
    let parent = path.parent().ok_or_else(|| Error::Io { path: path.display().to_string(), text: "a disk cannot be renamed".into() })?;
    let to = parent.join(name);
    if !good_name(name) {
        return Err(Error::Io { path: to.display().to_string(), text: "this name cannot be used for a folder".into() });
    }
    if !path.is_dir() {
        return Err(Error::Io { path: path.display().to_string(), text: "not a folder".into() });
    }
    let same = path.file_name().is_some_and(|n| n.to_string_lossy().to_lowercase() == name.to_lowercase());
    // Only the case of the letters changes: on Windows and macOS that is the same folder.
    if fs::symlink_metadata(&to).is_ok() && !same {
        return Err(Error::Io { path: to.display().to_string(), text: std::io::Error::from(std::io::ErrorKind::AlreadyExists).to_string() });
    }
    patiently(|| fs::rename(path, &to)).map_err(|e| Error::io(path, e))?;
    Ok(to)
}

/// A path inside `old` as it is inside `new` now; `None` for paths outside it.
pub fn moved_path(path: &str, old: &Path, new: &Path) -> Option<String> {
    let rest = Path::new(path).strip_prefix(old).ok()?;
    let p = if rest.as_os_str().is_empty() { new.to_path_buf() } else { new.join(rest) };
    Some(p.display().to_string())
}

/// Whether a name can be given to a new folder on any system.
pub fn good_name(name: &str) -> bool {
    const RESERVED: [&str; 22] = [
        "con", "prn", "aux", "nul", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9", "lpt1", "lpt2", "lpt3", "lpt4",
        "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
    ];
    let base = name.split('.').next().unwrap_or("").trim().to_lowercase();
    !name.trim().is_empty()
        && name == name.trim()
        && !name.ends_with('.')
        && name != "."
        && name != ".."
        && name.chars().count() <= 200
        && !name.chars().any(|c| c.is_control() || "<>:\"/\\|?*".contains(c))
        && !RESERVED.contains(&base.as_str())
}

/// Makes a new folder inside `parent` and returns its path.
pub fn make_dir(parent: &Path, name: &str) -> Result<PathBuf> {
    let path = parent.join(name);
    if !good_name(name) {
        return Err(Error::Io { path: path.display().to_string(), text: "this name cannot be used for a folder".into() });
    }
    fs::create_dir(&path).map_err(|e| Error::io(&path, e))?;
    Ok(path)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn files(dir: &Path, names: &[&str]) {
        for n in names {
            fs::write(dir.join(n), n.as_bytes()).unwrap();
        }
    }

    fn names(dir: &Path) -> Vec<String> {
        let mut v: Vec<String> = fs::read_dir(dir).unwrap().flatten().map(|e| e.file_name().to_string_lossy().into()).collect();
        v.sort();
        v
    }

    #[test]
    fn deletes_photos_whole() {
        let d = tempfile::tempdir().unwrap();
        files(d.path(), &["a.ORF", "a.jpg", "a.xmp", "a.jpg_original", "b.jpg", "c.jpg", "locked.jpg"]);
        let p = |n: &str| d.path().join(n);
        let items = vec![vec![p("a.jpg"), p("a.ORF")], vec![p("b.jpg")], vec![p("gone.jpg")], vec![p("locked.jpg")]];
        let discard = |f: &[PathBuf]| {
            if f.iter().any(|x| x.ends_with("locked.jpg")) {
                return Err(std::io::Error::other("in use"));
            }
            f.iter().try_for_each(fs::remove_file)
        };
        let r = delete(&items, &discard, &|_, _| ());
        assert_eq!(r.photos, 2);
        assert_eq!(r.files.len(), 5);
        assert_eq!(names(d.path()), ["c.jpg", "locked.jpg"]);
        assert_eq!(r.issues.iter().map(|i| i.problem.clone()).collect::<Vec<_>>(), [Problem::Missing, Problem::Failed { text: "in use".into() }]);
    }

    #[test]
    fn renames_folders() {
        let d = tempfile::tempdir().unwrap();
        let a = d.path().join("a");
        fs::create_dir_all(a.join("inside")).unwrap();
        fs::create_dir(d.path().join("taken")).unwrap();
        let b = rename_dir(&a, "Léto 2026").unwrap();
        assert!(b.join("inside").is_dir() && !a.exists());
        assert!(rename_dir(&b, "taken").is_err(), "never over another folder");
        assert!(rename_dir(&b, "bad/name").is_err());
        assert!(rename_dir(&d.path().join("none"), "x").is_err());
        assert_eq!(rename_dir(&b, "léto 2026").unwrap(), d.path().join("léto 2026"), "only the case changes");
        let (old, new) = (Path::new("/p/Léto"), Path::new("/p/Summer"));
        assert_eq!(moved_path("/p/Léto/07", old, new).as_deref(), Some(new.join("07").display().to_string().as_str()));
        assert_eq!(moved_path("/p/Léto", old, new).as_deref(), Some("/p/Summer"));
        assert_eq!(moved_path("/p/Létoo", old, new), None);
        assert_eq!(moved_path("/q", old, new), None);
    }

    #[test]
    fn companions_go_with_their_photo() {
        let d = tempfile::tempdir().unwrap();
        files(d.path(), &["a.ORF", "a.jpg", "a.xmp", "a.ACR", "a.jpg_original", "b.cr2", "b.cr2.xmp", "b.cr2.dop", "b.cr2.pp3", "b.txt", "c.jpg", "c.mp4", "c.xmp", "c.acr", "d.txt", "i.heic", "i.aae", "m.mp4", "m.thm"]);
        let p = |n: &str| d.path().join(n);
        let show = |v: Vec<PathBuf>| v.iter().map(|f| lower(f)).collect::<Vec<_>>();
        assert_eq!(show(companions(&[p("a.jpg"), p("a.ORF")])), ["a.acr", "a.jpg_original", "a.xmp"]);
        assert_eq!(show(companions(&[p("b.cr2")])), ["b.cr2.dop", "b.cr2.pp3", "b.cr2.xmp"]);
        assert_eq!(show(companions(&[p("i.heic")])), ["i.aae"]);
        assert_eq!(show(companions(&[p("m.mp4")])), ["m.thm"]);
        // c.xmp and c.acr are shared by two photos and stay.
        assert!(companions(&[p("c.jpg")]).is_empty());
    }

    #[test]
    fn moves_photos_whole() {
        let d = tempfile::tempdir().unwrap();
        let to = d.path().join("to");
        fs::create_dir(&to).unwrap();
        files(d.path(), &["a.orf", "a.jpg", "a.xmp", "b.jpg", "c.jpg", "e.jpg"]);
        files(&to, &["b.jpg"]);
        let p = |n: &str| d.path().join(n);
        let items = vec![vec![p("a.jpg"), p("a.orf")], vec![p("b.jpg")], vec![p("c.jpg")], vec![p("gone.jpg")], vec![to.join("b.jpg")]];
        let seen = std::cell::Cell::new(0);
        let r = run(&items, &to, &|| false, &|done, _| seen.set(done)).unwrap();
        assert_eq!(seen.get(), 5);
        assert_eq!(r.photos, 2);
        assert_eq!(r.files.len(), 4);
        assert!(r.files.contains(&(p("a.xmp"), to.join("a.xmp"))));
        assert_eq!(names(&to), ["a.jpg", "a.orf", "a.xmp", "b.jpg", "c.jpg"]);
        assert_eq!(names(d.path()), ["b.jpg", "e.jpg", "to"]);
        // The photo of the same name was not replaced.
        assert_eq!(fs::read(to.join("b.jpg")).unwrap(), b"b.jpg");
        assert_eq!(r.issues.len(), 2);
        assert_eq!(r.issues[0].problem, Problem::Exists { name: "b.jpg".into() });
        assert_eq!(r.issues[1].problem, Problem::Missing);
        assert!(run(&items, &d.path().join("none"), &|| false, &|_, _| ()).is_err());
        let stopped = run(&[vec![p("e.jpg")]], &to, &|| true, &|_, _| ()).unwrap();
        assert!(stopped.cancelled && p("e.jpg").exists());
        // And back, except where the old place is taken now.
        files(d.path(), &["c.jpg"]);
        let issues = back(&r.files);
        assert_eq!(names(d.path()), ["a.jpg", "a.orf", "a.xmp", "b.jpg", "c.jpg", "e.jpg", "to"]);
        assert_eq!(names(&to), ["b.jpg", "c.jpg"]);
        assert_eq!(issues.len(), 1);
        assert_eq!(issues[0].problem, Problem::Exists { name: "c.jpg".into() });
    }

    #[test]
    fn a_clash_of_a_companion_keeps_the_photo() {
        let d = tempfile::tempdir().unwrap();
        let to = d.path().join("to");
        fs::create_dir(&to).unwrap();
        files(d.path(), &["a.orf", "a.xmp"]);
        files(&to, &["a.xmp"]);
        let r = run(&[vec![d.path().join("a.orf")]], &to, &|| false, &|_, _| ()).unwrap();
        assert_eq!(r.photos, 0);
        assert!(d.path().join("a.orf").exists() && d.path().join("a.xmp").exists());
    }

    #[test]
    fn never_replaces_a_file() {
        let d = tempfile::tempdir().unwrap();
        files(d.path(), &["a.jpg"]);
        let (from, to) = (d.path().join("a.jpg"), d.path().join("b.jpg"));
        move_file(&from, &to).unwrap();
        assert!(!from.exists() && fs::read(&to).unwrap() == b"a.jpg");
        files(d.path(), &["c.jpg"]);
        assert!(move_file(&d.path().join("c.jpg"), &to).is_err());
    }

    #[test]
    fn folder_names() {
        let d = tempfile::tempdir().unwrap();
        for good in ["Léto 2026", "a.b", "Výlet – Šumava"] {
            assert!(good_name(good), "{good}");
        }
        for bad in ["", " ", "a/b", "a\\b", "..", ".", "con", "NUL.txt", "a:", "x.", " x", "a?"] {
            assert!(!good_name(bad), "{bad}");
        }
        let made = make_dir(d.path(), "Nová").unwrap();
        assert!(made.is_dir());
        assert!(make_dir(d.path(), "Nová").is_err());
        assert!(make_dir(d.path(), "a/b").is_err());
    }
}
