//! Reads what files say about themselves: time, zone, position, camera.

use jiff::civil::DateTime;
use jiff::tz::TimeZone;
use jiff::Timestamp;
use serde::{Deserialize, Serialize};
use serde_json::{Map, Value};
use std::collections::HashMap;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicUsize, Ordering::Relaxed};
use std::sync::Mutex;

use crate::cache::{self, Answer, Cache};
use crate::exiftool::{arg, ExifTool};
use crate::folder::{kind, sidecar, Kind};
use crate::zone::{self, Local, TwiceHour, VideoTime};
use crate::{Point, Result, Stamp};

#[derive(Clone, Debug, Default, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Facts {
    pub path: PathBuf,
    #[serde(skip)]
    pub kind: Option<Kind>,
    /// State of the files when they were read; the page gets only the size, as `bytes`.
    #[serde(rename = "bytes", serialize_with = "bytes_of")]
    pub stamp: Option<Stamp>,
    #[serde(skip)]
    pub sidecar: Option<Stamp>,
    pub error: Option<String>,
    /// `2026-07-15T12:00:00`; for videos without a zone it is what the file stores, see `clock_is_utc`.
    pub taken: Option<String>,
    /// The time comes from the clock of a video, which usually runs in UTC.
    pub video_clock: bool,
    pub offset: Option<String>,
    pub point: Option<Point>,
    pub altitude: Option<f64>,
    /// The position is inside a raw file, which is never written.
    pub point_in_raw: bool,
    /// The file also has a position in XMP, which must not contradict the main one.
    #[serde(skip)]
    pub xmp_point: bool,
    /// The dates that have to move together when the time is corrected.
    #[serde(skip)]
    pub dates: Vec<Stored>,
    #[serde(skip)]
    pub iptc_digest: bool,
    /// Fractions of the second for the sidecar, such as `.25`; they keep a burst in order.
    #[serde(skip)]
    pub fraction: String,
    pub author: Option<String>,
    pub camera: Option<String>,
    pub lens: Option<String>,
    pub exposure: Option<String>,
    /// The same as numbers, for filters: ISO, the f-number, the focal length in mm and the exposure time such as `1/250`.
    pub iso: Option<u32>,
    pub aperture: Option<f64>,
    pub focal: Option<f64>,
    pub shutter: Option<String>,
    pub dimensions: Option<String>,
    pub duration: Option<String>,
    /// What a video is, for its details and filters.
    pub video: Option<Video>,
    /// Paths of keywords, see `keywords`.
    pub keywords: Vec<String>,
    /// Stars from 0 to 5, as `xmp:Rating`.
    pub rating: u8,
    /// 1 picked, -1 rejected, 0 neither: the flags of Lightroom, `xmpDM:pick`.
    pub flag: i8,
    /// The text of the color label, `xmp:Label`, such as `Red`; empty without one.
    pub label: String,
    /// The file has IPTC keywords, which have to agree with the others.
    #[serde(skip)]
    pub iptc_keywords: bool,
    /// Text in the IPTC block is UTF-8, so any keyword can be written there.
    #[serde(skip)]
    pub iptc_utf8: bool,
    /// The title, the description (caption) and the copyright, as Lightroom shows them; empty without one.
    pub title: String,
    pub description: String,
    pub rights: String,
    /// Other places in the file that hold the same texts and have to agree with XMP.
    #[serde(skip)]
    pub text_tags: TextTags,
}

/// Which copies of the title, the description and the copyright a file has besides XMP.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct TextTags {
    pub iptc_title: bool,
    pub iptc_description: bool,
    pub iptc_rights: bool,
    pub exif_description: bool,
    pub exif_rights: bool,
}

/// How a video was recorded.
#[derive(Clone, Debug, Default, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Video {
    pub seconds: Option<f64>,
    /// Width and height as the video is shown, turned as the phone was held.
    pub width: Option<u32>,
    pub height: Option<u32>,
    pub fps: Option<f64>,
    /// `HEVC`, `H.264`, `ProRes`, `AV1`, or what the file says.
    pub codec: Option<String>,
    /// Recorded in HDR (HLG or PQ), as iPhones do by default.
    pub hdr: bool,
}

/// A date in a file: the tag that ExifTool writes, its time, and fractions of a second such as `.25`.
#[derive(Clone, Debug, PartialEq)]
pub struct Stored {
    pub tag: &'static str,
    pub time: DateTime,
    pub fraction: String,
}

const TAGS: &[&str] = &[
    "-fast", "-G0", "-a", "-Make", "-Model", "-LensModel", "-LensID", "-Lens", "-ExposureTime", "-FNumber", "-ISO", "-FocalLength",
    "-DateTimeOriginal", "-CreateDate", "-CreationDate", "-OffsetTimeOriginal", "-OffsetTime", "-OffsetTimeDigitized", "-ImageSize", "-Duration",
    "-GPSLatitude#", "-GPSLatitudeRef#", "-GPSLongitude#", "-GPSLongitudeRef#", "-GPSAltitude#", "-GPSCoordinates#", "-GPSPosition#",
    "-DateCreated", "-TimeCreated", "-DigitalCreationDate", "-DigitalCreationTime", "-IPTCDigest",
    "-SubSecTimeOriginal", "-Artist", "-Creator", "-By-line", "-Subject", "-HierarchicalSubject", "-Keywords", "-CodedCharacterSet#",
    "-XMP:Rating#", "-EXIF:Rating#", "-XMP:Pick#", "-XMP:Good#", "-XMP:Label",
    "-XMP:Title", "-XMP:Description", "-XMP:Rights", "-IPTC:ObjectName", "-IPTC:Caption-Abstract", "-IPTC:CopyrightNotice", "-EXIF:ImageDescription", "-EXIF:Copyright",
    "-VideoFrameRate#", "-CompressorID", "-VideoCodec", "-VideoStreamType", "-TransferCharacteristics#", "-Rotation#",
];
const BATCH: usize = 60;

