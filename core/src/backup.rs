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
/// Marks a save of small edits written at once, such as a star or a keyword.
const QUICK: &str = "quick";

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
    /// Small edits written at once; older ones of the same photo are joined into one, see `Backups::prune`.
    pub quick: bool,
}

/// How long backups are kept. The newest save is always kept, whatever its age and size.
#[derive(Clone, Copy, Debug)]
pub struct Keep {
    /// Saves older than this many days are deleted; 0 keeps them for ever.
    pub days: u32,
    /// The oldest saves are deleted until all of them take at most this many bytes; 0 has no limit.
    pub bytes: u64,
    /// Seconds since 1970.
    pub now: u64,
}

/// What `Backups::prune` freed.
#[derive(Debug, Default, PartialEq, Serialize)]
pub struct Pruned {
    /// Saves that can no longer be taken back.
    pub sets: usize,
    /// Originals no longer kept, also of saves that are still there.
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
    /// Small edits written at once.
    pub quick: bool,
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
        Writer { dir: self.root.join(&id), id, quick: false, journal: None, count: 0 }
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
                let quick = e.path().join(QUICK).exists();
                (!entries.is_empty()).then(|| Set { id, time, files: entries.len(), bytes: entries.iter().map(size).sum(), quick })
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

    /// Frees room, so that backups do not grow for ever.
    ///
    /// First, small edits of one photo written at once more than a day ago become one: the oldest of them keeps the
    /// original from before the first edit and takes back all of them, the later ones forget that photo. Edits of
    /// the last day can still be taken back one by one. Then saves older than `keep.days` go, then the oldest until
    /// `keep.bytes` is enough. The newest save always stays.
    pub fn prune(&self, keep: &Keep) -> Pruned {
        let mut out = Pruned::default();
        self.join_quick(keep.now.saturating_sub(86_400), &mut out);
        let sets = self.sets();
        let mut total: u64 = sets.iter().map(|s| s.bytes).sum();
        // Oldest first; the newest is never a candidate.
        for s in sets.iter().skip(1).rev() {
            let old = keep.days > 0 && s.time + u64::from(keep.days) * 86_400 < keep.now;
            let big = keep.bytes > 0 && total > keep.bytes;
            if !old && !big {
                continue;
            }
            if fs::remove_dir_all(self.root.join(&s.id)).is_ok() {
                out.sets += 1;
                out.files += s.files;
                out.bytes += s.bytes;
                total = total.saturating_sub(s.bytes);
            }
        }
        out
    }

    fn join_quick(&self, before: u64, out: &mut Pruned) {
        let mut sets = self.sets();
        sets.reverse();
        // Per photo: the quick entry that takes it back furthest, as (set, index in its journal).
        let mut first: std::collections::HashMap<PathBuf, (usize, usize)> = Default::default();
        let mut journals: Vec<Vec<Entry>> = vec![];
        let mut changed: Vec<bool> = vec![];
        let mut drop: Vec<Vec<usize>> = vec![];
        for (n, s) in sets.iter().enumerate() {
            let entries = read_journal(&self.root.join(&s.id)).unwrap_or_default();
            let mut gone = vec![];
            for (i, e) in entries.iter().enumerate() {
                if !s.quick || s.time >= before || e.original.is_none() {
                    // Another kind of save, or a recent one, breaks the chain of this photo.
                    first.remove(&e.path);
                    continue;
                }
                match first.get(&e.path) {
                    // Only when the earlier entry wrote what this one found: nothing else changed the photo between.
                    Some(&(m, j)) if self.original_hash(&s.id, &entries[i]).as_deref() == Some(journals[m][j].written.as_str()) => {
                        journals[m][j].written = e.written.clone();
                        changed[m] = true;
                        gone.push(i);
                    }
                    _ => {
                        first.insert(e.path.clone(), (n, i));
                    }
                }
            }
            journals.push(entries);
            changed.push(!gone.is_empty());
            drop.push(gone);
        }
        for (n, s) in sets.iter().enumerate() {
            if !changed[n] {
                continue;
            }
            let dir = self.root.join(&s.id);
            let mut keep = vec![];
            for (i, e) in journals[n].iter().enumerate() {
                if drop[n].contains(&i) {
                    if let Some(o) = &e.original {
                        out.bytes += fs::metadata(dir.join(o)).map_or(0, |m| m.len());
                        out.files += 1;
                    }
                } else {
                    keep.push(e.clone());
                }
            }
            // The journal changes first: an original that is no longer in it is only a file too many.
            if keep.is_empty() {
                let _ = fs::remove_dir_all(&dir);
                out.sets += 1;
                continue;
            }
            let new = dir.join("journal.new");
            let text: String = keep.iter().map(line).collect();
            if fs::write(&new, text).and_then(|_| fs::rename(&new, dir.join(JOURNAL))).is_err() {
                continue;
            }
            for &i in &drop[n] {
                if let Some(o) = &journals[n][i].original {
                    let _ = fs::remove_file(dir.join(o));
                }
            }
        }
    }

