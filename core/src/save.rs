//! Writes a plan to the files.
//!
//! For each file: ExifTool writes a changed copy next to it, the copy is compared with the original (same picture, same
//! metadata except for what was asked), it is flushed to the disk, the original is stored in the backups, and the copy
//! takes its place in one step. Whatever fails before that leaves the photo as it was.

use serde::Serialize;
use serde_json::{Map, Value};
use std::collections::BTreeMap;
use std::fs;
use std::io::Read;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering::Relaxed};
use std::time::{Duration, SystemTime};

use crate::backup::{copy_mode, hash, Backups, Writer};
use crate::exiftool::{arg, ExifTool, COMMON};
use crate::plan::{FilePlan, PointChange};
use crate::{Error, Result};

pub const TEMP_PREFIX: &str = "~phototools-";
/// Files written in one run of ExifTool.
const BATCH: usize = 20;
const BATCH_BYTES: u64 = 1 << 30;

#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(tag = "code", rename_all = "camelCase")]
pub enum Problem {
    /// The file changed after it was read.
    Changed,
    /// The file changed after it was saved, so it was not returned.
    ChangedSince,
    Missing,
    /// A file of this name is already in the target folder.
    Exists { name: String },
    ReadOnlyFile,
    /// ExifTool refused the file.
    Refused { text: String },
    /// The copy differs in more than what was asked.
    CheckFailed { text: String },
    Failed { text: String },
}

#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct Issue {
    pub path: PathBuf,
    #[serde(flatten)]
    pub problem: Problem,
}

#[derive(Debug, Default, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Summary {
    pub saved: Vec<PathBuf>,
    pub zones: usize,
    pub positions: usize,
    /// Corrected times and zones.
    pub fixed: usize,
    /// Photos with new keywords.
    pub keywords: usize,
    /// Photos with new stars or flags.
    pub marks: usize,
    /// Photos with a new title, description or copyright.
    pub texts: usize,
    pub issues: Vec<Issue>,
    pub cancelled: bool,
    /// The backup to undo this save.
    pub backup: Option<String>,
}

#[derive(Default)]
pub struct Options {
    /// Files keep their modification time.
    pub keep_time: bool,
    /// Small edits written at once: their backups are joined later, see `Backups::prune`.
    pub quick: bool,
}

/// A file that disappears unless it was moved to its final place.
pub(crate) struct Temp {
    pub path: PathBuf,
    name: String,
}

impl Temp {
    pub fn next_to(path: &Path) -> Temp {
        static NEXT: AtomicU64 = AtomicU64::new(0);
        let ext = path.extension().map(|e| format!(".{}", e.to_string_lossy())).unwrap_or_default();
        let name = format!("{TEMP_PREFIX}{:x}-{:x}{ext}", std::process::id(), NEXT.fetch_add(1, Relaxed));
        Temp { path: path.with_file_name(&name), name }
    }
}

impl Drop for Temp {
    fn drop(&mut self) {
        let _ = fs::remove_file(&self.path);
    }
}

pub(crate) fn sync_dir(_dir: &Path) {
    #[cfg(unix)]
    if let Ok(d) = fs::File::open(_dir) {
        let _ = d.sync_all();
    }
}