/// The arguments that files are read with; answers read with others are not used again.
pub fn tags() -> &'static [&'static str] {
    TAGS
}

/// Reads files, several at a time. `progress` gets the number of files finished. With a cache, files that did
/// not change since they were read are not read again, and what is read is kept there.
pub fn read(tool: &ExifTool, cache: Option<&Cache>, files: &[PathBuf], progress: &(dyn Fn(usize) + Sync)) -> Result<Vec<Facts>> {
    let raw_side = |f: &Path| (kind(f) == Some(Kind::Raw)).then(|| sidecar(f));
    let mut known = cache.map(|c| c.find(files, raw_side)).unwrap_or_default();
    let todo: Vec<PathBuf> = files.iter().filter(|f| !known.contains_key(*f)).cloned().collect();
    let cached = files.len() - todo.len();
    if cached > 0 {
        progress(cached);
    }
    let batches: Vec<&[PathBuf]> = todo.chunks(BATCH).collect();
    let (next, done) = (AtomicUsize::new(0), AtomicUsize::new(cached));
    let results: Mutex<Vec<Option<Result<Vec<(PathBuf, Answer)>>>>> = Mutex::new((0..batches.len()).map(|_| None).collect());
    let workers = std::thread::available_parallelism().map_or(2, |n| n.get()).clamp(1, 4).min(batches.len());
    std::thread::scope(|s| {
        for _ in 0..workers {
            s.spawn(|| loop {
                let i = next.fetch_add(1, Relaxed);
                let Some(batch) = batches.get(i) else { return };
                let r = read_batch(tool, batch);
                if r.is_err() {
                    next.store(batches.len(), Relaxed);
                }
                results.lock().unwrap()[i] = Some(r);
                progress(done.fetch_add(batch.len(), Relaxed) + batch.len());
            });
        }
    });
    let mut failed = None;
    let mut new = vec![];
    for r in results.into_inner().unwrap().into_iter().flatten() {
        match r {
            Ok(r) => new.extend(r),
            Err(e) => failed = failed.or(Some(e)),
        }
    }
    // What was read before a failure or a cancel is kept all the same.
    if let Some(c) = cache {
        c.put(new.iter().filter(|(_, a)| a.file.is_some() && !a.main.is_empty()).cloned().collect());
    }
    if let Some(e) = failed {
        return Err(e);
    }
    known.extend(new);
    Ok(files.iter().map(|f| known.get(f).map_or_else(|| unread(f), |a| build(f, a))).collect())
}

fn unread(path: &Path) -> Facts {
    Facts { path: path.into(), kind: kind(path), error: Some("cannot be read".into()), ..Default::default() }
}

/// The facts of a file from what ExifTool said about it.
pub fn build(path: &Path, a: &Answer) -> Facts {
    let stamp = |s: &crate::cache::State| {
        s.map(|(size, nanos, _)| Stamp { size, time: Some(std::time::UNIX_EPOCH + std::time::Duration::from_nanos(nanos)) })
    };
    let mut f = Facts { path: path.into(), kind: kind(path), stamp: stamp(&a.file), sidecar: stamp(&a.side), ..Default::default() };
    if a.main.is_empty() {
        f.error = Some("cannot be read".into());
    } else {
        fill(&mut f, &a.main);
    }
    if let Some(m) = &a.sidecar {
        overlay(&mut f, m);
    }
    f
}

fn read_batch(tool: &ExifTool, files: &[PathBuf]) -> Result<Vec<(PathBuf, Answer)>> {
    // States are taken first: a change while reading is then noticed before writing.
    let states: Vec<_> = files
        .iter()
        .map(|f| {
            let side = (kind(f) == Some(Kind::Raw)).then(|| sidecar(f)).filter(|s| s.exists());
            (cache::state(f), side.as_deref().and_then(cache::state), side)
        })
        .collect();
    let mut names: Vec<String> = files.iter().map(|f| arg(f)).collect();
    names.extend(states.iter().filter_map(|s| s.2.as_deref()).map(arg));
    let mut found: HashMap<String, Map<String, Value>> =
        tool.json(TAGS, &names, None)?.into_iter().filter_map(|m| Some((m.get("SourceFile")?.as_str()?.to_string(), m))).collect();
    let mut take = |p: &Path| {
        let mut m = found.remove(&arg(p).replace('\\', if cfg!(windows) { "/" } else { "\\" }))?;
        m.remove("SourceFile");
        Some(m)
    };
    Ok(files
        .iter()
        .zip(states)
        .map(|(path, (file, side_state, side))| {
            let main = take(path).unwrap_or_default();
            let sidecar = side.as_deref().and_then(&mut take);
            (path.clone(), Answer { file, side: side_state, main, sidecar })
        })
        .collect())
}

fn text(m: &Map<String, Value>, group: &str, tag: &str) -> Option<String> {
    let s = match m.get(&format!("{group}:{tag}"))? {
        Value::String(s) => s.trim().to_string(),
        Value::Number(n) => n.to_string(),
        _ => return None,
    };
    (!s.is_empty()).then_some(s)
}

/// The value from the first of the groups that has one, else from any.
fn any(m: &Map<String, Value>, tag: &str) -> Option<String> {
    ["EXIF", "XMP", "QuickTime", "Composite", "MakerNotes"].iter().find_map(|g| text(m, g, tag)).or_else(|| {
        let end = format!(":{tag}");
        m.keys().find(|k| k.ends_with(&end)).and_then(|k| text(m, k.strip_suffix(&end)?, tag))
    })
}

