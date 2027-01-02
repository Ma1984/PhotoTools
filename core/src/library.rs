//! An index of all photos in the chosen folders, so that they fit on one map and gaps are easy to see. Only reads.

use serde::{Deserialize, Serialize};
use std::collections::{BTreeMap, HashMap, HashSet};
use std::io::Write;
use std::path::{Path, PathBuf};
use std::sync::atomic::Ordering::Relaxed;

use crate::cache::{self, Cache};
use crate::exiftool::ExifTool;
use crate::facts::{self, Facts};
use crate::folder::{self, sidecar, Kind};
use crate::{Error, Point, Result};

/// Grows when the index stores something new; an older index is then read again.
const VERSION: u32 = 5;
/// The index is stored after this many files, so that an interrupted scan goes on where it stopped.
const STEP: usize = 3000;

#[derive(Clone, Debug, Default, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct Entry {
    path: PathBuf,
    /// Size and time of the file and of its sidecar.
    state: States,
    taken: Option<String>,
    zone: bool,
    point: Option<Point>,
    /// `taken` is in UTC.
    utc: bool,
    bad: bool,
    keywords: Vec<String>,
    /// The file has a copyright, an author, a title or description; for the check of the archive.
    rights: bool,
    author: bool,
    text: bool,
    rating: u8,
    flag: i8,
}

#[derive(Debug, Default, Serialize, Deserialize)]
struct Stored {
    version: u32,
    /// The files of one photo stand together.
    items: Vec<Vec<Entry>>,
}

#[derive(Debug, Default)]
pub struct Library {
    items: Vec<Vec<Entry>>,
    path: PathBuf,
}

/// Photos of a folder and how many of them miss something.
#[derive(Clone, Debug, Default, PartialEq, Serialize)]
pub struct FolderSum {
    pub path: PathBuf,
    pub photos: usize,
    pub position: usize,
    pub zone: usize,
    pub date: usize,
    /// Photos without a copyright, an author, a title or description, keywords, stars; and rejected ones.
    pub rights: usize,
    pub author: usize,
    pub text: usize,
    pub keywords: usize,
    pub rating: usize,
    pub rejected: usize,
}

#[derive(Debug, Default, Serialize)]
pub struct Overview {
    pub folders: Vec<FolderSum>,
    /// Latitude, longitude, index of the folder, name of the file, time.
    pub points: Vec<(f64, f64, usize, String, Option<String>)>,
}

/// A keyword and how many photos of the folders have it.
#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct KeywordSum {
    pub keyword: String,
    pub photos: usize,
    /// The folder of the archive with most of them.
    pub root: PathBuf,
}

/// What is missing where, and the keywords, for the whole archive.
#[derive(Debug, Default, Serialize)]
pub struct Archive {
    pub folders: Vec<FolderSum>,
    pub keywords: Vec<KeywordSum>,
}

#[derive(Debug, Default, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Scan {
    pub photos: usize,
    pub read: usize,
    pub online_only: usize,
    /// Folders that are not there now, such as a disk that is not connected. What is known about them stays.
    pub missing: Vec<PathBuf>,
    pub cancelled: bool,
}

/// The file and its sidecar as they were when read.
type States = (cache::State, cache::State);

fn state(path: &Path) -> States {
    let side = if folder::kind(path) == Some(Kind::Raw) { cache::state(&sidecar(path)) } else { None };
    (cache::state(path), side)
}

fn entry(f: Facts, state: States) -> Entry {
    Entry {
        state,
        taken: f.taken,
        zone: f.offset.is_some(),
        point: f.point,
        utc: f.video_clock && f.offset.is_none(),
        bad: f.error.is_some(),
        keywords: f.keywords,
        rights: !f.rights.trim().is_empty(),
        author: f.author.as_deref().is_some_and(|a| !a.trim().is_empty()),
        text: !f.title.trim().is_empty() || !f.description.trim().is_empty(),
        rating: f.rating,
        flag: f.flag,
        path: f.path,
    }
}