/// Puts `new` in the place of `old` in one step.
pub(crate) fn replace(new: &Path, old: &Path) -> std::io::Result<()> {
    #[cfg(windows)]
    {
        use std::os::windows::ffi::OsStrExt;
        use windows::core::PCWSTR;
        use windows::Win32::Storage::FileSystem::{ReplaceFileW, REPLACEFILE_IGNORE_ACL_ERRORS, REPLACEFILE_IGNORE_MERGE_ERRORS};
        let wide = |p: &Path| p.as_os_str().encode_wide().chain([0]).collect::<Vec<u16>>();
        let (a, b) = (wide(old), wide(new));
        // Keeps the date of creation, access rights and other streams of the old file.
        let flags = REPLACEFILE_IGNORE_ACL_ERRORS | REPLACEFILE_IGNORE_MERGE_ERRORS;
        // Another program can hold the file for a moment (a viewer, the thumbnail cache, a virus scanner).
        for tries in 0.. {
            // SAFETY: both strings end with a zero and live until the call returns.
            match unsafe { ReplaceFileW(PCWSTR(a.as_ptr()), PCWSTR(b.as_ptr()), PCWSTR::null(), flags, None, None) } {
                Ok(()) => return Ok(()),
                Err(e) if matches!(e.code().0 as u32 & 0xFFFF, 5 | 32 | 33) && tries < 20 => std::thread::sleep(std::time::Duration::from_millis(150)),
                Err(_) => break,
            }
        }
        if !new.exists() {
            return Err(std::io::Error::other("the new file is missing"));
        }
    }
    crate::moving::patiently(|| fs::rename(new, old))?;
    if let Some(dir) = old.parent() {
        sync_dir(dir);
    }
    Ok(())
}

/// Writes the files of the plan. `progress` gets the number of files finished and their total.
pub fn run(tool: &ExifTool, plan: &[FilePlan], backups: &Backups, opt: &Options, progress: &dyn Fn(usize, usize)) -> Result<Summary> {
    let mut folders: BTreeMap<&Path, Vec<&FilePlan>> = BTreeMap::new();
    for f in plan.iter().filter(|f| f.writes()) {
        folders.entry(f.path.parent().unwrap_or(Path::new(""))).or_default().push(f);
    }
    let total = folders.values().map(Vec::len).sum();
    let mut out = Summary::default();
    let mut writer = backups.begin();
    writer.quick = opt.quick;
    let mut done = 0;
    progress(0, total);
    'all: for (dir, files) in folders {
        remove_leftovers(dir);
        for batch in batches(files) {
            match save_batch(tool, dir, &batch, &mut writer, opt, &mut out) {
                Ok(()) => {}
                Err(Error::Cancelled) => {
                    out.cancelled = true;
                    break 'all;
                }
                // Files saved so far must stay visible to the user, together with the way back.
                Err(e) if out.saved.is_empty() => return Err(e),
                Err(e) => {
                    let text = match e {
                        Error::ExifTool { text } | Error::Io { text, .. } => text,
                        other => format!("{other:?}"),
                    };
                    out.issues.extend(batch.iter().map(|f| Issue { path: f.path.clone(), problem: Problem::Failed { text: text.clone() } }));
                }
            }
            done += batch.len();
            progress(done, total);
        }
    }
    out.backup = (!out.saved.is_empty()).then(|| writer.id.clone());
    Ok(out)
}

fn batches(files: Vec<&FilePlan>) -> Vec<Vec<&FilePlan>> {
    let mut out: Vec<Vec<&FilePlan>> = vec![];
    let mut bytes = 0;
    for f in files {
        let size = f.facts.stamp.map_or(0, |s| s.size);
        match out.last_mut() {
            Some(b) if b.len() < BATCH && bytes + size <= BATCH_BYTES => {
                bytes += size;
                b.push(f);
            }
            _ => {
                bytes = size;
                out.push(vec![f]);
            }
        }
    }
    out
}

/// Copies that an interrupted run left behind.
fn remove_leftovers(dir: &Path) {
    for e in fs::read_dir(dir).into_iter().flatten().flatten() {
        let old = || {
            let t = e.metadata().and_then(|m| m.modified()).ok()?;
            SystemTime::now().duration_since(t).ok()
        };
        // Another running instance may be writing here, so only old ones go.
        let own = format!("{TEMP_PREFIX}{:x}-", std::process::id());
        if e.file_name().to_str().is_some_and(|n| n.starts_with(TEMP_PREFIX) && !n.starts_with(&own)) && old().is_some_and(|d| d > Duration::from_secs(86400)) {
            let _ = fs::remove_file(e.path());
        }
    }
}

