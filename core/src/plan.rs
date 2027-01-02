//! Decides what will be written. Nothing here touches a file.

use serde::Serialize;
use std::collections::{BTreeMap, HashMap, HashSet};
use std::path::{Path, PathBuf};

use crate::facts::{Facts, Fix, Stored, Unknown};
use crate::folder::{sidecar, Kind};
use crate::zone::{self, FolderZone, TwiceHour, VideoTime};
use crate::Point;

#[derive(Clone, Debug)]
pub struct Rules<'a> {
    pub zones: &'a BTreeMap<String, String>,
    pub default_zone: &'a str,
    pub twice: TwiceHour,
    pub video: VideoTime,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(tag = "state", rename_all = "camelCase")]
pub enum ZoneChange {
    /// Gets `offset`; `time` is the local time that belongs to it.
    Add { offset: String, time: String },
    /// `expected` is what the place of the photo, or the zone set on this very folder, had then, if it is something else.
    /// A zone that a folder only takes over from a parent or from the settings never questions a zone in the file.
    Has { offset: String, expected: Option<String> },
    /// Not added: photos of this folder with a position say that `zone` applies here,
    /// and nobody set a zone on the folder itself.
    Check { zone: String },
    /// The time or the zone in the file is wrong. `was` and `from` are the old ones.
    Fix { offset: String, time: String, was: String, from: Option<String> },
    NoDate,
    Twice,
    Never,
    ReadOnly,
    Unreadable,
    /// Adding zones is switched off.
    Off,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(tag = "state", rename_all = "camelCase")]
pub enum PointChange {
    Keep,
    Set { to: Point, from: Option<Point> },
    Remove { from: Point },
    ReadOnly,
    /// The position is inside the raw file, which is never written.
    InsideRaw,
    Unreadable,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(tag = "state", rename_all = "camelCase")]
pub enum KeywordChange {
    Keep,
    /// The keywords of the photo become `to`.
    Set { to: Vec<String>, from: Vec<String> },
    ReadOnly,
    Unreadable,
}

/// Stars from 0 to 5, the flag: 1 picked, -1 rejected, 0 none, and the text of the color label.
#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize, serde::Deserialize)]
pub struct Mark {
    pub rating: u8,
    pub flag: i8,
    #[serde(default)]
    pub label: String,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(tag = "state", rename_all = "camelCase")]
pub enum MarkChange {
    Keep,
    Set { to: Mark, from: Mark },
    ReadOnly,
    Unreadable,
}

/// The title, the description (caption) and the copyright of a photo, as Lightroom Classic has them.
#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize, serde::Deserialize)]
pub struct Texts {
    #[serde(default)]
    pub title: String,
    #[serde(default)]
    pub description: String,
    #[serde(default)]
    pub rights: String,
}

impl Texts {
    /// Without spaces around, and on one line: ExifTool gets its arguments line by line.
    fn clean(&self) -> Texts {
        let one = |s: &str| s.split(['\r', '\n']).map(str::trim).filter(|l| !l.is_empty()).collect::<Vec<_>>().join(" ");
        Texts { title: one(&self.title), description: one(&self.description), rights: one(&self.rights) }
    }
}

#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(tag = "state", rename_all = "camelCase")]
pub enum TextChange {
    Keep,
    Set { to: Texts, from: Texts },
    ReadOnly,
    Unreadable,
}

/// The copies of one text: XMP, then IPTC with its longest value in bytes, and EXIF.
struct TextPlace {
    xmp: &'static str,
    iptc: &'static str,
    iptc_max: usize,
    exif: Option<&'static str>,
}

const TEXT_PLACES: [TextPlace; 3] = [
    TextPlace { xmp: "XMP-dc:Title", iptc: "IPTC:ObjectName", iptc_max: 64, exif: None },
    TextPlace { xmp: "XMP-dc:Description", iptc: "IPTC:Caption-Abstract", iptc_max: 2000, exif: Some("IFD0:ImageDescription") },
    TextPlace { xmp: "XMP-dc:Rights", iptc: "IPTC:CopyrightNotice", iptc_max: 128, exif: Some("IFD0:Copyright") },
];

/// What happens to one file.
#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct FilePlan {
    pub path: PathBuf,
    pub zone: ZoneChange,
    pub point: PointChange,
    pub keywords: KeywordChange,
    pub mark: MarkChange,
    pub texts: TextChange,
    /// The changes go to this file next to a raw file.
    pub sidecar: Option<PathBuf>,
    pub new_sidecar: bool,
    #[serde(skip)]
    pub facts: Facts,
    /// The other dates in the file with their corrected time and offset.
    #[serde(skip)]
    pub dates: Vec<(Stored, (String, String))>,
}

/// What the user asked for.
#[derive(Clone, Debug, Default)]
pub struct Wishes {
    /// New places, `None` removes the position. Files that are not in it keep theirs.
    pub positions: HashMap<PathBuf, Option<Point>>,
    pub add_zones: bool,
    /// When given, zones are added only to these files; the others stay as they are.
    pub zones_for: Option<HashSet<PathBuf>>,
    pub fixes: HashMap<PathBuf, Fix>,
    /// All keywords that a photo is to have, as paths.
    pub keywords: HashMap<PathBuf, Vec<String>>,
    /// Stars and flags that photos are to have.
    pub marks: HashMap<PathBuf, Mark>,
    /// Titles, descriptions and copyrights that photos are to have.
    pub texts: HashMap<PathBuf, Texts>,
}

fn iso(t: jiff::civil::DateTime) -> String {
    t.strftime("%Y-%m-%dT%H:%M:%S").to_string()
}

