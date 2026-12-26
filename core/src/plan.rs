//! Decides what will be written. Nothing here touches a file.

use serde::Serialize;
use std::collections::{BTreeMap, HashMap, HashSet};
use std::path::{Path, PathBuf};

use crate::facts::{Facts, Unknown};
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
    Has { offset: String },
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

/// What happens to one file.
#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct FilePlan {
    pub path: PathBuf,
    pub zone: ZoneChange,
    pub point: PointChange,
    /// The changes go to this file next to a raw file.
    pub sidecar: Option<PathBuf>,
    pub new_sidecar: bool,
    #[serde(skip)]
    pub facts: Facts,
}

impl FilePlan {
    pub fn adds_zone(&self) -> bool {
        matches!(self.zone, ZoneChange::Add { .. })
    }
    pub fn moves(&self) -> bool {
        matches!(self.point, PointChange::Set { .. } | PointChange::Remove { .. })
    }
    pub fn writes(&self) -> bool {
        self.adds_zone() || self.moves()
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
            let stamp = format!("{}{offset}", time.replacen('-', ":", 2).replacen('T', " ", 1));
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
    /// The zone at the place.
    pub zone: String,
    pub files: usize,
}

#[derive(Clone, Debug, Default, Serialize)]
pub struct Plan {
    pub files: Vec<FilePlan>,
    pub hint: Option<Hint>,
}

/// `positions`: new places, `None` removes the position. Files that are not in it keep theirs.
pub fn make(facts: &[Facts], positions: &HashMap<PathBuf, Option<Point>>, add_zones: bool, rules: &Rules) -> Plan {
    let mut folders: HashMap<PathBuf, FolderZone> = HashMap::new();
    let mut shared: HashMap<PathBuf, usize> = HashMap::new();
    for f in facts.iter().filter(|f| f.kind == Some(Kind::Raw)) {
        *shared.entry(sidecar(&f.path)).or_default() += 1;
    }
    let mut elsewhere: HashMap<&'static str, usize> = HashMap::new();
    let mut files = Vec::with_capacity(facts.len());
    for f in facts {
        let dir = f.path.parent().unwrap_or(Path::new(""));
        let folder = folders.entry(dir.to_path_buf()).or_insert_with(|| zone::of_folder(dir, rules.zones, rules.default_zone));
        let tz = zone::find(&folder.id);
        let side = (f.kind == Some(Kind::Raw)).then(|| sidecar(&f.path));
        // Two raw files with one sidecar between them: writing for one would also change the other.
        let read_only = f.kind == Some(Kind::VideoReadOnly) || side.as_ref().is_some_and(|s| shared[s] > 1);

        let mut zone_change = if f.error.is_some() {
            ZoneChange::Unreadable
        } else if let Some(offset) = &f.offset {
            ZoneChange::Has { offset: offset.clone() }
        } else if read_only {
            ZoneChange::ReadOnly
        } else {
            match tz.as_ref().ok_or(Unknown::NoDate).and_then(|tz| f.time_in(tz, rules.twice, rules.video)) {
                Ok((time, offset)) => match zone::text(offset) {
                    Some(offset) => ZoneChange::Add { offset, time: time.strftime("%Y-%m-%dT%H:%M:%S").to_string() },
                    None => ZoneChange::Never,
                },
                Err(Unknown::NoDate) => ZoneChange::NoDate,
                Err(Unknown::Twice) => ZoneChange::Twice,
                Err(Unknown::Never) => ZoneChange::Never,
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

        // Compare the clock at the place with the clock of the folder, at the moment of the photo.
        let here = match &point {
            PointChange::Set { to, .. } => Some(*to),
            PointChange::Remove { .. } => None,
            _ => f.point,
        };
        if let (Some(place), Some(tz)) = (here.and_then(zone::at), &tz) {
            let there = zone::find(place);
            let own = f.offset.is_some();
            if let (Some(there), Some(at)) = (there, f.moment(tz, TwiceHour::Summer, rules.video)) {
                // A zone stored in the file proves the clock of the place even when the folder says otherwise.
                let differs = zone::offset_of_instant(&there, at) != zone::offset_of_instant(tz, at);
                if differs && (own || matches!(zone_change, ZoneChange::Add { .. })) {
                    *elsewhere.entry(place).or_default() += 1;
                }
            }
        }

        if !add_zones && matches!(zone_change, ZoneChange::Add { .. }) {
            zone_change = ZoneChange::Off;
        }
        files.push(FilePlan {
            path: f.path.clone(),
            zone: zone_change,
            point,
            new_sidecar: side.is_some() && f.sidecar.is_none(),
            sidecar: side,
            facts: f.clone(),
        });
    }
    let adds = files.iter().any(FilePlan::adds_zone);
    let hint = elsewhere.into_iter().max_by_key(|(z, n)| (*n, std::cmp::Reverse(*z))).filter(|_| adds);
    Plan { files, hint: hint.map(|(zone, files)| Hint { zone: zone.into(), files }) }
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
        make(facts, &positions, true, &rules)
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
            ZoneChange::Has { offset: "+01:00".into() },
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
        assert_eq!(plan(&[facts("a.jpg", t), phone.clone()], &[]).hint, Some(Hint { zone: "Asia/Kolkata".into(), files: 1 }));
        // Nothing to add, nothing to warn about.
        assert_eq!(plan(&[phone], &[]).hint, None);
        // Berlin is another zone with the same clock.
        assert_eq!(plan(&[facts("a.jpg", t)], &[("a.jpg", Point::new(52.5, 13.4))]).hint, None);
        assert_eq!(plan(&[facts("a.jpg", t)], &[("a.jpg", Some(DELHI))]).hint.unwrap().files, 1);
    }

    #[test]
    fn zones_can_be_left_out() {
        let zones = BTreeMap::new();
        let rules = Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc };
        let p = make(&[facts("a.jpg", "2026-07-15T12:00:00")], &HashMap::new(), false, &rules);
        assert_eq!((p.files[0].zone.clone(), p.files[0].writes()), (ZoneChange::Off, false));
    }
}