fn save_batch(tool: &ExifTool, dir: &Path, batch: &[&FilePlan], writer: &mut Writer, opt: &Options, out: &mut Summary) -> Result<()> {
    let mut issue = |f: &FilePlan, problem| out.issues.push(Issue { path: f.path.clone(), problem });

    let mut work: Vec<(&FilePlan, Temp)> = vec![];
    for f in batch {
        let target = f.target();
        if !f.facts.unchanged() || (f.new_sidecar && target.exists()) {
            issue(f, if f.path.exists() { Problem::Changed } else { Problem::Missing });
        } else if fs::metadata(target).is_ok_and(|m| m.permissions().readonly()) {
            issue(f, Problem::ReadOnlyFile);
        } else {
            work.push((f, Temp::next_to(target)));
        }
    }
    if work.is_empty() {
        return Ok(());
    }

    // ExifTool runs in the folder and gets a plain name for the copy, because it would expand % in a longer one.
    let mut args: Vec<String> = vec![];
    for (f, temp) in &work {
        args.extend(COMMON.map(String::from));
        args.extend(["-o".into(), temp.name.clone()]);
        if f.new_sidecar {
            args.extend(["-tagsFromFile", "@", "-all"].map(String::from));
        }
        args.extend(f.args());
        args.push(arg(if f.new_sidecar { &f.path } else { f.target() }));
        args.push("-execute".into());
    }
    let written = tool.run(&args, Some(dir))?;

    // Read the originals and the copies in one go.
    let mut names = vec![];
    for (f, temp) in &work {
        names.push(arg(&temp.path));
        if !f.new_sidecar {
            names.push(arg(f.target()));
        }
    }
    let tags = ["-G1:4", "-a", "-u", "-n", "-api", "RequestTags=ImageDataHash", "-all", "-ImageDataHash"];
    let slash = |s: String| if cfg!(windows) { s.replace('\\', "/") } else { s };
    let read: BTreeMap<String, Map<String, Value>> =
        tool.json(&tags, &names, None)?.into_iter().filter_map(|m| Some((m.get("SourceFile")?.as_str()?.to_string(), m))).collect();

    for (f, temp) in work {
        if tool.cancel.load(Relaxed) {
            return Err(Error::Cancelled);
        }
        if !temp.path.is_file() {
            out.issues.push(Issue { path: f.path.clone(), problem: Problem::Refused { text: complaint(&written.stderr, f.target()) } });
            continue;
        }
        let result = match (read.get(&slash(arg(&temp.path))), read.get(&slash(arg(f.target())))) {
            (None, _) => Err("the copy cannot be read".to_string()),
            (Some(new), old) if f.new_sidecar || old.is_some() => check(f, old, new)
                .or_else(|e| {
                    // What ExifTool finds in some maker notes depends on the files it read before. Only
                    // a difference that remains when each file is read on its own counts.
                    let alone = |p: &Path| tool.json(&tags, &[arg(p)], None).ok()?.pop();
                    match (alone(&temp.path), old.map(|_| alone(f.target()))) {
                        (Some(new), None) => check(f, None, &new),
                        (Some(new), Some(Some(old))) => check(f, Some(&old), &new),
                        _ => Err(e),
                    }
                })
                .and_then(|_| check_jpeg(f, &temp.path)),
            _ => Err("the original cannot be read".to_string()),
        };
        let result = result.map_err(|text| Problem::CheckFailed { text }).and_then(|_| commit(f, &temp, writer, opt));
        match result {
            Ok(()) => {
                out.zones += f.adds_zone() as usize;
                out.positions += f.moves() as usize;
                out.fixed += f.fixes() as usize;
                out.keywords += f.tags() as usize;
                out.marks += f.marks() as usize;
                out.texts += f.titles() as usize;
                out.saved.push(f.path.clone());
            }
            Err(problem) => out.issues.push(Issue { path: f.path.clone(), problem }),
        }
    }
    Ok(())
}

/// What ExifTool said about a file.
fn complaint(stderr: &str, path: &Path) -> String {
    let name = path.file_name().unwrap_or_default().to_string_lossy();
    let lines = || stderr.lines().filter(|l| l.contains(name.as_ref()));
    let l = lines().find(|l| l.starts_with("Error")).or_else(|| lines().next()).unwrap_or("ExifTool wrote nothing");
    l.split(" - ").next().unwrap_or(l).trim_start_matches("Error: ").trim().to_string()
}

