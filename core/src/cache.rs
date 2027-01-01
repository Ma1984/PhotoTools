//! What ExifTool said about files, kept on disk, so that a folder that did not change opens without reading it again.
//!
//! One file for each folder holds the answers of ExifTool for the files in it, with the size and time of each file
//! and of its sidecar. A file that changed since, for example in Lightroom, is read again. The answers are kept as
//! ExifTool gave them and turned into facts each time, so that the facts never lag behind the code that reads them.

use serde::{Deserialize, Serialize};
use serde_json::{Map, Value};
use std::collections::{BTreeMap, HashMap};
use std::io::Write;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering::Relaxed};
use std::sync::Mutex;
use std::time::UNIX_EPOCH;

/// Grows when the stored answers change their meaning.
const VERSION: u32 = 1;

/// Size and modification time in nanoseconds, and a number that changes when the file is replaced even if its
/// time is set back; `None` for a file that is not there.
pub type State = Option<(u64, u64, u64)>;

pub fn state(path: &Path) -> State {
    let m = std::fs::metadata(path).ok()?;
    let time = m.modified().ok().and_then(|t| t.duration_since(UNIX_EPOCH).ok()).map_or(0, |d| d.as_nanos() as u64);
    #[cfg(unix)]
    let other = {
        use std::os::unix::fs::MetadataExt;
        (m.ctime() as u64).wrapping_mul(1_000_000_000).wrapping_add(m.ctime_nsec() as u64) ^ m.ino().rotate_left(32)
    };
    #[cfg(windows)]
    let other = std::os::windows::fs::MetadataExt::creation_time(&m);
    #[cfg(not(any(unix, windows)))]
    let other = 0;
    Some((m.len(), time, other))
}

/// The answers for one file.
#[derive(Clone, Debug, Default, PartialEq, Serialize, Deserialize)]
pub struct Answer {
    /// States of the file and of its sidecar when they were read.
    pub file: State,
    pub side: State,
    pub main: Map<String, Value>,
    pub sidecar: Option<Map<String, Value>>,
}

#[derive(Debug, Default, Serialize, Deserialize)]
struct Stored {
    key: String,
    folder: PathBuf,
    /// By the name of the file.
    files: BTreeMap<String, Answer>,
}

#[derive(Debug)]
pub struct Cache {
    dir: PathBuf,
    /// Answers of another version of PhotoTools or of another ExifTool are not used.
    key: String,
    /// One writer at a time, so that two readers of one folder do not lose each other's answers.
    writing: Mutex<()>,
}

impl Cache {
    /// `tags` are the arguments that ExifTool reads with and `exiftool` its program.
    pub fn new(dir: impl Into<PathBuf>, tags: &[&str], exiftool: &Path) -> Cache {
        let program = state(exiftool).map_or(String::new(), |(s, t, _)| format!("{s}-{t}"));
        let key = format!("{VERSION} {} {}", blake3::hash(tags.join(" ").as_bytes()).to_hex(), program);
        Cache { dir: dir.into(), key, writing: Mutex::new(()) }
    }

    /// Both keep the same answers.
    pub fn same(&self, other: &Cache) -> bool {
        self.dir == other.dir && self.key == other.key
    }

    fn file(&self, folder: &Path) -> PathBuf {
        let id = blake3::hash(folder.as_os_str().as_encoded_bytes()).to_hex();
        self.dir.join(format!("{}.json", &id[..32]))
    }

    fn load(&self, folder: &Path) -> BTreeMap<String, Answer> {
        let stored: Option<Stored> = std::fs::read(self.file(folder)).ok().and_then(|d| serde_json::from_slice(&d).ok());
        stored.filter(|s| s.key == self.key && s.folder == folder).map(|s| s.files).unwrap_or_default()
    }

    /// The answers that still hold, by the path of the file. `side` tells where the sidecar of a file would be.
    pub fn find(&self, files: &[PathBuf], side: impl Fn(&Path) -> Option<PathBuf>) -> HashMap<PathBuf, Answer> {
        let mut out = HashMap::new();
        for (folder, names) in by_folder(files) {
            let mut known = self.load(folder);
            for (name, path) in names {
                let Some(a) = known.remove(name) else { continue };
                let side_now = side(path).and_then(|s| state(&s));
                if a.file.is_some() && a.file == state(path) && a.side == side_now {
                    out.insert(path.clone(), a);
                }
            }
        }
        out
    }

    /// Keeps new answers. Answers for files that are gone are dropped at the same time.
    pub fn put(&self, answers: Vec<(PathBuf, Answer)>) {
        let _one = self.writing.lock().unwrap_or_else(|e| e.into_inner());
        let mut folders: BTreeMap<PathBuf, Vec<(String, Answer)>> = BTreeMap::new();
        for (path, a) in answers {
            let (Some(folder), Some(name)) = (path.parent(), path.file_name().and_then(|n| n.to_str())) else { continue };
            folders.entry(folder.to_path_buf()).or_default().push((name.to_string(), a));
        }
        for (folder, new) in folders {
            let mut files = self.load(&folder);
            files.retain(|name, _| folder.join(name).exists());
            files.extend(new);
            // Without the file the next start only reads again.
            let _ = self.store(&Stored { key: self.key.clone(), folder, files });
        }
    }