/// The number at the start of a text such as `50.0 mm` or `200, 0`.
fn lead(s: &str) -> Option<f64> {
    let end = s.find(|c: char| !(c.is_ascii_digit() || c == '.')).unwrap_or(s.len());
    s[..end].parse().ok().filter(|v: &f64| v.is_finite())
}

fn number(m: &Map<String, Value>, group: &str, tag: &str) -> Option<f64> {
    text(m, group, tag)?.parse().ok().filter(|v: &f64| v.is_finite())
}

/// Splits `2026:07:15 12:00:00.00+02:00` into the time and the zone.
fn date(s: &str) -> Option<(DateTime, Option<String>)> {
    let head = s.get(..19)?;
    let b = head.as_bytes();
    if b[4] != b':' || b[7] != b':' || head.starts_with("0000") {
        return None;
    }
    let iso = format!("{}-{}-{}T{}", &head[..4], &head[5..7], &head[8..10], &head[11..]);
    let rest = s[19..].trim_start_matches(|c: char| c == '.' || c.is_ascii_digit());
    Some((iso.parse().ok()?, zone::parse(rest).and_then(zone::text)))
}

fn dates(m: &Map<String, Value>) -> Vec<Stored> {
    let whole = |key: &str| m.get(key).and_then(Value::as_str).map(str::to_string);
    let iptc = |d: &str, t: &str| Some(format!("{} {}", whole(d)?, whole(t)?));
    [
        ("ExifIFD:DateTimeOriginal", whole("EXIF:DateTimeOriginal")),
        ("ExifIFD:CreateDate", whole("EXIF:CreateDate")),
        ("XMP-exif:DateTimeOriginal", whole("XMP:DateTimeOriginal")),
        ("XMP-photoshop:DateCreated", whole("XMP:DateCreated")),
        ("XMP-xmp:CreateDate", whole("XMP:CreateDate")),
        ("IPTC:DateCreated", iptc("IPTC:DateCreated", "IPTC:TimeCreated")),
        ("IPTC:DigitalCreationDate", iptc("IPTC:DigitalCreationDate", "IPTC:DigitalCreationTime")),
    ]
    .into_iter()
    .filter_map(|(tag, s)| {
        let s = s?;
        let fraction = s.get(19..).filter(|r| r.starts_with('.')).map(|r| format!(".{}", r[1..].chars().take_while(char::is_ascii_digit).collect::<String>()));
        Some(Stored { tag, time: date(&s)?.0, fraction: fraction.unwrap_or_default() })
    })
    .collect()
}

fn author(m: &Map<String, Value>) -> Option<String> {
    [("EXIF", "Artist"), ("XMP", "Creator"), ("IPTC", "By-line")].iter().find_map(|(g, t)| match m.get(&format!("{g}:{t}")) {
        Some(Value::Array(a)) => a.first()?.as_str().map(Into::into),
        _ => text(m, g, t),
    })
}

/// A tag that can hold a list.
fn list(m: &Map<String, Value>, key: &str) -> Vec<String> {
    let one = |v: &Value| match v {
        Value::String(s) => Some(s.clone()),
        Value::Number(n) => Some(n.to_string()),
        _ => None,
    };
    match m.get(key) {
        Some(Value::Array(a)) => a.iter().filter_map(one).collect(),
        Some(v) => one(v).into_iter().collect(),
        None => vec![],
    }
}

fn keywords(m: &Map<String, Value>) -> Option<Vec<String>> {
    let (subject, paths, iptc) = (list(m, "XMP:Subject"), list(m, "XMP:HierarchicalSubject"), list(m, "IPTC:Keywords"));
    if subject.is_empty() && paths.is_empty() && iptc.is_empty() {
        return None;
    }
    // XMP is what photo editors keep up to date; IPTC alone comes from older programs.
    Some(crate::keywords::from_file(if subject.is_empty() && paths.is_empty() { &iptc } else { &subject }, &paths))
}

/// Stars and the flag: XMP wins, some cameras write stars into EXIF. Bridge marks a rejected photo with -1 stars.
fn marks(m: &Map<String, Value>) -> Option<(u8, i8)> {
    let rating = number(m, "XMP", "Rating").or_else(|| number(m, "EXIF", "Rating"));
    // Lightroom Classic writes `0` for no flag; `f64::signum` would make that a pick.
    let pick = number(m, "XMP", "Pick").map(|p| if p > 0.0 { 1 } else if p < 0.0 { -1 } else { 0 }).or_else(|| match m.get("XMP:Good") {
        Some(Value::Bool(b)) => Some(if *b { 1 } else { -1 }),
        Some(Value::String(s)) => Some(if s.eq_ignore_ascii_case("true") { 1 } else { -1 }),
        Some(Value::Number(n)) => Some(if n.as_f64() == Some(0.0) { -1 } else { 1 }),
        _ => None,
    });
    if rating.is_none() && pick.is_none() {
        return None;
    }
    let r = rating.unwrap_or(0.0);
    let flag = pick.unwrap_or(if r < 0.0 { -1 } else { 0 });
    Some((r.clamp(0.0, 5.0).round() as u8, flag))
}

/// Texts that cameras put into `ImageDescription` by themselves; nobody wrote them.
fn camera_text(s: &str) -> bool {
    let s = s.trim().to_uppercase();
    s.is_empty() || s.chars().all(|c| c == '.' || c.is_whitespace()) || s == "DEFAULT" || ["DIGITAL CAMERA", "SONY DSC", "DIGITAL STILL CAMERA"].iter().any(|j| s.ends_with(j))
}

