//! Originals of changed files, kept away from the photos, and the way back.
//!
//! Every save has its own folder with the originals and a journal. A line is in the journal, and on the disk, before
//! the file it speaks about is replaced.

use serde::{Deserialize, Serialize};
use std::fs::{self, File};
use std::io::{Read, Write};
use std::path::{Path, PathBuf};
use std::time::{SystemTime, UNIX_EPOCH};

use crate::save::{replace, sync_dir, Issue, Problem, Temp};
use crate::{Error, Result};

const JOURNAL: &str = "journal.jsonl";

#[derive(Clone, Debug, Serialize, Deserialize)]
struct Entry {
    path: PathBuf,
    /// The original in the backup folder; missing when the file was created.
    original: Option<String>,
    /// Hash of what was written. A file that has another content now belongs to somebody else.
    written: String,
}

pub struct Backups {
    root: PathBuf,
}

/// One save that can be taken back.
#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct Set {
    pub id: String,
    /// Seconds since 1970.
    pub time: u64,
    pub files: usize,
    pub bytes: u64,
}

#[derive(Debug, Default, Serialize)]
pub struct Undone {
    pub restored: usize,
    pub issues: Vec<Issue>,
    /// Every file of the save, put back or not.
    #[serde(skip)]
    pub paths: Vec<PathBuf>,
}

pub(crate) struct Writer {
    pub id: String,
    dir: PathBuf,
    journal: Option<File>,
    count: usize,
}

pub fn hash(path: &Path) -> std::io::Result<String> {
    let mut h = blake3::Hasher::new();
    let mut f = File::open(path)?;
    let mut buf = vec![0; 1 << 20];
    loop {
        match f.read(&mut buf)? {
            0 => return Ok(h.finalize().to_hex().to_string()),
            n => h.update(&buf[..n]),
        };
    }
}

/// Copies and makes sure that what is on the disk is what was read. Returns the hash.
pub(crate) fn copy_checked(from: &Path, to: &Path) -> std::io::Result<String> {
    let mut h = blake3::Hasher::new();
    let (mut a, mut b) = (File::open(from)?, File::create_new(to)?);
    let mut buf = vec![0; 1 << 20];
    loop {
        match a.read(&mut buf)? {
            0 => break,
            n => {
                h.update(&buf[..n]);
                b.write_all(&buf[..n])?;
            }
        }
    }
    b.sync_all()?;
    let m = a.metadata()?;
    drop(b);
    filetime::set_file_mtime(to, filetime::FileTime::from_last_modification_time(&m))?;
    let read = h.finalize().to_hex().to_string();
    if hash(to)? != read {
        return Err(std::io::Error::other("the copy differs from the original"));
    }
    Ok(read)
}

impl Backups {
    pub fn new(root: impl Into<PathBuf>) -> Backups {
        Backups { root: root.into() }
    }

    pub(crate) fn begin(&self) -> Writer {
        let now = SystemTime::now().duration_since(UNIX_EPOCH).unwrap_or_default().as_millis();
        let id = (now..).map(|n| format!("{n:013}")).find(|id| !self.root.join(id).exists()).unwrap();
        Writer { dir: self.root.join(&id), id, journal: None, count: 0 }
    }

    /// Saves that can be taken back, the newest first.
    pub fn sets(&self) -> Vec<Set> {
        let mut v: Vec<Set> = fs::read_dir(&self.root)
            .into_iter()
            .flatten()
            .flatten()
            .filter_map(|e| {
                let id = e.file_name().to_str()?.to_string();
                let time = id.parse::<u64>().ok()? / 1000;
                let entries = read_journal(&e.path()).ok()?;
                let size = |e2: &Entry| e2.original.as_ref().and_then(|o| fs::metadata(e.path().join(o)).ok()).map_or(0, |m| m.len());
                (!entries.is_empty()).then(|| Set { id, time, files: entries.len(), bytes: entries.iter().map(size).sum() })
            })
            .collect();
        v.sort_by(|a, b| b.id.cmp(&a.id));
        v
    }