fn commit(f: &FilePlan, temp: &Temp, writer: &mut Writer, opt: &Options) -> std::result::Result<(), Problem> {
    let io = |e: std::io::Error| Problem::Failed { text: e.to_string() };
    let target = f.target();
    if !f.new_sidecar {
        copy_mode(target, &temp.path);
        if opt.keep_time {
            let m = fs::metadata(target).map_err(io)?;
            filetime::set_file_mtime(&temp.path, filetime::FileTime::from_last_modification_time(&m)).map_err(io)?;
        }
    }
    fs::File::options().write(true).open(&temp.path).and_then(|t| t.sync_all()).map_err(io)?;
    let written = hash(&temp.path).map_err(io)?;
    if !f.facts.unchanged() {
        return Err(Problem::Changed);
    }
    if f.new_sidecar {
        writer.created(target, written).map_err(io)?;
        // Never over a sidecar that somebody else has just made.
        if target.exists() {
            return Err(Problem::Changed);
        }
        fs::rename(&temp.path, target).map_err(io)?;
        sync_dir(target.parent().unwrap_or(Path::new("")));
        return Ok(());
    }
    let backup = writer.replaced(target, written).map_err(io)?;
    replace(&temp.path, target).map_err(|e| {
        if !target.exists() {
            let _ = fs::copy(&backup, target);
        }
        io(e)
    })
}

/// Tags that describe the file itself or where things lie in it, not the photo.
fn incidental(key: &str) -> bool {
    let (group, tag) = key.split_once(':').unwrap_or(("", key));
    matches!(group, "" | "System" | "File" | "ExifTool" | "Composite") && tag != "ImageDataHash"
        || matches!(tag, "XMPToolkit" | "Padding" | "Wide" | "Free" | "Skip" | "MediaDataOffset" | "MediaDataSize" | "CodedCharacterSet" | "CurrentIPTCDigest" | "ExifToolVersion")
        || ["Offset", "Offsets", "Start", "OffsetTable", "Pointer"].iter().any(|s| tag.ends_with(s)) && !tag.starts_with("OffsetTime")
}

/// The group and name of a tag that the plan is allowed to change.
fn intended(f: &FilePlan, key: &str) -> bool {
    let (group, tag) = key.split_once(':').unwrap_or(("", key));
    let zone = f.adds_zone()
        && match tag {
            "OffsetTime" | "OffsetTimeOriginal" | "OffsetTimeDigitized" => group == "ExifIFD",
            "CreationDate" => group == "Keys",
            "DateTimeOriginal" => group == "XMP-exif",
            "DateCreated" => group == "XMP-photoshop",
            _ => false,
        };
    // A correction changes only the dates that it knows how to change.
    let fix = f.fixes()
        && match tag {
            "OffsetTime" | "OffsetTimeOriginal" | "OffsetTimeDigitized" | "DateTimeOriginal" => group == "ExifIFD" || key == "XMP-exif:DateTimeOriginal",
            "CreationDate" => group == "Keys",
            "DateCreated" if group == "XMP-photoshop" => true,
            "TimeCreated" => f.dates.iter().any(|(d, _)| d.tag == "IPTC:DateCreated") && group == "IPTC",
            "DigitalCreationTime" => f.dates.iter().any(|(d, _)| d.tag == "IPTC:DigitalCreationDate") && group == "IPTC",
            "IPTCDigest" => f.facts.iptc_digest && f.dates.iter().any(|(d, _)| d.tag.starts_with("IPTC")),
            _ => f.dates.iter().any(|(d, _)| d.tag == key),
        };
    let keywords = f.tags()
        && match tag {
            "Subject" => group == "XMP-dc",
            "HierarchicalSubject" => group == "XMP-lr",
            // ExifTool drops the version of a record that has nothing left in it.
            "Keywords" | "ApplicationRecordVersion" => group == "IPTC" && f.iptc_keywords(),
            "IPTCDigest" => f.facts.iptc_digest && f.iptc_keywords(),
            _ => false,
        };
    let mark = f.marks() && matches!(key, "XMP-xmp:Rating" | "XMP-xmpDM:Pick" | "XMP-xmpDM:Good" | "XMP-xmp:Label");
    let texts = f.titles()
        && (f.text_args().iter().any(|(k, _)| *k == key)
            || f.iptc_texts() && (key == "IPTC:ApplicationRecordVersion" || f.facts.iptc_digest && tag == "IPTCDigest"));
    zone || fix || keywords || mark || texts || f.moves() && tag.starts_with("GPS")
}