/// The title, the description and the copyright: XMP wins, as in Lightroom, then IPTC and EXIF.
fn texts(m: &Map<String, Value>) -> (Option<String>, Option<String>, Option<String>) {
    let title = text(m, "XMP", "Title").or_else(|| text(m, "IPTC", "ObjectName"));
    let exif_description = text(m, "EXIF", "ImageDescription").filter(|d| !camera_text(d));
    let description = text(m, "XMP", "Description").or_else(|| text(m, "IPTC", "Caption-Abstract")).or(exif_description);
    let rights = text(m, "XMP", "Rights").or_else(|| text(m, "IPTC", "CopyrightNotice")).or_else(|| text(m, "EXIF", "Copyright"));
    (title, description, rights)
}

/// The color label as Lightroom and Bridge write it: the name of the label in their set, not a color.
fn label(m: &Map<String, Value>) -> Option<String> {
    text(m, "XMP", "Label").map(|l| l.trim().to_string())
}

fn exif_point(m: &Map<String, Value>) -> Option<Point> {
    let signed = |tag: &str, negative: &str| {
        let v = number(m, "EXIF", tag)?;
        let r = text(m, "EXIF", &format!("{tag}Ref")).unwrap_or_default();
        Some(if r.to_uppercase().starts_with(negative) { -v.abs() } else { v })
    };
    place(signed("GPSLatitude", "S")?, signed("GPSLongitude", "W")?)
}

fn xmp_point(m: &Map<String, Value>) -> Option<Point> {
    place(number(m, "XMP", "GPSLatitude")?, number(m, "XMP", "GPSLongitude")?)
}

fn video_point(m: &Map<String, Value>) -> Option<Point> {
    let s = text(m, "QuickTime", "GPSCoordinates")?;
    let mut n = s.split([' ', ',']).filter(|p| !p.is_empty()).map(|p| p.parse::<f64>().ok());
    place(n.next()??, n.next()??)
}

/// Cameras without a signal store 0, 0.
fn place(lat: f64, lon: f64) -> Option<Point> {
    Point::new(lat, lon).filter(|p| p.lat != 0.0 || p.lon != 0.0)
}

fn fill(f: &mut Facts, m: &Map<String, Value>) {
    if let Some(e) = m.get("ExifTool:Error").or_else(|| m.get("Error")).and_then(Value::as_str) {
        f.error = Some(e.to_string());
    }
    let is_video = matches!(f.kind, Some(Kind::Video | Kind::VideoReadOnly));
    if is_video {
        // A time with a zone is certain; the plain clock of the file is not.
        let zoned = [text(m, "QuickTime", "CreationDate"), text(m, "XMP", "DateTimeOriginal"), any(m, "DateTimeOriginal")];
        if let Some((t, z)) = zoned.into_iter().flatten().filter_map(|s| date(&s)).find(|d| d.1.is_some()) {
            f.taken = Some(t.to_string());
            f.offset = z;
        } else if let Some((t, _)) = text(m, "QuickTime", "CreateDate").and_then(|s| date(&s)) {
            f.taken = Some(t.to_string());
            f.video_clock = true;
        } else if let Some((t, _)) = any(m, "DateTimeOriginal").and_then(|s| date(&s)) {
            f.taken = Some(t.to_string());
        }
        f.duration = any(m, "Duration");
        f.video = Some(video(m));
        f.point = video_point(m).or_else(|| xmp_point(m)).or_else(|| exif_point(m));
    } else {
        let when = any(m, "DateTimeOriginal").and_then(|s| date(&s)).or_else(|| any(m, "CreateDate").and_then(|s| date(&s)));
        if let Some((t, z)) = when {
            f.taken = Some(t.to_string());
            f.offset = z;
        }
        // Any of the three is a zone that must stay, even an odd one.
        let offsets = ["OffsetTimeOriginal", "OffsetTime", "OffsetTimeDigitized"].map(|t| any(m, t));
        if let Some(o) = offsets.into_iter().flatten().find(|o| o.contains(|c: char| c.is_ascii_digit() || c == 'Z')) {
            f.offset = Some(zone::parse(&o).and_then(zone::text).unwrap_or(o));
        }
        f.point = exif_point(m).or_else(|| xmp_point(m));
    }
    f.dates = if f.kind == Some(Kind::Raw) { vec![] } else { dates(m) };
    f.author = author(m);
    f.keywords = keywords(m).unwrap_or_default();
    (f.rating, f.flag) = marks(m).unwrap_or_default();
    f.label = label(m).unwrap_or_default();
    f.iptc_keywords = m.contains_key("IPTC:Keywords");
    let (title, description, rights) = texts(m);
    (f.title, f.description, f.rights) = (title.unwrap_or_default(), description.unwrap_or_default(), rights.unwrap_or_default());
    f.text_tags = TextTags {
        iptc_title: m.contains_key("IPTC:ObjectName"),
        iptc_description: m.contains_key("IPTC:Caption-Abstract"),
        iptc_rights: m.contains_key("IPTC:CopyrightNotice"),
        exif_description: m.contains_key("EXIF:ImageDescription"),
        exif_rights: m.contains_key("EXIF:Copyright"),
    };
    // ExifTool writes 0x1b 0x25 0x47 as the text `\x1b%G`.
    f.iptc_utf8 = m.get("IPTC:CodedCharacterSet").and_then(Value::as_str).is_some_and(|c| c.contains("%G"));
    f.fraction = text(m, "EXIF", "SubSecTimeOriginal").filter(|s| s.bytes().all(|b| b.is_ascii_digit())).map(|s| format!(".{s}")).unwrap_or_default();
    f.iptc_digest = m.contains_key("Photoshop:IPTCDigest");
    f.xmp_point = m.contains_key("XMP:GPSLatitude") || m.contains_key("XMP:GPSLongitude");
    f.altitude = f.point.and_then(|_| number(m, "Composite", "GPSAltitude").or_else(|| number(m, "EXIF", "GPSAltitude")));
    f.point_in_raw = f.kind == Some(Kind::Raw) && f.point.is_some();
    f.dimensions = any(m, "ImageSize").map(|s| s.replace('x', " × "));
    let (make, model) = (any(m, "Make"), any(m, "Model"));
    f.camera = match (make, model) {
        (Some(make), Some(model)) => {
            let brand = make.split_whitespace().next().unwrap_or_default().to_lowercase();
            Some(if model.to_lowercase().starts_with(&brand) { model } else { format!("{make} {model}") })
        }
        (a, b) => b.or(a),
    };
    f.lens = ["LensModel", "LensID", "Lens"].iter().find_map(|t| any(m, t)).filter(|l| !l.starts_with("Unknown") && l != "----");
    let parts = [
        any(m, "ExposureTime").map(|s| s + " s"),
        any(m, "FNumber").map(|s| "f/".to_string() + &s),
        any(m, "ISO").map(|s| "ISO ".to_string() + &s),
        any(m, "FocalLength"),
    ];
    let parts: Vec<String> = parts.into_iter().flatten().collect();
    f.iso = any(m, "ISO").and_then(|s| lead(&s)).filter(|v| *v > 0.0 && *v < 10_000_000.0).map(|v| v.round() as u32);
    f.aperture = any(m, "FNumber").and_then(|s| lead(&s)).filter(|v| *v > 0.0);
    f.focal = any(m, "FocalLength").and_then(|s| lead(&s)).filter(|v| *v > 0.0);
    f.shutter = any(m, "ExposureTime");
    f.exposure = (!parts.is_empty()).then(|| parts.join(" · "));
}