    /// Puts the originals of one save back. Files that were changed since then stay as they are.
    pub fn undo(&self, id: &str, progress: &dyn Fn(usize, usize)) -> Result<Undone> {
        let dir = self.root.join(id);
        if !id.bytes().all(|b| b.is_ascii_digit()) || id.is_empty() {
            return Err(Error::Io { path: id.into(), text: "unknown backup".into() });
        }
        let entries = read_journal(&dir).map_err(|e| Error::io(&dir, e))?;
        let mut out = Undone { paths: entries.iter().map(|e| e.path.clone()).collect(), ..Default::default() };
        let mut left = vec![];
        for (i, e) in entries.iter().enumerate().rev() {
            match restore(&dir, e) {
                Ok(()) => out.restored += 1,
                Err(p) => {
                    out.issues.push(Issue { path: e.path.clone(), problem: p });
                    left.push(e.clone());
                }
            }
            progress(entries.len() - i, entries.len());
        }
        left.reverse();
        // Originals that could not be returned are still needed.
        if left.is_empty() {
            let _ = fs::remove_dir_all(&dir);
        } else {
            let text: String = left.iter().map(line).collect();
            let new = dir.join("journal.new");
            fs::write(&new, text).and_then(|_| fs::rename(&new, dir.join(JOURNAL))).map_err(|e| Error::io(&dir, e))?;
        }
        Ok(out)
    }

    /// Deletes all backups for good.
    pub fn clear(&self) -> Result<()> {
        for s in self.sets() {
            let dir = self.root.join(&s.id);
            fs::remove_dir_all(&dir).map_err(|e| Error::io(&dir, e))?;
        }
        Ok(())
    }
}

fn line(e: &Entry) -> String {
    serde_json::to_string(e).unwrap_or_default() + "\n"
}

fn read_journal(dir: &Path) -> std::io::Result<Vec<Entry>> {
    // The last line can be cut off by a power failure; its file was not replaced yet.
    Ok(fs::read_to_string(dir.join(JOURNAL))?.lines().filter_map(|l| serde_json::from_str(l).ok()).collect())
}

fn restore(dir: &Path, e: &Entry) -> std::result::Result<(), Problem> {
    let io = |e: std::io::Error| Problem::Failed { text: e.to_string() };
    let now = match hash(&e.path) {
        Ok(h) => Some(h),
        Err(x) if x.kind() == std::io::ErrorKind::NotFound => None,
        Err(x) => return Err(io(x)),
    };
    let Some(original) = &e.original else {
        return match now {
            None => Ok(()),
            Some(h) if h == e.written => fs::remove_file(&e.path).map_err(io),
            Some(_) => Err(Problem::ChangedSince),
        };
    };
    let original = dir.join(original);
    if now.as_deref() != Some(&e.written) {
        // A save that was cut short may have left the original in place.
        let same = now.is_some() && hash(&original).ok() == now;
        return if same { Ok(()) } else if now.is_none() { Err(Problem::Missing) } else { Err(Problem::ChangedSince) };
    }
    let temp = Temp::next_to(&e.path);
    copy_checked(&original, &temp.path).map_err(io)?;
    copy_mode(&e.path, &temp.path);
    replace(&temp.path, &e.path).map_err(io)
}

pub(crate) fn copy_mode(_from: &Path, _to: &Path) {
    #[cfg(unix)]
    if let Ok(m) = fs::metadata(_from) {
        let _ = fs::set_permissions(_to, m.permissions());
    }
}

impl Writer {
    fn add(&mut self, e: Entry) -> std::io::Result<()> {
        let first = self.journal.is_none();
        if first {
            fs::create_dir_all(&self.dir)?;
            self.journal = Some(File::options().create(true).append(true).open(self.dir.join(JOURNAL))?);
        }
        let j = self.journal.as_mut().unwrap();
        j.write_all(line(&e).as_bytes())?;
        j.sync_all()?;
        if first {
            sync_dir(&self.dir);
        }
        Ok(())
    }

    /// Keeps the original and records that `written` is about to take its place.
    pub fn replaced(&mut self, path: &Path, written: String) -> std::io::Result<PathBuf> {
        self.count += 1;
        fs::create_dir_all(&self.dir)?;
        let ext = path.extension().map(|e| format!(".{}", e.to_string_lossy())).unwrap_or_default();
        let name = format!("{:06}{ext}", self.count);
        let to = self.dir.join(&name);
        // On the same disk a second name for the same data is enough: the photo is replaced, never edited in place.
        if fs::hard_link(path, &to).is_err() {
            copy_checked(path, &to)?;
        }
        self.add(Entry { path: path.into(), original: Some(name), written })?;
        Ok(to)
    }

    pub fn created(&mut self, path: &Path, written: String) -> std::io::Result<()> {
        self.add(Entry { path: path.into(), original: None, written })
    }
}