/// All values of each tag. Tags can repeat, and their order is not the point.
fn values(m: &Map<String, Value>) -> BTreeMap<String, Vec<String>> {
    let mut out: BTreeMap<String, Vec<String>> = BTreeMap::new();
    for (k, v) in m {
        // `ExifIFD:Copy1:ISO` is another `ExifIFD:ISO`.
        let key: Vec<&str> = k.split(':').filter(|p| !p.strip_prefix("Copy").is_some_and(|n| n.bytes().all(|b| b.is_ascii_digit()))).collect();
        // A list, such as keywords, is its items.
        let items = match v {
            Value::Array(a) => a.iter().collect(),
            v => vec![v],
        };
        out.entry(key.join(":")).or_default().extend(items.into_iter().map(|v| v.as_str().map_or_else(|| v.to_string(), Into::into)));
    }
    out.values_mut().for_each(|v| v.sort());
    out
}

/// Tags that come with a new container.
fn structural(key: &str) -> bool {
    let tag = key.rsplit(':').next().unwrap_or(key);
    tag.starts_with("Handler") || matches!(tag, "ExifByteOrder" | "XResolution" | "YResolution" | "ResolutionUnit" | "YCbCrPositioning" | "ExifVersion" | "ComponentsConfiguration" | "FlashpixVersion" | "ColorSpace" | "ExifImageWidth" | "ExifImageHeight")
}