fn video(m: &Map<String, Value>) -> Video {
    let size = any(m, "ImageSize").and_then(|s| {
        let (w, h) = s.split_once(['x', ' '])?;
        Some((w.trim().parse::<u32>().ok()?, h.trim().parse::<u32>().ok()?))
    });
    let turned = number(m, "Composite", "Rotation").is_some_and(|r| (r.round() as i64).rem_euclid(180) == 90);
    let size = size.map(|(w, h)| if turned { (h, w) } else { (w, h) });
    Video {
        seconds: any(m, "Duration").as_deref().and_then(seconds),
        width: size.map(|s| s.0),
        height: size.map(|s| s.1),
        fps: any(m, "VideoFrameRate").and_then(|s| lead(&s)).filter(|v| *v > 0.0 && *v < 10_000.0).map(|v| (v * 100.0).round() / 100.0),
        codec: ["CompressorID", "VideoCodec", "VideoStreamType"].iter().find_map(|t| any(m, t)).and_then(|c| codec(&c)),
        // 16 is PQ, 18 is HLG.
        hdr: number(m, "QuickTime", "TransferCharacteristics").is_some_and(|t| t == 16.0 || t == 18.0),
    }
}

/// Seconds from what ExifTool prints: `2.50 s`, `0:01:15` or `1:02:03 (approx)`.
fn seconds(s: &str) -> Option<f64> {
    let s = s.trim_end_matches("(approx)").trim();
    if let Some(n) = s.strip_suffix('s') {
        return n.trim().parse().ok().filter(|v: &f64| v.is_finite() && *v >= 0.0);
    }
    let parts: Vec<f64> = s.split(':').map(|p| p.trim().parse().ok()).collect::<Option<_>>()?;
    (2..=3).contains(&parts.len()).then(|| parts.iter().fold(0.0, |all, p| all * 60.0 + p)).filter(|v| v.is_finite())
}

/// A name that people know for the codes that files store.
fn codec(code: &str) -> Option<String> {
    let c = code.trim().trim_matches('\0');
    let lower = c.to_lowercase();
    let known = match lower.as_str() {
        "hvc1" | "hev1" | "dvh1" | "dvhe" | "hevc" | "h265" | "x265" => "HEVC",
        "avc1" | "avc3" | "dva1" | "dvav" | "h264" | "x264" => "H.264",
        "ap4h" | "ap4x" | "apch" | "apcn" | "apcs" | "apco" | "aprh" | "aprn" => "ProRes",
        "av01" => "AV1",
        "vp09" | "vp90" => "VP9",
        "mp4v" | "xvid" | "divx" | "dx50" => "MPEG-4",
        "mjpg" | "mjpa" | "mjpb" | "jpeg" => "Motion JPEG",
        _ if lower.contains("hevc") || lower.contains("h.265") => "HEVC",
        _ if lower.contains("avc") || lower.contains("h.264") => "H.264",
        _ if lower.contains("mpeg-2") || lower.contains("mpeg2") => "MPEG-2",
        _ => return (!c.is_empty()).then(|| c.to_string()),
    };
    Some(known.into())
}

/// What a sidecar says wins over the raw file, as in photo editors.
fn overlay(f: &mut Facts, m: &Map<String, Value>) {
    if let Some(e) = m.get("ExifTool:Error").and_then(Value::as_str) {
        f.error = Some(format!("{}: {e}", sidecar(&f.path).file_name().unwrap_or_default().to_string_lossy()));
    }
    let when = ["DateTimeOriginal", "DateCreated", "CreateDate"].iter().find_map(|t| text(m, "XMP", t)).and_then(|s| date(&s));
    if let Some((t, z)) = when {
        f.taken = Some(t.to_string());
        f.offset = z.or(f.offset.take());
    }
    f.dates = dates(m);
    f.author = author(m).or(f.author.take());
    if let Some(k) = keywords(m) {
        f.keywords = k;
    }
    if let Some((r, flag)) = marks(m) {
        (f.rating, f.flag) = (r, flag);
    }
    if let Some(l) = label(m) {
        f.label = l;
    }
    // The raw file is never written, so only XMP in the sidecar counts as a new text.
    if let Some(t) = text(m, "XMP", "Title") {
        f.title = t;
    }
    if let Some(d) = text(m, "XMP", "Description") {
        f.description = d;
    }
    if let Some(r) = text(m, "XMP", "Rights") {
        f.rights = r;
    }
    if let Some(d) = f.dates.iter().find(|d| d.tag == "XMP-exif:DateTimeOriginal" || d.tag == "XMP-photoshop:DateCreated") {
        f.fraction = d.fraction.clone();
    }
    if let Some(p) = xmp_point(m) {
        f.point = Some(p);
        f.altitude = number(m, "XMP", "GPSAltitude");
        f.point_in_raw = false;
    }
}