impl FilePlan {
    pub fn adds_zone(&self) -> bool {
        matches!(self.zone, ZoneChange::Add { .. })
    }
    pub fn fixes(&self) -> bool {
        matches!(self.zone, ZoneChange::Fix { .. })
    }
    pub fn moves(&self) -> bool {
        matches!(self.point, PointChange::Set { .. } | PointChange::Remove { .. })
    }
    pub fn tags(&self) -> bool {
        matches!(self.keywords, KeywordChange::Set { .. })
    }
    pub fn marks(&self) -> bool {
        matches!(self.mark, MarkChange::Set { .. })
    }
    pub fn titles(&self) -> bool {
        matches!(self.texts, TextChange::Set { .. })
    }
    pub fn writes(&self) -> bool {
        self.adds_zone() || self.fixes() || self.moves() || self.tags() || self.marks() || self.titles()
    }
    /// The tags with the title, the description and the copyright that are written, with their new values.
    /// Copies in IPTC and EXIF are kept in step where the file has them; IPTC loses a text that it cannot hold.
    pub fn text_args(&self) -> Vec<(&'static str, String)> {
        let TextChange::Set { to, from } = &self.texts else { return vec![] };
        let inside = self.sidecar.is_none() && self.facts.kind != Some(Kind::Video);
        let t = self.facts.text_tags;
        let has = [(t.iptc_title, false), (t.iptc_description, t.exif_description), (t.iptc_rights, t.exif_rights)];
        let mut out = vec![];
        for (((place, new), old), (iptc, exif)) in TEXT_PLACES.iter().zip([&to.title, &to.description, &to.rights]).zip([&from.title, &from.description, &from.rights]).zip(has) {
            if new == old {
                continue;
            }
            out.push((place.xmp, new.clone()));
            if inside && iptc {
                let fits = new.len() <= place.iptc_max && (self.facts.iptc_utf8 || new.is_ascii());
                out.push((place.iptc, if fits { new.clone() } else { String::new() }));
            }
            if let (true, true, Some(tag)) = (inside, exif, place.exif) {
                out.push((tag, new.clone()));
            }
        }
        out
    }
    /// The IPTC block changes because of the texts.
    pub fn iptc_texts(&self) -> bool {
        self.text_args().iter().any(|(k, _)| k.starts_with("IPTC:"))
    }
    /// The IPTC keywords are written too: the file has them, and they can hold the new ones.
    pub fn iptc_keywords(&self) -> bool {
        self.tags() && self.sidecar.is_none() && self.facts.iptc_keywords
    }
    /// The file that is replaced or created.
    pub fn target(&self) -> &Path {
        self.sidecar.as_deref().unwrap_or(&self.path)
    }

    /// ExifTool arguments for the changes, without file names.
    pub fn args(&self) -> Vec<String> {
        let mut a: Vec<String> = vec![];
        let video = self.facts.kind == Some(Kind::Video);
        let side = self.sidecar.is_some();
        if let ZoneChange::Add { offset, time } = &self.zone {
            let stamp = format!("{}{}{offset}", time.replacen('-', ":", 2).replacen('T', " ", 1), if side { &self.facts.fraction } else { "" });
            if side {
                a.push(format!("-XMP-exif:DateTimeOriginal={stamp}"));
                a.push(format!("-XMP-photoshop:DateCreated={stamp}"));
            } else if video {
                a.push(format!("-Keys:CreationDate={stamp}"));
                a.push(format!("-XMP-exif:DateTimeOriginal={stamp}"));
            } else {
                a.extend(["OffsetTimeOriginal", "OffsetTime", "OffsetTimeDigitized"].map(|t| format!("-ExifIFD:{t}={offset}")));
            }
        }
        if let ZoneChange::Fix { offset, time, from, .. } = &self.zone {
            let exif = |t: &str| t.replacen('-', ":", 2).replacen('T', " ", 1);
            let stamp = format!("{}{}{offset}", exif(time), if side { &self.facts.fraction } else { "" });
            if side {
                a.push(format!("-XMP-exif:DateTimeOriginal={stamp}"));
                a.push(format!("-XMP-photoshop:DateCreated={stamp}"));
            } else if video {
                a.push(format!("-Keys:CreationDate={stamp}"));
                a.push(format!("-XMP-exif:DateTimeOriginal={stamp}"));
            } else {
                a.push(format!("-ExifIFD:DateTimeOriginal={}", exif(time)));
                // OffsetTime belongs to the time of the last edit. One that is there stays, as that time does.
                let tags = if from.is_none() { &["OffsetTimeOriginal", "OffsetTimeDigitized", "OffsetTime"][..] } else { &["OffsetTimeOriginal", "OffsetTimeDigitized"] };
                a.extend(tags.iter().map(|t| format!("-ExifIFD:{t}={offset}")));
            }
            for (d, (t, o)) in self.dates.iter().filter(|(d, _)| d.tag != "ExifIFD:DateTimeOriginal") {
                let t = exif(t);
                match d.tag {
                    "XMP-exif:DateTimeOriginal" | "XMP-photoshop:DateCreated" if side || video => {}
                    "ExifIFD:CreateDate" => a.push(format!("-{}={t}", d.tag)),
                    "IPTC:DateCreated" => a.extend([format!("-IPTC:DateCreated={}", &t[..10]), format!("-IPTC:TimeCreated={}{o}", &t[11..])]),
                    "IPTC:DigitalCreationDate" => a.extend([format!("-IPTC:DigitalCreationDate={}", &t[..10]), format!("-IPTC:DigitalCreationTime={}{o}", &t[11..])]),
                    tag => a.push(format!("-{tag}={t}{}{o}", d.fraction)),
                }
            }
        }
        if let KeywordChange::Set { to, .. } = &self.keywords {
            let flat = crate::keywords::flat(to);
            let one = |tag: &str, list: &[String]| if list.is_empty() { vec![format!("-{tag}=")] } else { list.iter().map(|k| format!("-{tag}={k}")).collect() };
            a.extend(one("XMP-dc:Subject", &flat));
            a.extend(one("XMP-lr:HierarchicalSubject", to));
            if self.iptc_keywords() {
                // Without a mark that the block is UTF-8, other letters would be lost; the keywords in XMP then speak alone.
                let fits = self.facts.iptc_utf8 || flat.iter().all(|k| k.is_ascii());
                a.extend(one("IPTC:Keywords", if fits { &flat } else { &[] }));
            }
        }
        if let MarkChange::Set { to, from } = &self.mark {
            // As Lightroom Classic writes them; no stars and no flag leave nothing behind.
            // Bridge rejects with -1 stars, which must go when the flag goes.
            if to.rating != from.rating || (from.flag == -1 && to.flag != -1) {
                a.push(format!("-XMP-xmp:Rating={}", to.rating.min(5)));
            }
            // The flag is written only when it changes, or to keep a Bridge rejection whose -1 stars go.
            if to.flag != from.flag || (to.flag == -1 && to.rating != from.rating) {
                match to.flag.signum() {
                    1 => a.extend(["-XMP-xmpDM:Pick=1".into(), "-XMP-xmpDM:Good=True".into()]),
                    -1 => a.extend(["-XMP-xmpDM:Pick=-1".into(), "-XMP-xmpDM:Good=False".into()]),
                    _ => a.extend(["-XMP-xmpDM:Pick=".into(), "-XMP-xmpDM:Good=".into()]),
                }
            }
            // Lightroom knows a label by its text in the label set it uses.
            if to.label != from.label {
                a.push(format!("-XMP-xmp:Label={}", to.label));
            }
        }
        a.extend(self.text_args().into_iter().map(|(k, v)| format!("-{k}={v}")));
        if self.facts.iptc_digest && (self.fixes() && self.dates.iter().any(|(d, _)| d.tag.starts_with("IPTC")) || self.iptc_keywords() || self.iptc_texts()) {
            // Programs would otherwise think that someone else edited the IPTC block and prefer it to the rest.
            a.push("-Photoshop:IPTCDigest=new".into());
        }
        // Altitude and accuracy describe the old place.
        let xmp_rest = ["GPSAltitude", "GPSAltitudeRef", "GPSHPositioningError"];
        match &self.point {
            PointChange::Set { to, from } => {
                let (lat, lon) = (format!("{}", to.lat), format!("{}", to.lon));
                let xmp = side || video || self.facts.xmp_point;
                if !side && !video {
                    a.push(format!("-GPS:GPSLatitude={}", to.lat.abs()));
                    a.push(format!("-GPS:GPSLatitudeRef={}", if to.lat < 0.0 { 'S' } else { 'N' }));
                    a.push(format!("-GPS:GPSLongitude={}", to.lon.abs()));
                    a.push(format!("-GPS:GPSLongitudeRef={}", if to.lon < 0.0 { 'W' } else { 'E' }));
                }
                if xmp {
                    a.push(format!("-XMP-exif:GPSLatitude={lat}"));
                    a.push(format!("-XMP-exif:GPSLongitude={lon}"));
                }
                if video {
                    a.push(format!("-Keys:GPSCoordinates={lat}, {lon}"));
                    a.push(format!("-UserData:GPSCoordinates={lat}, {lon}"));
                    a.push("-ItemList:GPSCoordinates=".into());
                }
                if from.is_some() && !self.new_sidecar {
                    if !side && !video {
                        a.extend(xmp_rest.map(|t| format!("-GPS:{t}=")));
                    }
                    if xmp {
                        a.extend(xmp_rest.map(|t| format!("-XMP-exif:{t}=")));
                    }
                }
            }
            PointChange::Remove { .. } => {
                if !side && !video {
                    a.push("-GPS:all=".into());
                }
                a.push("-XMP-exif:GPS*=".into());
                if video {
                    a.extend(["Keys", "UserData", "ItemList"].map(|g| format!("-{g}:GPSCoordinates=")));
                }
            }
            _ => {}
        }
        a
    }
}