/// Compares the copy with the original.
fn check(f: &FilePlan, old: Option<&Map<String, Value>>, new: &Map<String, Value>) -> std::result::Result<(), String> {
    if let Some(e) = new.get("ExifTool:Error") {
        return Err(format!("{e}"));
    }
    // HEIC keeps EXIF among the pictures, so the whole block grows. The hash covers the pictures alone.
    let hashed = |m: &Map<String, Value>| m.keys().any(|k| k.ends_with(":ImageDataHash"));
    let block = f.facts.kind != Some(crate::folder::Kind::Video) && hashed(new) && old.is_some_and(hashed);
    let new = values(new);
    let short = |v: Option<&Vec<String>>| v.map_or("-".into(), |v| v.join(", ").chars().take(60).collect::<String>());
    if let Some(old) = old.map(values) {
        // Damaged maker notes are repaired by ExifTool, and more of them can then be read.
        let repaired = old.contains_key("ExifTool:Warning");
        for key in old.keys().chain(new.keys()).filter(|k| !incidental(k) && !intended(f, k) && !(block && *k == "QuickTime:MediaData")) {
            let (mut added, was) = (new.get(key).cloned().unwrap_or_default(), old.get(key).cloned().unwrap_or_default());
            let kept = was.iter().all(|v| added.iter().position(|a| a == v).map(|i| added.remove(i)).is_some());
            if !kept || !added.is_empty() && !structural(key) && !repaired {
                return Err(format!("{key}: {} → {}", short(old.get(key)), short(new.get(key))));
            }
        }
    }
    // What was asked is there.
    let text = |k: &str| new.get(k).and_then(|v| v.first()).cloned().unwrap_or_default();
    let number = |k: &str| text(k).parse::<f64>().ok();
    let video = f.facts.kind == Some(crate::folder::Kind::Video);
    let side = f.sidecar.is_some();
    for a in f.args() {
        let Some((key, want)) = a.strip_prefix('-').and_then(|a| a.split_once('=')) else { continue };
        // Positions are numbers and are compared as such below.
        if key.contains("GPS") || want.is_empty() || key == "Photoshop:IPTCDigest" {
            continue;
        }
        // Yes and no come back as JSON `true` and `false`.
        if !new.get(key).is_some_and(|v| v.iter().any(|v| v == want || key == "XMP-xmpDM:Good" && v.eq_ignore_ascii_case(want))) {
            return Err(format!("{key}: {} ≠ {want}", short(new.get(key))));
        }
    }
    match &f.point {
        PointChange::Set { to, .. } => {
            let (group, sign) = if side || video { ("XMP-exif", false) } else { ("GPS", true) };
            let get = |tag: &str, neg: &str| {
                let v = number(&format!("{group}:{tag}"))?;
                Some(if sign && text(&format!("GPS:{tag}Ref")) == neg { -v } else { v })
            };
            let there = get("GPSLatitude", "S").zip(get("GPSLongitude", "W")).map(|(lat, lon)| crate::Point { lat, lon });
            if !there.is_some_and(|p| p.same(to)) {
                return Err(format!("position: {there:?}"));
            }
        }
        PointChange::Remove { .. } => {
            if let Some(k) = new.keys().find(|k| k.contains(":GPSLatitude") || k.contains(":GPSCoordinates")) {
                return Err(format!("{k}: {}", short(new.get(k))));
            }
        }
        _ => {}
    }
    // Exactly the keywords that were asked for, nothing left of the old ones.
    if let crate::plan::KeywordChange::Set { to, .. } = &f.keywords {
        let flat = crate::keywords::flat(to);
        let iptc = f.args().into_iter().any(|a| a.starts_with("-IPTC:Keywords=") && a != "-IPTC:Keywords=");
        let mut lists = vec![("XMP-dc:Subject", flat.clone()), ("XMP-lr:HierarchicalSubject", to.clone())];
        if f.iptc_keywords() {
            lists.push(("IPTC:Keywords", if iptc { flat } else { vec![] }));
        }
        for (key, mut want) in lists {
            let mut there = new.get(key).cloned().unwrap_or_default();
            there.sort();
            want.sort();
            if there != want {
                return Err(format!("{key}: {} ≠ {}", short(Some(&there)), want.join(", ")));
            }
        }
    }
    Ok(())
}

/// Compares the picture data of a JPEG without the help of ExifTool.
fn check_jpeg(f: &FilePlan, copy: &Path) -> std::result::Result<(), String> {
    let jpeg = f.sidecar.is_none() && f.path.extension().is_some_and(|e| e.eq_ignore_ascii_case("jpg") || e.eq_ignore_ascii_case("jpeg"));
    if !jpeg {
        return Ok(());
    }
    let read = |p: &Path| {
        let mut v = vec![];
        fs::File::open(p).and_then(|mut f| f.read_to_end(&mut v)).map_err(|e| e.to_string()).map(|_| v)
    };
    let (a, b) = (read(&f.path)?, read(copy)?);
    match (picture(&a), picture(&b)) {
        (Some(a), Some(b)) if a == b => Ok(()),
        (None, None) => Ok(()),
        _ => Err("the picture data differ".into()),
    }
}

/// Everything in a JPEG except for metadata: tables, frame headers and the data from the first scan to the end.
fn picture(d: &[u8]) -> Option<Vec<&[u8]>> {
    let mut out = vec![];
    if d.get(..2)? != [0xff, 0xd8] {
        return None;
    }
    let mut i = 2;
    loop {
        while *d.get(i)? == 0xff && *d.get(i + 1)? == 0xff {
            i += 1;
        }
        let (m, marker) = (*d.get(i)?, *d.get(i + 1)?);
        if m != 0xff {
            return None;
        }
        if marker == 0xda {
            out.push(&d[i..]);
            return Some(out);
        }
        let len = u16::from_be_bytes([*d.get(i + 2)?, *d.get(i + 3)?]) as usize;
        let segment = d.get(i..i + 2 + len)?;
        // APP0 to APP15 and comments are metadata.
        if !(0xe0..=0xef).contains(&marker) && marker != 0xfe {
            out.push(segment);
        }
        i += 2 + len;
    }
}