impl Facts {
    /// Local time, offset and moment of the photo, with `zone` filling in what the file does not say.
    pub fn time_in(&self, zone: &TimeZone, twice: TwiceHour, video: VideoTime) -> std::result::Result<(DateTime, jiff::tz::Offset), Unknown> {
        let t: DateTime = self.taken.as_deref().and_then(|t| t.parse().ok()).ok_or(Unknown::NoDate)?;
        if let Some(o) = self.offset.as_deref().and_then(zone::parse) {
            return Ok((t, o));
        }
        if self.video_clock && video == VideoTime::Utc {
            let at = TimeZone::UTC.to_timestamp(t).map_err(|_| Unknown::NoDate)?;
            let o = zone::offset_of_instant(zone, at);
            return Ok((o.to_datetime(at), o));
        }
        match zone::offset_of_local(zone, t, twice) {
            Local::Offset(o) => Ok((t, o)),
            Local::Twice => Err(Unknown::Twice),
            Local::Never => Err(Unknown::Never),
        }
    }

    /// Corrects a time that the camera recorded: the photo then has the time of `zone`.
    pub fn fixed(&self, t: DateTime, fix: &Fix, zone: &TimeZone, twice: TwiceHour) -> std::result::Result<(DateTime, jiff::tz::Offset), Unknown> {
        let t = t.checked_add(jiff::SignedDuration::from_secs(fix.shift)).map_err(|_| Unknown::NoDate)?;
        let offset = |z: &TimeZone| match zone::offset_of_local(z, t, twice) {
            Local::Offset(o) => Ok(o),
            Local::Twice => Err(Unknown::Twice),
            Local::Never => Err(Unknown::Never),
        };
        match &fix.clock {
            None => Ok((t, offset(zone)?)),
            Some(z) => {
                let clock = zone::find(z).ok_or(Unknown::NoDate)?;
                let at = offset(&clock)?.to_timestamp(t).map_err(|_| Unknown::NoDate)?;
                let o = zone::offset_of_instant(zone, at);
                Ok((o.to_datetime(at), o))
            }
        }
    }

    /// The corrected time of this photo.
    pub fn fixed_time(&self, fix: &Fix, zone: &TimeZone, twice: TwiceHour, video: VideoTime) -> std::result::Result<(DateTime, jiff::tz::Offset), Unknown> {
        let t: DateTime = self.taken.as_deref().and_then(|t| t.parse().ok()).ok_or(Unknown::NoDate)?;
        if self.video_clock && video == VideoTime::Utc {
            // This clock does not depend on where the camera thinks it is.
            return self.fixed(t, &Fix { clock: Some("UTC".into()), ..fix.clone() }, zone, twice);
        }
        self.fixed(t, fix, zone, twice)
    }

    pub fn moment(&self, zone: &TimeZone, twice: TwiceHour, video: VideoTime) -> Option<Timestamp> {
        let (t, o) = self.time_in(zone, twice, video).ok()?;
        o.to_timestamp(t).ok()
    }

    /// The file and its sidecar are still as they were when read.
    pub fn unchanged(&self) -> bool {
        let side = (self.kind == Some(Kind::Raw)).then(|| Stamp::of(&sidecar(&self.path))).flatten();
        self.stamp.is_some() && Stamp::of(&self.path) == self.stamp && side == self.sidecar
    }
}

/// What was wrong with the clock of a camera.
#[derive(Clone, Debug, Default, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Fix {
    /// The zone that the clock was set to; without one it showed the time of the place.
    pub clock: Option<String>,
    /// Seconds to add, because the clock was slow or fast.
    pub shift: i64,
    /// Where the photo was taken; without one its position tells, or its folder.
    pub zone: Option<String>,
}