/// Photos that were taken where the clock shows something else than the zone of their folder.
#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct Hint {
    /// The folder of the photos, where the zone belongs.
    pub folder: PathBuf,
    /// The zone at the place.
    pub zone: String,
    pub files: usize,
}

#[derive(Clone, Debug, Default, Serialize)]
pub struct Plan {
    pub files: Vec<FilePlan>,
    /// At most one for each folder, in the order of the folders.
    pub hints: Vec<Hint>,
}

pub fn make(facts: &[Facts], wishes: &Wishes, rules: &Rules) -> Plan {
    let Wishes { positions, add_zones, zones_for, fixes, keywords, marks, texts } = wishes;
    let mut folders: HashMap<PathBuf, FolderZone> = HashMap::new();
    let mut shared: HashMap<PathBuf, usize> = HashMap::new();
    for f in facts.iter().filter(|f| f.kind == Some(Kind::Raw)) {
        *shared.entry(sidecar(&f.path)).or_default() += 1;
    }
    let mut elsewhere: HashMap<PathBuf, HashMap<&'static str, usize>> = HashMap::new();
    let mut files = Vec::with_capacity(facts.len());
    for f in facts {
        let dir = f.path.parent().unwrap_or(Path::new(""));
        let folder = folders.entry(dir.to_path_buf()).or_insert_with(|| zone::of_folder(dir, rules.zones, rules.default_zone));
        let tz = zone::find(&folder.id);
        let side = (f.kind == Some(Kind::Raw)).then(|| sidecar(&f.path));
        // Two raw files with one sidecar between them: writing for one would also change the other.
        let read_only = f.kind == Some(Kind::VideoReadOnly) || side.as_ref().is_some_and(|s| shared[s] > 1);

        let unknown = |u| match u {
            Unknown::NoDate => ZoneChange::NoDate,
            Unknown::Twice => ZoneChange::Twice,
            Unknown::Never => ZoneChange::Never,
        };
        let has = |offset: &String| {
            // The place of the photo speaks louder than the folder. A zone that the folder only takes over
            // may belong to other photos, as when a journey has a subfolder for each country.
            let set = tz.as_ref().filter(|_| folder.source == zone::Source::Own);
            let there = f.point.and_then(zone::at).and_then(zone::find);
            let expected = there.as_ref().or(set).and_then(|z| f.time_in(z, rules.twice, rules.video).ok().map(|(t, _)| zone::offset_of_local(z, t, TwiceHour::Summer)));
            let expected = expected.and_then(|o| if let zone::Local::Offset(o) = o { zone::text(o) } else { None });
            ZoneChange::Has { offset: offset.clone(), expected: expected.filter(|e| e != offset && f.kind != Some(Kind::Video)) }
        };
        let mut dates = vec![];
        let mut zone_change = if f.error.is_some() {
            ZoneChange::Unreadable
        } else if let (Some(fix), false) = (fixes.get(&f.path), read_only) {
            let place = positions.get(&f.path).copied().unwrap_or(f.point).and_then(zone::at);
            let target = fix.zone.as_deref().or(place).and_then(zone::find).or_else(|| tz.clone());
            match target.ok_or(Unknown::NoDate).and_then(|tz| Ok((f.fixed_time(fix, &tz, rules.twice, rules.video)?, tz))) {
                Ok(((time, offset), tz)) => match (zone::text(offset), f.taken.clone()) {
                    (Some(offset), Some(was)) if iso(time) != was || f.offset.as_ref() != Some(&offset) => {
                        dates = f.dates.iter().filter_map(|d| {
                            let (t, o) = f.fixed(d.time, fix, &tz, TwiceHour::Summer).ok()?;
                            Some((d.clone(), (iso(t), zone::text(o)?)))
                        }).collect();
                        ZoneChange::Fix { offset, time: iso(time), was, from: f.offset.clone() }
                    }
                    (Some(offset), _) => ZoneChange::Has { offset, expected: None },
                    _ => ZoneChange::Never,
                },
                Err(u) => unknown(u),
            }
        } else if let Some(offset) = &f.offset {
            has(offset)
        } else if read_only {
            ZoneChange::ReadOnly
        } else {
            match tz.as_ref().ok_or(Unknown::NoDate).and_then(|tz| f.time_in(tz, rules.twice, rules.video)) {
                Ok((time, offset)) => match zone::text(offset) {
                    Some(offset) => ZoneChange::Add { offset, time: iso(time) },
                    None => ZoneChange::Never,
                },
                Err(u) => unknown(u),
            }
        };

        let point = match positions.get(&f.path) {
            None => PointChange::Keep,
            Some(_) if f.error.is_some() => PointChange::Unreadable,
            Some(_) if read_only => PointChange::ReadOnly,
            Some(Some(to)) if f.point.is_some_and(|p| p.same(to)) => PointChange::Keep,
            Some(Some(to)) => PointChange::Set { to: *to, from: f.point },
            Some(None) => match f.point {
                None => PointChange::Keep,
                Some(_) if f.point_in_raw => PointChange::InsideRaw,
                Some(from) => PointChange::Remove { from },
            },
        };

        let keywords = match keywords.get(&f.path) {
            None => KeywordChange::Keep,
            Some(_) if f.error.is_some() => KeywordChange::Unreadable,
            Some(_) if read_only => KeywordChange::ReadOnly,
            Some(to) => {
                let to: Vec<String> = to.iter().filter_map(|k| crate::keywords::normalize(k)).fold(vec![], |mut v, k| {
                    if !v.iter().any(|x: &String| x.to_lowercase() == k.to_lowercase()) {
                        v.push(k);
                    }
                    v
                });
                let sorted = |v: &[String]| {
                    let mut v = v.to_vec();
                    v.sort();
                    v
                };
                // The order does not matter, letter case does.
                if sorted(&to) == sorted(&f.keywords) {
                    KeywordChange::Keep
                } else {
                    KeywordChange::Set { to, from: f.keywords.clone() }
                }
            }
        };

        let mark = match marks.get(&f.path) {
            None => MarkChange::Keep,
            Some(_) if f.error.is_some() => MarkChange::Unreadable,
            Some(_) if read_only => MarkChange::ReadOnly,
            Some(to) => {
                let to = Mark { rating: to.rating.min(5), flag: to.flag.signum(), label: to.label.trim().to_string() };
                let from = Mark { rating: f.rating, flag: f.flag, label: f.label.clone() };
                if to == from { MarkChange::Keep } else { MarkChange::Set { to, from } }
            }
        };

        let texts = match texts.get(&f.path) {
            None => TextChange::Keep,
            Some(_) if f.error.is_some() => TextChange::Unreadable,
            Some(_) if read_only => TextChange::ReadOnly,
            Some(to) => {
                let to = to.clean();
                let from = Texts { title: f.title.clone(), description: f.description.clone(), rights: f.rights.clone() };
                if to == from { TextChange::Keep } else { TextChange::Set { to, from } }
            }
        };

        // Compare the clock at the place with the clock of the folder, at the moment of the photo.
        let here = match &point {
            PointChange::Set { to, .. } => Some(*to),
            PointChange::Remove { .. } => None,
            _ => f.point,
        };
        if let (Some(place), Some(tz)) = (here.and_then(zone::at).filter(|_| !matches!(zone_change, ZoneChange::Fix { .. })), &tz) {
            let there = zone::find(place);
            let own = f.offset.is_some();
            if let (Some(there), Some(at)) = (there, f.moment(tz, TwiceHour::Summer, rules.video)) {
                // A zone stored in the file proves the clock of the place even when the folder says otherwise.
                let differs = zone::offset_of_instant(&there, at) != zone::offset_of_instant(tz, at);
                if differs && (own || matches!(zone_change, ZoneChange::Add { .. })) {
                    *elsewhere.entry(dir.to_path_buf()).or_default().entry(place).or_default() += 1;
                }
            }
        }

        let asked = *add_zones && zones_for.as_ref().is_none_or(|only| only.contains(&f.path));
        if !asked && matches!(zone_change, ZoneChange::Add { .. }) {
            zone_change = ZoneChange::Off;
        }
        files.push(FilePlan {
            path: f.path.clone(),
            zone: zone_change,
            point,
            keywords,
            mark,
            texts,
            dates,
            new_sidecar: side.is_some() && f.sidecar.is_none(),
            sidecar: side,
            facts: f.clone(),
        });
    }
    // The zone most photos with a position point to, for each folder.
    let mut hints: Vec<Hint> = elsewhere
        .into_iter()
        .filter_map(|(folder, places)| {
            let (zone, files) = places.into_iter().max_by_key(|(z, n)| (*n, std::cmp::Reverse(*z)))?;
            Some(Hint { folder, zone: zone.into(), files })
        })
        .collect();
    hints.sort_by(|a, b| a.folder.cmp(&b.folder));
    // Where nobody chose the zone of the folder, photos that prove another clock stop it from being added.
    for f in &mut files {
        let dir = f.path.parent().unwrap_or(Path::new(""));
        if !matches!(f.zone, ZoneChange::Add { .. }) || folders[dir].source == zone::Source::Own {
            continue;
        }
        if let Some(h) = hints.iter().find(|h| h.folder == dir) {
            f.zone = ZoneChange::Check { zone: h.zone.clone() };
        }
    }
    // A hint is only worth showing where it can still change something.
    hints.retain(|h| files.iter().any(|f| f.path.parent() == Some(&h.folder) && matches!(f.zone, ZoneChange::Add { .. } | ZoneChange::Check { .. })));
    Plan { files, hints }
}