    fn store(&self, s: &Stored) -> std::io::Result<()> {
        static NEXT: AtomicU64 = AtomicU64::new(0);
        std::fs::create_dir_all(&self.dir)?;
        let path = self.file(&s.folder);
        let temp = path.with_extension(format!("{}-{}.new", std::process::id(), NEXT.fetch_add(1, Relaxed)));
        let mut f = std::io::BufWriter::new(std::fs::File::create(&temp)?);
        serde_json::to_writer(&mut f, s)?;
        f.flush()?;
        drop(f);
        std::fs::rename(&temp, &path).inspect_err(|_| {
            let _ = std::fs::remove_file(&temp);
        })
    }

    /// Forgets what was said about these files: PhotoTools changed them, maybe without changing their size and time.
    pub fn forget<'a>(&self, files: impl IntoIterator<Item = &'a PathBuf>) {
        let _one = self.writing.lock().unwrap_or_else(|e| e.into_inner());
        let files: Vec<PathBuf> = files.into_iter().cloned().collect();
        for (folder, names) in by_folder(&files) {
            let mut known = self.load(folder);
            let before = known.len();
            for (name, _) in names {
                known.remove(name);
            }
            if known.len() != before {
                let _ = self.store(&Stored { key: self.key.clone(), folder: folder.into(), files: known });
            }
        }
    }

    /// Forgets everything, for example when it takes too much space.
    pub fn clear(&self) -> std::io::Result<()> {
        let _one = self.writing.lock().unwrap_or_else(|e| e.into_inner());
        match std::fs::remove_dir_all(&self.dir) {
            Err(e) if e.kind() != std::io::ErrorKind::NotFound => Err(e),
            _ => Ok(()),
        }
    }
}

fn by_folder(files: &[PathBuf]) -> BTreeMap<&Path, Vec<(&str, &PathBuf)>> {
    let mut out: BTreeMap<&Path, Vec<(&str, &PathBuf)>> = BTreeMap::new();
    for f in files {
        if let (Some(folder), Some(name)) = (f.parent(), f.file_name().and_then(|n| n.to_str())) {
            out.entry(folder).or_default().push((name, f));
        }
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    fn answer(path: &Path, v: Value) -> Answer {
        Answer { file: state(path), side: None, main: v.as_object().unwrap().clone(), sidecar: None }
    }

    #[test]
    fn answers_last_until_the_file_changes() {
        let dir = tempfile::tempdir().unwrap();
        let (a, b) = (dir.path().join("a.jpg"), dir.path().join("b.jpg"));
        std::fs::write(&a, "1").unwrap();
        std::fs::write(&b, "1").unwrap();
        let cache = Cache::new(dir.path().join("cache"), &["-x"], Path::new("exiftool"));
        cache.put(vec![(a.clone(), answer(&a, json!({"EXIF:Make": "A"}))), (b.clone(), answer(&b, json!({})))]);
        let files = [a.clone(), b.clone()];
        assert_eq!(cache.find(&files, |_| None).len(), 2);
        assert_eq!(cache.find(&files, |_| None)[&a].main["EXIF:Make"], "A");

        // Another size: read again.
        std::fs::write(&b, "22").unwrap();
        assert_eq!(cache.find(&files, |_| None).keys().collect::<Vec<_>>(), [&a]);
        // A sidecar that appeared: read again.
        std::fs::write(dir.path().join("a.xmp"), "x").unwrap();
        assert!(cache.find(&files, |p| Some(p.with_extension("xmp"))).is_empty());
        // Another ExifTool or other tags: nothing holds.
        assert!(Cache::new(dir.path().join("cache"), &["-y"], Path::new("exiftool")).find(&files, |_| None).is_empty());
        // PhotoTools itself changed it, keeping size and time.
        cache.forget([&a]);
        assert!(cache.find(&files, |_| None).is_empty());
    }

    #[test]
    fn gone_files_are_dropped_and_folders_are_apart() {
        let dir = tempfile::tempdir().unwrap();
        std::fs::create_dir(dir.path().join("sub")).unwrap();
        let (a, b) = (dir.path().join("a.jpg"), dir.path().join("sub/a.jpg"));
        std::fs::write(&a, "1").unwrap();
        std::fs::write(&b, "1").unwrap();
        let cache = Cache::new(dir.path().join("cache"), &[], Path::new("exiftool"));
        cache.put(vec![(a.clone(), answer(&a, json!({"n": 1}))), (b.clone(), answer(&b, json!({"n": 2})))]);
        let found = cache.find(&[a.clone(), b.clone()], |_| None);
        assert_eq!((found[&a].main["n"].clone(), found[&b].main["n"].clone()), (json!(1), json!(2)));
        std::fs::remove_file(&a).unwrap();
        cache.put(vec![]);
        cache.put(vec![(b.clone(), answer(&b, json!({"n": 3})))]);
        assert_eq!(cache.load(dir.path()).len(), 1, "the entry of the gone file stays until its folder is written");
        let c = dir.path().join("c.jpg");
        std::fs::write(&c, "1").unwrap();
        cache.put(vec![(c.clone(), answer(&c, json!({})))]);
        assert_eq!(cache.load(dir.path()).keys().collect::<Vec<_>>(), ["c.jpg"]);
        cache.clear().unwrap();
        assert!(cache.find(&[b], |_| None).is_empty());
    }
}