    fn original_hash(&self, id: &str, e: &Entry) -> Option<String> {
        hash(&self.root.join(id).join(e.original.as_ref()?)).ok()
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
            if self.quick {
                File::create(self.dir.join(QUICK))?;
            }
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

#[cfg(test)]
mod tests {
    use super::*;

    const DAY: u64 = 86_400;

    /// Writes `text` into `file` as a save would, with its backup in a set of the given age in days.
    fn save(b: &Backups, file: &Path, text: &str, quick: bool, days_ago: u64, now: u64) -> String {
        let mut w = b.begin();
        let time = (now - days_ago * DAY) * 1000;
        w.id = (time..).map(|n| format!("{n:013}")).find(|id| !b.root.join(id).exists()).unwrap();
        w.dir = b.root.join(&w.id);
        w.quick = quick;
        let temp = file.with_extension("new");
        fs::write(&temp, text).unwrap();
        w.replaced(file, hash(&temp).unwrap()).unwrap();
        fs::rename(&temp, file).unwrap();
        w.id
    }

    fn now() -> u64 {
        SystemTime::now().duration_since(UNIX_EPOCH).unwrap().as_secs()
    }

    fn keep(now: u64) -> Keep {
        Keep { days: 30, bytes: 0, now }
    }

    #[test]
    fn old_small_edits_of_one_photo_become_one_backup() {
        let d = tempfile::tempdir().unwrap();
        let (b, f, now) = (Backups::new(d.path().join("b")), d.path().join("a.jpg"), now());
        fs::write(&f, "original").unwrap();
        let first = save(&b, &f, "one star", true, 5, now);
        save(&b, &f, "two stars", true, 4, now);
        save(&b, &f, "three stars", true, 3, now);
        let p = b.prune(&keep(now));
        assert_eq!((p.sets, p.files), (2, 2));
        let sets = b.sets();
        assert_eq!(sets.len(), 1);
        assert_eq!(sets[0].id, first);
        // One step takes back all of them.
        let u = b.undo(&first, &|_, _| {}).unwrap();
        assert!(u.issues.is_empty());
        assert_eq!(fs::read_to_string(&f).unwrap(), "original");
    }

    #[test]
    fn small_edits_of_the_last_day_stay_one_by_one() {
        let d = tempfile::tempdir().unwrap();
        let (b, f, now) = (Backups::new(d.path().join("b")), d.path().join("a.jpg"), now());
        fs::write(&f, "original").unwrap();
        save(&b, &f, "one star", true, 0, now);
        let last = save(&b, &f, "two stars", true, 0, now);
        assert_eq!(b.prune(&keep(now)), Pruned::default());
        assert_eq!(b.sets().len(), 2);
        b.undo(&last, &|_, _| {}).unwrap();
        assert_eq!(fs::read_to_string(&f).unwrap(), "one star");
    }

    #[test]
    fn a_save_in_between_breaks_the_chain() {
        let d = tempfile::tempdir().unwrap();
        let (b, f, now) = (Backups::new(d.path().join("b")), d.path().join("a.jpg"), now());
        fs::write(&f, "original").unwrap();
        save(&b, &f, "one star", true, 5, now);
        save(&b, &f, "with a zone", false, 4, now);
        save(&b, &f, "two stars", true, 3, now);
        assert_eq!(b.prune(&keep(now)).sets, 0);
        assert_eq!(b.sets().len(), 3);
    }

    #[test]
    fn a_photo_changed_by_another_program_breaks_the_chain() {
        let d = tempfile::tempdir().unwrap();
        let (b, f, now) = (Backups::new(d.path().join("b")), d.path().join("a.jpg"), now());
        fs::write(&f, "original").unwrap();
        save(&b, &f, "one star", true, 5, now);
        fs::write(&f, "edited elsewhere").unwrap();
        save(&b, &f, "two stars", true, 4, now);
        assert_eq!(b.prune(&keep(now)).sets, 0);
        assert_eq!(b.sets().len(), 2);
    }

    #[test]
    fn other_photos_of_a_joined_save_stay() {
        let d = tempfile::tempdir().unwrap();
        let (b, now) = (Backups::new(d.path().join("b")), now());
        let (f, g) = (d.path().join("a.jpg"), d.path().join("b.jpg"));
        fs::write(&f, "a").unwrap();
        fs::write(&g, "b").unwrap();
        save(&b, &f, "a1", true, 5, now);
        // One save with both photos.
        let mut w = b.begin();
        w.id = format!("{:013}", (now - 4 * DAY) * 1000);
        w.dir = b.root.join(&w.id);
        w.quick = true;
        for (file, text) in [(&f, "a2"), (&g, "b1")] {
            let temp = file.with_extension("new");
            fs::write(&temp, text).unwrap();
            w.replaced(file, hash(&temp).unwrap()).unwrap();
            fs::rename(&temp, file).unwrap();
        }
        let both = w.id.clone();
        let p = b.prune(&keep(now));
        assert_eq!((p.sets, p.files), (0, 1));
        let left = b.sets();
        assert_eq!(left.iter().find(|s| s.id == both).unwrap().files, 1);
        b.undo(&both, &|_, _| {}).unwrap();
        assert_eq!(fs::read_to_string(&g).unwrap(), "b");
        assert_eq!(fs::read_to_string(&f).unwrap(), "a2");
    }

    #[test]
    fn old_saves_go_but_the_newest_stays() {
        let d = tempfile::tempdir().unwrap();
        let (b, now) = (Backups::new(d.path().join("b")), now());
        for (i, days) in [40, 35, 31].iter().enumerate() {
            let f = d.path().join(format!("{i}.jpg"));
            fs::write(&f, "x").unwrap();
            save(&b, &f, "y", false, *days, now);
        }
        let f = d.path().join("new.jpg");
        fs::write(&f, "x").unwrap();
        save(&b, &f, "y", false, 2, now);
        assert_eq!(b.prune(&keep(now)).sets, 3);
        assert_eq!(b.sets().len(), 1);
        // Alone, even an old save stays.
        let d2 = tempfile::tempdir().unwrap();
        let b2 = Backups::new(d2.path().join("b"));
        let f = d2.path().join("a.jpg");
        fs::write(&f, "x").unwrap();
        save(&b2, &f, "y", false, 100, now);
        assert_eq!(b2.prune(&keep(now)).sets, 0);
        // Days 0: kept for ever.
        assert_eq!(b.prune(&Keep { days: 0, bytes: 0, now: now + 1000 * DAY }).sets, 0);
    }

    #[test]
    fn the_oldest_saves_go_until_the_limit_is_kept() {
        let d = tempfile::tempdir().unwrap();
        let (b, now) = (Backups::new(d.path().join("b")), now());
        let mut ids = vec![];
        for i in 0..4 {
            let f = d.path().join(format!("{i}.jpg"));
            fs::write(&f, "0123456789").unwrap();
            ids.push(save(&b, &f, "y", false, 4 - i, now));
        }
        assert_eq!(b.sets().iter().map(|s| s.bytes).sum::<u64>(), 40);
        let p = b.prune(&Keep { days: 0, bytes: 25, now });
        assert_eq!((p.sets, p.bytes), (2, 20));
        let left: Vec<String> = b.sets().into_iter().map(|s| s.id).collect();
        assert_eq!(left, vec![ids[3].clone(), ids[2].clone()]);
    }
}