impl Library {
    /// A damaged index is no loss; the next scan makes a new one.
    pub fn load(path: &Path) -> Library {
        let stored: Option<Stored> = std::fs::read(path).ok().and_then(|d| serde_json::from_slice(&d).ok());
        Library { items: stored.filter(|s| s.version == VERSION).map(|s| s.items).unwrap_or_default(), path: path.into() }
    }

    fn store(&self) -> std::io::Result<()> {
        std::fs::create_dir_all(self.path.parent().unwrap_or(Path::new(".")))?;
        let temp = self.path.with_extension("new");
        let mut f = std::io::BufWriter::new(std::fs::File::create(&temp)?);
        serde_json::to_writer(&mut f, &serde_json::json!({ "version": VERSION, "items": self.items }))?;
        f.flush()?;
        drop(f);
        std::fs::rename(&temp, &self.path)
    }

    /// Finds the photos and reads those that are new or changed.
    pub fn scan(&mut self, tool: &ExifTool, cache: Option<&Cache>, roots: &[PathBuf], progress: &(dyn Fn(usize, usize) + Sync)) -> Result<Scan> {
        let mut out = Scan::default();
        let mut listed: Vec<Vec<PathBuf>> = vec![];
        let mut seen = HashSet::new();
        for root in roots {
            match folder::list(root, true) {
                Ok(l) => {
                    out.online_only += l.online_only;
                    // One of the folders can lie in another.
                    listed.extend(l.items.into_iter().map(|i| i.files).filter(|f| seen.insert(f[0].clone())));
                }
                Err(_) => out.missing.push(root.clone()),
            }
            if tool.cancel.load(Relaxed) {
                out.cancelled = true;
                return Ok(out);
            }
        }
        // Folders outside these roots, and roots that are not connected now, keep what was read before.
        let away = |p: &Path| (!roots.iter().any(|r| p.starts_with(r)) || out.missing.iter().any(|m| p.starts_with(m))) && !seen.contains(p);
        let kept: Vec<Vec<Entry>> = self.items.iter().filter(|i| i.first().is_some_and(|e| away(&e.path))).cloned().collect();
        let mut known: HashMap<PathBuf, Entry> = std::mem::take(&mut self.items).into_iter().flatten().map(|e| (e.path.clone(), e)).collect();
        let files: Vec<(PathBuf, _)> = listed.iter().flatten().map(|f| (f.clone(), state(f))).collect();
        let new: Vec<(PathBuf, _)> = files.iter().filter(|(p, s)| known.get(p).is_none_or(|e| e.state != *s)).cloned().collect();
        let (total, old) = (files.len(), files.len() - new.len());
        progress(old, total);

        let gather = |known: &HashMap<PathBuf, Entry>| -> Vec<Vec<Entry>> {
            let items = listed.iter().map(|i| i.iter().filter_map(|f| known.get(f).cloned()).collect::<Vec<_>>());
            items.filter(|i| !i.is_empty()).chain(kept.iter().cloned()).collect()
        };
        let mut failed = None;
        for (i, step) in new.chunks(STEP).enumerate() {
            let names: Vec<PathBuf> = step.iter().map(|s| s.0.clone()).collect();
            match facts::read(tool, cache, &names, &|done| progress(old + i * STEP + done, total)) {
                Ok(facts) => {
                    out.read += facts.len();
                    known.extend(facts.into_iter().zip(step).map(|(f, s)| (f.path.clone(), entry(f, s.1))));
                }
                Err(Error::Cancelled) => out.cancelled = true,
                Err(e) => failed = Some(e),
            }
            self.items = gather(&known);
            // Without the file the next start only has to read again.
            let _ = self.store();
            if out.cancelled || failed.is_some() {
                break;
            }
        }
        if new.is_empty() {
            self.items = gather(&known);
            let _ = self.store();
        }
        out.photos = self.items.iter().filter(|i| i.first().is_some_and(|e| roots.iter().any(|r| e.path.starts_with(r)))).count();
        failed.map_or(Ok(out), Err)
    }

    fn shown(&self, roots: &[PathBuf]) -> Vec<&Vec<Entry>> {
        self.items.iter().filter(|i| i.first().is_some_and(|e| roots.iter().any(|r| e.path.starts_with(r)))).collect()
    }