/// Why the offset of a photo is not known.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Unknown {
    NoDate,
    Twice,
    Never,
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn the_page_gets_the_size_of_the_file() {
        let f = Facts { stamp: Some(Stamp { size: 1234, time: None }), ..Default::default() };
        let v = serde_json::to_value(&f).unwrap();
        assert_eq!(v["bytes"], json!(1234));
        assert!(v.get("stamp").is_none() && v.get("sidecar").is_none());
        assert_eq!(serde_json::to_value(Facts::default()).unwrap()["bytes"], Value::Null);
    }

    fn facts(name: &str, v: Value) -> Facts {
        let mut f = Facts { kind: kind(Path::new(name)), ..Default::default() };
        fill(&mut f, v.as_object().unwrap());
        f
    }

    #[test]
    fn dates() {
        let d = |s: &str| date(s).map(|(t, z)| (t.to_string(), z));
        assert_eq!(d("2026:07:15 12:00:00"), Some(("2026-07-15T12:00:00".into(), None)));
        assert_eq!(d("2026:07:15 12:00:00.123+05:30"), Some(("2026-07-15T12:00:00".into(), Some("+05:30".into()))));
        assert_eq!(d("2026:07:15 12:00:00Z").unwrap().1, Some("+00:00".into()));
        for bad in ["", "0000:00:00 00:00:00", "    :  :     :  :  ", "2026:13:45 12:00:00", "2026:07:15", "ěščřžýáíéúůěščřž"] {
            assert_eq!(d(bad), None, "{bad}");
        }
    }

    #[test]
    fn a_photo() {
        let f = facts("a.jpg", json!({
            "EXIF:Make": "NIKON CORPORATION", "EXIF:Model": "NIKON D70", "EXIF:DateTimeOriginal": "2026:07:15 12:00:00",
            "EXIF:GPSLatitude": 33.5, "EXIF:GPSLatitudeRef": "S", "EXIF:GPSLongitude": 70.6, "EXIF:GPSLongitudeRef": "W",
            "XMP:GPSLatitude": 1, "EXIF:FNumber": 2.8, "EXIF:ISO": 200, "EXIF:ExposureTime": "1/250",
        }));
        assert_eq!(f.camera.as_deref(), Some("NIKON D70"));
        assert_eq!(f.point, Some(Point { lat: -33.5, lon: -70.6 }));
        assert_eq!(f.exposure.as_deref(), Some("1/250 s · f/2.8 · ISO 200"));
        assert_eq!((f.iso, f.aperture, f.shutter.as_deref(), f.focal), (Some(200), Some(2.8), Some("1/250"), None));
        assert!(f.xmp_point && f.offset.is_none());
    }

    #[test]
    fn stars_and_flags() {
        let m = |v: Value| { let f = facts("a.jpg", v); (f.rating, f.flag) };
        assert_eq!(m(json!({})), (0, 0));
        assert_eq!(m(json!({ "XMP:Rating": 4 })), (4, 0));
        assert_eq!(m(json!({ "EXIF:Rating": 2 })), (2, 0));
        assert_eq!(m(json!({ "XMP:Rating": 3, "EXIF:Rating": 1 })), (3, 0));
        assert_eq!(m(json!({ "XMP:Rating": -1 })), (0, -1));
        assert_eq!(m(json!({ "XMP:Rating": 9 })), (5, 0));
        assert_eq!(m(json!({ "XMP:Pick": 1, "XMP:Good": "True" })), (0, 1));
        assert_eq!(m(json!({ "XMP:Pick": -1, "XMP:Good": "False", "XMP:Rating": 2 })), (2, -1));
        assert_eq!(m(json!({ "XMP:Good": "True" })), (0, 1));
        assert_eq!(m(json!({ "XMP:Good": false })), (0, -1));
        // Lightroom Classic marks a photo without a flag with pick 0.
        assert_eq!(m(json!({ "XMP:Pick": 0 })), (0, 0));
        assert_eq!(m(json!({ "XMP:Pick": "0", "XMP:Rating": 3 })), (3, 0));
        assert_eq!(m(json!({ "XMP:Pick": 0, "XMP:Good": "True" })), (0, 0));
        // The sidecar of a raw file wins.
        let mut f = facts("a.orf", json!({ "EXIF:Rating": 1 }));
        overlay(&mut f, json!({ "XMP:Rating": 5, "XMP:Pick": 1 }).as_object().unwrap());
        assert_eq!((f.rating, f.flag), (5, 1));
        let mut f = facts("a.orf", json!({ "XMP:Label": "Red" }));
        assert_eq!(f.label, "Red");
        overlay(&mut f, json!({ "XMP:Label": " Modrá " }).as_object().unwrap());
        assert_eq!(f.label, "Modrá");
        overlay(&mut f, json!({ "XMP:Rating": 1 }).as_object().unwrap());
        assert_eq!(f.label, "Modrá", "a sidecar without a label keeps it");
    }

    #[test]
    fn titles_descriptions_and_copyrights() {
        let f = facts("a.jpg", json!({ "EXIF:ImageDescription": "OLYMPUS DIGITAL CAMERA         ", "EXIF:Copyright": "© Cam", "IPTC:ObjectName": "Iptc" }));
        assert_eq!((f.title.as_str(), f.description.as_str(), f.rights.as_str()), ("Iptc", "", "© Cam"), "a camera text is no description");
        assert!(f.text_tags.exif_description && f.text_tags.iptc_title && !f.text_tags.iptc_rights);
        let f = facts("a.jpg", json!({ "XMP:Title": "Xmp", "IPTC:ObjectName": "Iptc", "XMP:Description": "D", "EXIF:ImageDescription": "E", "XMP:Rights": "R", "IPTC:CopyrightNotice": "I" }));
        assert_eq!((f.title.as_str(), f.description.as_str(), f.rights.as_str()), ("Xmp", "D", "R"), "XMP wins");
        let mut f = facts("a.orf", json!({ "EXIF:Copyright": "© Cam" }));
        overlay(&mut f, json!({ "XMP:Title": "T", "XMP:Rights": "© Me" }).as_object().unwrap());
        assert_eq!((f.title.as_str(), f.rights.as_str()), ("T", "© Me"), "the sidecar wins");
        for junk in ["SONY DSC", "KODAK Digital Still Camera", "  ", "..."] {
            assert!(camera_text(junk), "{junk}");
        }
        assert!(!camera_text("Na Sněžce"));
    }

    #[test]
    fn numbers_for_filters() {
        let f = facts("a.jpg", json!({ "EXIF:ISO": "6400, 0", "EXIF:FNumber": "4.0", "EXIF:FocalLength": "50.0 mm" }));
        assert_eq!((f.iso, f.aperture, f.focal), (Some(6400), Some(4.0), Some(50.0)));
        let f = facts("a.jpg", json!({ "EXIF:ISO": "n/a", "EXIF:FNumber": 0 }));
        assert_eq!((f.iso, f.aperture), (None, None));
    }

    #[test]
    fn any_stored_zone_counts() {
        for tag in ["OffsetTimeOriginal", "OffsetTime", "OffsetTimeDigitized"] {
            let f = facts("a.jpg", json!({ "EXIF:DateTimeOriginal": "2026:07:15 12:00:00", format!("EXIF:{tag}"): "+02:00" }));
            assert_eq!(f.offset.as_deref(), Some("+02:00"));
        }
        assert_eq!(facts("a.jpg", json!({ "EXIF:OffsetTime": "   :  " })).offset, None);
        assert_eq!(facts("a.jpg", json!({ "EXIF:OffsetTime": "+2" })).offset.as_deref(), Some("+2"));
        assert_eq!(facts("a.dng", json!({ "XMP:DateTimeOriginal": "2026:07:15 12:00:00+01:00" })).offset.as_deref(), Some("+01:00"));
    }

    #[test]
    fn videos_and_zero_positions() {
        let f = facts("a.mp4", json!({ "QuickTime:CreateDate": "2026:07:15 10:00:00", "QuickTime:GPSCoordinates": "50.5 14.25 300" }));
        assert!(f.video_clock && f.offset.is_none());
        assert_eq!(f.point, Some(Point { lat: 50.5, lon: 14.25 }));
        let prague = zone::find("Europe/Prague").unwrap();
        let local = |v| f.time_in(&prague, TwiceHour::Skip, v).unwrap().0.to_string();
        assert_eq!(local(VideoTime::Utc), "2026-07-15T12:00:00");
        assert_eq!(local(VideoTime::Local), "2026-07-15T10:00:00");
        let f = facts("a.mov", json!({ "QuickTime:CreateDate": "2026:07:15 10:00:00", "QuickTime:CreationDate": "2026:07:15 12:00:00+02:00" }));
        assert_eq!((f.video_clock, f.offset.as_deref()), (false, Some("+02:00")));
        assert_eq!(facts("a.jpg", json!({ "EXIF:GPSLatitude": 0, "EXIF:GPSLongitude": 0 })).point, None);
    }

    #[test]
    fn video_details() {
        let f = facts("IMG_1.MOV", json!({ "QuickTime:Duration": "0:01:15", "Composite:ImageSize": "3840x2160", "Composite:Rotation": 90,
            "QuickTime:VideoFrameRate": 59.94, "QuickTime:CompressorID": "hvc1", "QuickTime:TransferCharacteristics": 18 }));
        let v = f.video.unwrap();
        assert_eq!((v.seconds, v.width, v.height, v.fps, v.codec.as_deref(), v.hdr), (Some(75.0), Some(2160), Some(3840), Some(59.94), Some("HEVC"), true));
        let v = facts("P1.MOV", json!({ "QuickTime:Duration": "12.50 s", "Composite:ImageSize": "1920x1080", "QuickTime:VideoFrameRate": 25,
            "QuickTime:CompressorID": "avc1", "QuickTime:TransferCharacteristics": 1 })).video.unwrap();
        assert_eq!((v.seconds, v.width, v.fps, v.codec.as_deref(), v.hdr), (Some(12.5), Some(1920), Some(25.0), Some("H.264"), false));
        assert_eq!(facts("a.mov", json!({ "QuickTime:CompressorID": "apch" })).video.unwrap().codec.as_deref(), Some("ProRes"));
        assert_eq!(facts("a.mts", json!({ "M2TS:VideoStreamType": "H.264 (AVC) Video" })).video.unwrap().codec.as_deref(), Some("H.264"));
        assert_eq!(facts("a.avi", json!({ "RIFF:VideoCodec": "cvid" })).video.unwrap().codec.as_deref(), Some("cvid"));
        assert_eq!(facts("a.mp4", json!({})).video, Some(Video::default()));
        assert_eq!(facts("a.jpg", json!({ "QuickTime:Duration": "1 s" })).video, None);
        for (s, want) in [("1:02:03 (approx)", Some(3723.0)), ("0.5 s", Some(0.5)), ("", None), ("a:b", None), ("5", None)] {
            assert_eq!(seconds(s), want, "{s}");
        }
    }

    #[test]
    fn sidecars_win() {
        let mut f = facts("a.orf", json!({ "EXIF:DateTimeOriginal": "2026:07:15 12:00:00", "EXIF:GPSLatitude": 1, "EXIF:GPSLongitude": 2 }));
        assert!(f.point_in_raw);
        overlay(&mut f, json!({ "XMP:DateTimeOriginal": "2026:07:15 13:00:00+02:00", "XMP:GPSLatitude": -5, "XMP:GPSLongitude": 6 }).as_object().unwrap());
        assert_eq!((f.taken.as_deref(), f.offset.as_deref()), (Some("2026-07-15T13:00:00"), Some("+02:00")));
        assert_eq!((f.point, f.point_in_raw), (Some(Point { lat: -5.0, lon: 6.0 }), false));
    }

    #[test]
    fn keywords() {
        let f = facts("a.jpg", json!({ "XMP:Subject": ["Zvířata", "Kos", 2026], "XMP:HierarchicalSubject": "Zvířata|Kos", "IPTC:Keywords": "old",
            "IPTC:CodedCharacterSet": "\u{1b}%G" }));
        assert_eq!(f.keywords, ["Zvířata|Kos", "2026"]);
        assert!(f.iptc_keywords && f.iptc_utf8);
        let f = facts("a.jpg", json!({ "IPTC:Keywords": ["Kos", "Praha"] }));
        assert_eq!((f.keywords.len(), f.iptc_utf8), (2, false));
        let mut f = facts("a.orf", json!({ "IPTC:Keywords": "in the raw" }));
        overlay(&mut f, json!({}).as_object().unwrap());
        assert_eq!(f.keywords, ["in the raw"]);
        overlay(&mut f, json!({ "XMP:Subject": "Kos" }).as_object().unwrap());
        assert_eq!(f.keywords, ["Kos"], "the sidecar wins");
    }

}

fn bytes_of<S: serde::Serializer>(stamp: &Option<Stamp>, s: S) -> std::result::Result<S::Ok, S::Error> {
    match stamp {
        Some(x) => s.serialize_some(&x.size),
        None => s.serialize_none(),
    }
}