/// Limits a plan to some of the files.
pub fn only(plan: &mut Plan, paths: &HashSet<PathBuf>) {
    plan.files.retain(|f| paths.contains(&f.path));
}

#[cfg(test)]
mod tests {
    use super::*;

    const PRAGUE: Point = Point { lat: 50.0875, lon: 14.4214 };
    const DELHI: Point = Point { lat: 28.61, lon: 77.2 };

    fn facts(name: &str, taken: &str) -> Facts {
        let path = PathBuf::from("/p").join(name);
        Facts { kind: crate::folder::kind(&path), path, taken: (!taken.is_empty()).then(|| taken.into()), ..Default::default() }
    }

    fn plan(facts: &[Facts], positions: &[(&str, Option<Point>)]) -> Plan {
        let zones = BTreeMap::new();
        let rules = Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc };
        let positions = positions.iter().map(|(n, p)| (PathBuf::from("/p").join(n), *p)).collect();
        make(facts, &Wishes { positions, add_zones: true, ..Default::default() }, &rules)
    }

    #[test]
    fn zones() {
        let noon = "2026-07-15T12:00:00";
        let p = plan(
            &[
                facts("a.jpg", noon),
                Facts { offset: Some("+01:00".into()), ..facts("b.jpg", noon) },
                facts("c.jpg", ""),
                facts("d.jpg", "2026-10-25T02:30:00"),
                facts("e.jpg", "2026-03-29T02:30:00"),
                facts("f.mts", noon),
                Facts { error: Some("bad".into()), ..facts("g.jpg", noon) },
                Facts { video_clock: true, ..facts("h.mp4", noon) },
                facts("i.orf", noon),
            ],
            &[],
        );
        let add = |time: &str| ZoneChange::Add { offset: "+02:00".into(), time: time.into() };
        let want = [
            add(noon),
            ZoneChange::Has { offset: "+01:00".into(), expected: None },
            ZoneChange::NoDate,
            ZoneChange::Twice,
            ZoneChange::Never,
            ZoneChange::ReadOnly,
            ZoneChange::Unreadable,
            add("2026-07-15T14:00:00"),
            add(noon),
        ];
        assert_eq!(p.files.iter().map(|f| f.zone.clone()).collect::<Vec<_>>(), want);
        assert_eq!(p.files.iter().filter(|f| f.writes()).count(), 3);
        assert_eq!(p.files[0].args(), ["-ExifIFD:OffsetTimeOriginal=+02:00", "-ExifIFD:OffsetTime=+02:00", "-ExifIFD:OffsetTimeDigitized=+02:00"]);
        assert_eq!(p.files[7].args()[0], "-Keys:CreationDate=2026:07:15 14:00:00+02:00");
        assert_eq!(p.files[8].args()[0], "-XMP-exif:DateTimeOriginal=2026:07:15 12:00:00+02:00");
        assert_eq!(p.files[8].target(), Path::new("/p/i.xmp"));
        // Without an offset there is nothing to write.
        assert!(p.files.iter().filter(|f| !f.writes()).all(|f| f.args().is_empty()));
    }

    #[test]
    fn positions() {
        let t = "2026-07-15T12:00:00";
        let at = |name: &str, p| Facts { point: Some(p), ..facts(name, t) };
        let p = plan(
            &[facts("a.jpg", t), at("b.jpg", PRAGUE), at("c.jpg", PRAGUE), Facts { point_in_raw: true, ..at("d.orf", PRAGUE) }, facts("e.jpg", t), at("f.jpg", PRAGUE)],
            &[("a.jpg", Some(PRAGUE)), ("b.jpg", Some(PRAGUE)), ("c.jpg", None), ("d.orf", None), ("e.jpg", None), ("f.jpg", Some(DELHI))],
        );
        let want = [
            PointChange::Set { to: PRAGUE, from: None },
            PointChange::Keep,
            PointChange::Remove { from: PRAGUE },
            PointChange::InsideRaw,
            PointChange::Keep,
            PointChange::Set { to: DELHI, from: Some(PRAGUE) },
        ];
        assert_eq!(p.files.iter().map(|f| f.point.clone()).collect::<Vec<_>>(), want);
        assert!(p.files[0].args().iter().all(|a| !a.contains("Altitude")));
        assert!(p.files[5].args().contains(&"-GPS:GPSAltitude=".to_string()));
    }

    #[test]
    fn south_and_west() {
        let p = plan(&[facts("a.jpg", "")], &[("a.jpg", Point::new(-33.5, -70.25))]);
        assert_eq!(p.files[0].args(), ["-GPS:GPSLatitude=33.5", "-GPS:GPSLatitudeRef=S", "-GPS:GPSLongitude=70.25", "-GPS:GPSLongitudeRef=W"]);
    }

    #[test]
    fn two_raw_files_never_share_a_sidecar() {
        let t = "2026-07-15T12:00:00";
        let p = plan(&[facts("a.orf", t), facts("a.nef", t)], &[("a.orf", Some(PRAGUE))]);
        assert!(p.files.iter().all(|f| !f.writes()));
    }

    #[test]
    fn warns_when_the_place_has_another_clock() {
        let t = "2026-07-15T12:00:00";
        let phone = Facts { point: Some(DELHI), offset: Some("+05:30".into()), ..facts("phone.jpg", t) };
        let p = plan(&[facts("a.jpg", t), phone.clone()], &[]);
        assert_eq!(p.hints, [Hint { folder: "/p".into(), zone: "Asia/Kolkata".into(), files: 1 }]);
        // Nobody chose the zone of the folder, so the default one is not added against the evidence.
        assert_eq!(p.files[0].zone, ZoneChange::Check { zone: "Asia/Kolkata".into() });
        assert!(!p.files[0].writes());
        // Nothing to add, nothing to warn about.
        assert_eq!(plan(&[phone], &[]).hints, []);
        // Berlin is another zone with the same clock.
        assert_eq!(plan(&[facts("a.jpg", t)], &[("a.jpg", Point::new(52.5, 13.4))]).hints, []);
        assert_eq!(plan(&[facts("a.jpg", t)], &[("a.jpg", Some(DELHI))]).hints[0].files, 1);
    }

    #[test]
    fn zones_are_added_only_to_the_files_asked_for() {
        let zones = BTreeMap::new();
        let rules = Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc };
        let all = [facts("a.jpg", "2026-07-15T12:00:00"), facts("b.jpg", "2026-07-15T12:00:00")];
        let only = Wishes { add_zones: true, zones_for: Some([PathBuf::from("/p/a.jpg")].into()), ..Default::default() };
        let p = make(&all, &only, &rules);
        assert!(matches!(p.files[0].zone, ZoneChange::Add { .. }));
        assert_eq!(p.files[1].zone, ZoneChange::Off);
        assert!(!p.files[1].writes());
        // Nobody asked: nothing is added, and the photos still say that they have no zone.
        let none = make(&all, &Wishes { add_zones: true, zones_for: Some(HashSet::new()), ..Default::default() }, &rules);
        assert!(none.files.iter().all(|f| f.zone == ZoneChange::Off));
    }

    fn trip(zones: &[(&str, &str)], facts: &[Facts]) -> Plan {
        let zones: BTreeMap<String, String> = zones.iter().map(|(f, z)| (f.to_string(), z.to_string())).collect();
        let rules = Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc };
        make(facts, &Wishes { add_zones: true, ..Default::default() }, &rules)
    }
    fn at(path: &str, offset: Option<&str>, point: Option<Point>) -> Facts {
        let path = PathBuf::from(path);
        Facts { kind: crate::folder::kind(&path), path, taken: Some("2026-07-15T12:00:00".into()), offset: offset.map(Into::into), point, ..Default::default() }
    }

    #[test]
    fn subfolders_of_a_journey_keep_their_own_zones() {
        // Phone photos tell where each subfolder was taken, the camera photos have no zone.
        let photos = [
            at("/Trip/India/cam.jpg", None, None),
            at("/Trip/India/phone1.jpg", Some("+05:30"), Some(DELHI)),
            at("/Trip/India/phone2.jpg", Some("+05:30"), Some(DELHI)),
            at("/Trip/Prague/cam.jpg", None, None),
            at("/Trip/Prague/phone.jpg", Some("+02:00"), Some(PRAGUE)),
        ];
        let zones = |p: &Plan| p.files.iter().map(|f| f.zone.clone()).collect::<Vec<_>>();
        // Nothing chosen yet: India is not given the clock of Prague, and the hint names the subfolder.
        let p = trip(&[], &photos);
        assert_eq!(p.hints, [Hint { folder: "/Trip/India".into(), zone: "Asia/Kolkata".into(), files: 2 }]);
        assert_eq!(zones(&p)[0], ZoneChange::Check { zone: "Asia/Kolkata".into() });
        assert_eq!(zones(&p)[3], ZoneChange::Add { offset: "+02:00".into(), time: "2026-07-15T12:00:00".into() });
        // The hint is used for the subfolder: both get the right zone and nothing else is suggested.
        let p = trip(&[("/Trip/India", "Asia/Kolkata")], &photos);
        assert_eq!(p.hints, []);
        assert_eq!(zones(&p)[0], ZoneChange::Add { offset: "+05:30".into(), time: "2026-07-15T12:00:00".into() });
        assert_eq!(zones(&p)[3], ZoneChange::Add { offset: "+02:00".into(), time: "2026-07-15T12:00:00".into() });
        // A zone on the whole journey does not overrule what the photos of a subfolder say.
        let p = trip(&[("/Trip", "Asia/Kolkata")], &photos);
        assert_eq!(p.hints, [Hint { folder: "/Trip/Prague".into(), zone: "Europe/Prague".into(), files: 1 }]);
        assert_eq!(zones(&p)[3], ZoneChange::Check { zone: "Europe/Prague".into() });
    }

    #[test]
    fn a_zone_in_the_file_is_not_questioned_by_a_parent_folder() {
        // The India photos were corrected to +05:30 earlier; the journey has the zone of Prague.
        let photos = [at("/Trip/India/cam.jpg", Some("+05:30"), None), at("/Trip/Prague/cam.jpg", None, None)];
        let p = trip(&[("/Trip", "Europe/Prague")], &photos);
        assert_eq!(p.files[0].zone, ZoneChange::Has { offset: "+05:30".into(), expected: None });
        // Unless the zone was set on that very folder.
        let p = trip(&[("/Trip/India", "Europe/Prague")], &photos);
        assert_eq!(p.files[0].zone, ZoneChange::Has { offset: "+05:30".into(), expected: Some("+02:00".into()) });
    }

    #[test]
    fn zones_can_be_left_out() {
        let zones = BTreeMap::new();
        let rules = Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc };
        let p = make(&[facts("a.jpg", "2026-07-15T12:00:00")], &Wishes::default(), &rules);
        assert_eq!((p.files[0].zone.clone(), p.files[0].writes()), (ZoneChange::Off, false));
    }

    fn fixed(f: Facts, fix: Fix, zone: &str) -> FilePlan {
        let zones = BTreeMap::from([("/p".to_string(), zone.to_string())]);
        let rules = Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc };
        let wishes = Wishes { fixes: [(f.path.clone(), fix)].into(), ..Default::default() };
        make(&[f], &wishes, &rules).files.remove(0)
    }

    #[test]
    fn wrong_clocks() {
        let t = "2026-07-15T08:30:00";
        let home = || Fix { clock: Some("Europe/Prague".into()), ..Default::default() };
        let change = |p: FilePlan| match p.zone {
            ZoneChange::Fix { offset, time, .. } => format!("{time}{offset}"),
            other => format!("{other:?}"),
        };
        let own = |o: &str| Facts { offset: Some(o.into()), ..facts("a.jpg", t) };
        // The camera stayed at home.
        assert_eq!(change(fixed(own("+02:00"), home(), "Asia/Kolkata")), "2026-07-15T12:00:00+05:30");
        assert_eq!(change(fixed(facts("a.jpg", t), home(), "Asia/Kolkata")), "2026-07-15T12:00:00+05:30");
        // The clock was right and only the zone is wrong.
        assert_eq!(change(fixed(own("+02:00"), Fix::default(), "Asia/Kolkata")), "2026-07-15T08:30:00+05:30");
        // Seven minutes slow, over midnight.
        let late = Facts { taken: Some("2026-07-15T23:55:00".into()), ..facts("a.jpg", t) };
        assert_eq!(change(fixed(late, Fix { shift: 420, ..Default::default() }, "Asia/Kolkata")), "2026-07-16T00:02:00+05:30");
        // One folder with photos of several trips: the chosen zone goes first, then the position.
        assert_eq!(change(fixed(facts("a.jpg", t), Fix { zone: Some("Asia/Tokyo".into()), ..home() }, "Asia/Kolkata")), "2026-07-15T15:30:00+09:00");
        assert_eq!(change(fixed(Facts { point: Some(PRAGUE), ..facts("a.jpg", t) }, Fix::default(), "Asia/Kolkata")), "2026-07-15T08:30:00+02:00");
        // Nothing is wrong.
        let right = fixed(own("+05:30"), Fix::default(), "Asia/Kolkata");
        assert!(!right.writes() && right.args().is_empty());
        // The hour that a clock at home shows twice is not guessed.
        let night = Facts { taken: Some("2026-10-25T02:30:00".into()), ..facts("a.jpg", t) };
        assert_eq!(fixed(night, home(), "Asia/Kolkata").zone, ZoneChange::Twice);
        // A video runs in UTC wherever the camera is set to.
        let video = Facts { video_clock: true, ..facts("a.mp4", t) };
        assert_eq!(change(fixed(video, home(), "Asia/Kolkata")), "2026-07-15T14:00:00+05:30");
        // What cannot be written stays.
        assert_eq!(fixed(facts("a.mts", t), home(), "Asia/Kolkata").zone, ZoneChange::ReadOnly);
    }

    #[test]
    fn notices_a_zone_that_does_not_fit() {
        let t = "2026-07-15T12:00:00";
        let expected = |f: Facts, zones: BTreeMap<String, String>| {
            let rules = Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc };
            match make(&[f], &Wishes::default(), &rules).files.remove(0).zone {
                ZoneChange::Has { expected, .. } => expected,
                other => panic!("{other:?}"),
            }
        };
        let own = Facts { offset: Some("+02:00".into()), ..facts("a.jpg", t) };
        let india = BTreeMap::from([("/p".to_string(), "Asia/Kolkata".to_string())]);
        // The default zone is only a guess and proves nothing.
        assert_eq!(expected(Facts { offset: Some("+09:00".into()), ..own.clone() }, BTreeMap::new()), None);
        assert_eq!(expected(own.clone(), india.clone()), Some("+05:30".into()));
        // A zone that the folder takes over from its parent proves nothing either.
        let parent = BTreeMap::from([("/".to_string(), "Asia/Kolkata".to_string())]);
        assert_eq!(expected(own.clone(), parent), None);
        // The place of the photo decides before the folder.
        assert_eq!(expected(Facts { point: Some(PRAGUE), ..own.clone() }, india), None);
        assert_eq!(expected(Facts { point: Some(DELHI), ..own }, BTreeMap::new()), Some("+05:30".into()));
    }

    #[test]
    fn keywords() {
        let zones = BTreeMap::new();
        let rules = Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc };
        let k = |v: &[&str]| v.iter().map(|s| s.to_string()).collect::<Vec<_>>();
        let has = |name: &str, kw: &[&str]| Facts { keywords: k(kw), ..facts(name, "") };
        let all = [
            has("a.jpg", &["Praha", "Zvířata|Kos"]),
            has("b.jpg", &["Praha"]),
            Facts { iptc_keywords: true, iptc_digest: true, ..has("c.jpg", &["Praha"]) },
            Facts { iptc_keywords: true, iptc_utf8: true, ..has("d.jpg", &[]) },
            has("e.orf", &[]),
            has("f.mts", &[]),
            Facts { error: Some("bad".into()), ..has("g.jpg", &[]) },
        ];
        let wish = |name: &str, kw: &[&str]| (PathBuf::from("/p").join(name), k(kw));
        let keywords = [
            wish("a.jpg", &["Zvířata | Kos", "Praha", "praha"]),
            wish("b.jpg", &[]),
            wish("c.jpg", &["Místa|Žďár"]),
            wish("d.jpg", &["Místa|Žďár"]),
            wish("e.orf", &["Kos"]),
            wish("f.mts", &["Kos"]),
            wish("g.jpg", &["Kos"]),
        ];
        let p = make(&all, &Wishes { keywords: keywords.into_iter().collect(), ..Default::default() }, &rules);
        let get = |n: &str| p.files.iter().find(|f| f.path.ends_with(n)).unwrap();
        assert_eq!(get("a.jpg").keywords, KeywordChange::Keep, "the same keywords in another order");
        assert!(!get("a.jpg").writes());
        assert_eq!(get("b.jpg").args(), ["-XMP-dc:Subject=", "-XMP-lr:HierarchicalSubject="]);
        // Text in IPTC without the UTF-8 mark would lose letters, so it goes, and XMP keeps the keywords.
        assert_eq!(get("c.jpg").args(), ["-XMP-dc:Subject=Místa", "-XMP-dc:Subject=Žďár", "-XMP-lr:HierarchicalSubject=Místa|Žďár", "-IPTC:Keywords=", "-Photoshop:IPTCDigest=new"]);
        assert_eq!(get("d.jpg").args()[3..], ["-IPTC:Keywords=Místa", "-IPTC:Keywords=Žďár"]);
        let e = get("e.orf");
        assert!(e.tags() && !e.iptc_keywords() && e.new_sidecar);
        assert_eq!(e.args(), ["-XMP-dc:Subject=Kos", "-XMP-lr:HierarchicalSubject=Kos"]);
        assert_eq!(get("f.mts").keywords, KeywordChange::ReadOnly);
        assert_eq!(get("g.jpg").keywords, KeywordChange::Unreadable);
    }

    #[test]
    fn stars_and_flags() {
        let zones = BTreeMap::new();
        let rules = Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc };
        let one = |name: &str, rating: u8, flag: i8| Facts { rating, flag, ..facts(name, "2026-07-15T12:00:00") };
        let all = [one("a.jpg", 0, 0), one("b.jpg", 3, 1), one("c.orf", 0, 0), one("d.jpg", 2, -1), one("e.mts", 0, 0), Facts { error: Some("bad".into()), ..one("f.jpg", 0, 0) }];
        let m = |name: &str, rating: u8, flag: i8| (PathBuf::from("/p").join(name), Mark { rating, flag, label: String::new() });
        let marks = [m("a.jpg", 4, 1), m("b.jpg", 3, 1), m("c.orf", 9, -5), m("d.jpg", 2, 0), m("e.mts", 1, 0), m("f.jpg", 1, 0)];
        let p = make(&all, &Wishes { marks: marks.into_iter().collect(), ..Default::default() }, &rules);
        let get = |n: &str| p.files.iter().find(|f| f.path.ends_with(n)).unwrap();
        assert_eq!(get("a.jpg").args(), ["-XMP-xmp:Rating=4", "-XMP-xmpDM:Pick=1", "-XMP-xmpDM:Good=True"]);
        assert_eq!(get("b.jpg").mark, MarkChange::Keep, "nothing new");
        assert!(!get("b.jpg").writes());
        // Raw files get a sidecar; values stay in their range.
        let c = get("c.orf");
        assert!(c.marks() && c.new_sidecar);
        assert_eq!(c.args(), ["-XMP-xmp:Rating=5", "-XMP-xmpDM:Pick=-1", "-XMP-xmpDM:Good=False"]);
        // Taking the rejection back also clears -1 stars of Bridge.
        assert_eq!(get("d.jpg").args(), ["-XMP-xmp:Rating=2", "-XMP-xmpDM:Pick=", "-XMP-xmpDM:Good="]);
        assert_eq!(get("e.mts").mark, MarkChange::ReadOnly);
        assert_eq!(get("f.jpg").mark, MarkChange::Unreadable);
    }

    #[test]
    fn one_change_writes_only_itself() {
        let zones = BTreeMap::new();
        let rules = Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc };
        let args = |from: (u8, i8, &str), to: (u8, i8, &str)| {
            let f = Facts { rating: from.0, flag: from.1, label: from.2.into(), ..facts("a.jpg", "2026-07-15T12:00:00") };
            let m = Mark { rating: to.0, flag: to.1, label: to.2.into() };
            let p = make(&[f], &Wishes { marks: [(PathBuf::from("/p/a.jpg"), m)].into_iter().collect(), ..Default::default() }, &rules);
            p.files[0].args()
        };
        assert_eq!(args((3, 0, "Red"), (4, 0, "Red")), ["-XMP-xmp:Rating=4"]);
        assert_eq!(args((3, 1, ""), (1, 1, "")), ["-XMP-xmp:Rating=1"], "stars keep a pick as it is");
        assert_eq!(args((3, 1, ""), (3, 1, "Blue")), ["-XMP-xmp:Label=Blue"]);
        assert_eq!(args((0, -1, ""), (0, -1, "Blue")), ["-XMP-xmp:Label=Blue"], "a label keeps a rejection as it is");
        assert_eq!(args((0, 0, ""), (0, 1, "")), ["-XMP-xmpDM:Pick=1", "-XMP-xmpDM:Good=True"]);
        assert_eq!(args((2, 1, "Red"), (2, 0, "Red")), ["-XMP-xmpDM:Pick=", "-XMP-xmpDM:Good="]);
        // Stars on a photo rejected in Bridge with -1 stars: the rejection stays, now as the flag.
        assert_eq!(args((0, -1, ""), (4, -1, "")), ["-XMP-xmp:Rating=4", "-XMP-xmpDM:Pick=-1", "-XMP-xmpDM:Good=False"]);
        assert!(args((2, -1, "Red"), (2, -1, "Red")).is_empty());
    }

    #[test]
    fn color_labels() {
        let zones = BTreeMap::new();
        let rules = Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc };
        let one = |name: &str, rating: u8, label: &str| Facts { rating, label: label.into(), ..facts(name, "2026-07-15T12:00:00") };
        let all = [one("a.jpg", 0, ""), one("b.jpg", 3, "Red"), one("c.orf", 2, "Červená"), one("d.jpg", 1, "Green")];
        let m = |name: &str, rating: u8, label: &str| (PathBuf::from("/p").join(name), Mark { rating, flag: 0, label: label.into() });
        let marks = [m("a.jpg", 0, "Red"), m("b.jpg", 3, " Red "), m("c.orf", 2, ""), m("d.jpg", 4, "Blue")];
        let p = make(&all, &Wishes { marks: marks.into_iter().collect(), ..Default::default() }, &rules);
        let get = |n: &str| p.files.iter().find(|f| f.path.ends_with(n)).unwrap();
        // Only the label, without touching stars and flags.
        assert_eq!(get("a.jpg").args(), ["-XMP-xmp:Label=Red"]);
        assert_eq!(get("b.jpg").mark, MarkChange::Keep, "the same text");
        assert_eq!(get("c.orf").args(), ["-XMP-xmp:Label="]);
        assert!(get("c.orf").new_sidecar);
        assert_eq!(get("d.jpg").args(), ["-XMP-xmp:Rating=4", "-XMP-xmp:Label=Blue"], "stars leave the flag alone");
    }

    #[test]
    fn titles_descriptions_and_copyrights() {
        use crate::facts::TextTags;
        let zones = BTreeMap::new();
        let rules = Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc };
        let tags = TextTags { iptc_title: true, iptc_description: true, iptc_rights: true, exif_description: true, exif_rights: true };
        let all = [
            Facts { title: "Old".into(), text_tags: tags, ..facts("a.jpg", "") },
            Facts { text_tags: tags, iptc_utf8: true, ..facts("b.jpg", "") },
            Facts { rights: "© Me".into(), ..facts("c.orf", "") },
            Facts { ..facts("d.mp4", "") },
            Facts { title: "Same".into(), ..facts("e.jpg", "") },
        ];
        let t = |name: &str, title: &str, description: &str, rights: &str| {
            (PathBuf::from("/p").join(name), Texts { title: title.into(), description: description.into(), rights: rights.into() })
        };
        let long = "x".repeat(65);
        let texts = [t("a.jpg", "Old", "Léto", "© Me"), t("b.jpg", &long, "Léto\r\n  u vody ", ""), t("c.orf", "Hory", "", "© Me"), t("d.mp4", "Film", "", ""), t("e.jpg", " Same ", "", "")];
        let p = make(&all, &Wishes { texts: texts.into_iter().collect(), ..Default::default() }, &rules);
        let get = |n: &str| p.files.iter().find(|f| f.path.ends_with(n)).unwrap();
        // Only what changed; IPTC without UTF-8 cannot hold other letters and loses its copy.
        assert_eq!(
            get("a.jpg").args(),
            ["-XMP-dc:Description=Léto", "-IPTC:Caption-Abstract=", "-IFD0:ImageDescription=Léto", "-XMP-dc:Rights=© Me", "-IPTC:CopyrightNotice=", "-IFD0:Copyright=© Me"]
        );
        // One line, and a title too long for IPTC.
        assert_eq!(get("b.jpg").args(), [format!("-XMP-dc:Title={long}"), "-IPTC:ObjectName=".into(), "-XMP-dc:Description=Léto u vody".into(), "-IPTC:Caption-Abstract=Léto u vody".into(), "-IFD0:ImageDescription=Léto u vody".into()]);
        assert_eq!(get("c.orf").args(), ["-XMP-dc:Title=Hory"], "a raw file gets XMP in a sidecar");
        assert!(get("c.orf").new_sidecar);
        assert_eq!(get("d.mp4").args(), ["-XMP-dc:Title=Film"]);
        assert_eq!(get("e.jpg").texts, TextChange::Keep, "spaces around are not a change");
    }
}