    fn sums(shown: &[&Vec<Entry>]) -> Vec<FolderSum> {
        let mut sums: BTreeMap<&Path, FolderSum> = BTreeMap::new();
        for i in shown {
            let dir = i[0].path.parent().unwrap_or(Path::new(""));
            let s = sums.entry(dir).or_insert_with(|| FolderSum { path: dir.into(), ..Default::default() });
            let miss = |ok: fn(&Entry) -> bool| i.iter().any(|e| !e.bad && !ok(e)) as usize;
            s.photos += 1;
            s.position += miss(|e| e.point.is_some());
            s.zone += miss(|e| e.zone || e.taken.is_none());
            s.date += miss(|e| e.taken.is_some());
            // A text, keywords or stars in any file of the photo are enough, as the grid shows them.
            let lacks = |has: fn(&Entry) -> bool| (i.iter().any(|e| !e.bad) && !i.iter().any(has)) as usize;
            s.rights += lacks(|e| e.rights);
            s.author += lacks(|e| e.author);
            s.text += lacks(|e| e.text);
            s.keywords += lacks(|e| !e.keywords.is_empty());
            s.rating += lacks(|e| e.rating > 0);
            s.rejected += i.iter().any(|e| e.flag < 0) as usize;
        }
        sums.into_values().collect()
    }

    /// Per folder what is missing, and every keyword with its count; keywords count as in the filter of the grid,
    /// by their whole path without regard to case.
    pub fn archive(&self, roots: &[PathBuf]) -> Archive {
        let shown = self.shown(roots);
        let mut words: BTreeMap<String, (String, HashMap<&Path, usize>)> = BTreeMap::new();
        for i in &shown {
            let mut mine: BTreeMap<String, &String> = BTreeMap::new();
            for k in i.iter().flat_map(|e| &e.keywords) {
                mine.entry(k.to_lowercase()).or_insert(k);
            }
            let Some(root) = roots.iter().filter(|r| i[0].path.starts_with(r)).max_by_key(|r| r.components().count()) else { continue };
            for (low, k) in mine {
                let w = words.entry(low).or_insert_with(|| (k.clone(), HashMap::new()));
                *w.1.entry(root.as_path()).or_default() += 1;
            }
        }
        let keywords = words
            .into_values()
            .map(|(keyword, roots)| {
                let photos = roots.values().sum();
                let root = roots.into_iter().max_by(|a, b| a.1.cmp(&b.1).then(b.0.cmp(a.0))).map(|r| r.0.to_path_buf()).unwrap_or_default();
                KeywordSum { keyword, photos, root }
            })
            .collect();
        Archive { folders: Self::sums(&shown), keywords }
    }

    pub fn overview(&self, roots: &[PathBuf]) -> Overview {
        let shown = self.shown(roots);
        let folders = Self::sums(&shown);
        let index: HashMap<&Path, usize> = folders.iter().enumerate().map(|(n, f)| (f.path.as_path(), n)).collect();
        let points = shown
            .iter()
            .filter_map(|i| {
                let e = i.iter().find(|e| e.point.is_some())?;
                let p = e.point?;
                let name = i[0].path.file_name()?.to_str()?.to_string();
                Some((p.lat, p.lon, *index.get(i[0].path.parent()?)?, name, e.taken.clone()))
            })
            .collect();
        Overview { folders, points }
    }

    /// Whether a picture of this file may be shown.
    pub fn contains(&self, path: &Path) -> bool {
        self.items.iter().any(|i| i.iter().any(|e| e.path == path))
    }

    /// Photos that tell where somebody was at a time, for finding positions of others.
    pub fn witnesses(&self, roots: &[PathBuf]) -> Vec<Facts> {
        let e = self.items.iter().flatten().filter(|e| e.point.is_some() && e.taken.is_some() && roots.iter().any(|r| e.path.starts_with(r)));
        e.map(|e| Facts { path: e.path.clone(), kind: folder::kind(&e.path), point: e.point, taken: e.taken.clone(), video_clock: e.utc, ..Default::default() }).collect()
    }

    pub fn has(&self) -> bool {
        !self.items.is_empty()
    }
}
