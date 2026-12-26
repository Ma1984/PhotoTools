//! Time zones: which one a folder has, and which offset a zone had at a given moment.

use jiff::civil::DateTime;
use jiff::tz::{AmbiguousOffset, Offset, TimeZone};
use jiff::Timestamp;
use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;
use std::path::{Path, PathBuf};
use std::sync::OnceLock;

use crate::Point;

/// What to do with photos from the hour that occurs twice when summer time ends.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub enum TwiceHour {
    #[default]
    Skip,
    Summer,
    Winter,
}

/// What a video's recording time means.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub enum VideoTime {
    #[default]
    Utc,
    Local,
}

#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Local {
    Offset(Offset),
    /// The clock showed this time twice.
    Twice,
    /// The clock jumped over this time.
    Never,
}

pub fn find(id: &str) -> Option<TimeZone> {
    // Offsets such as "+02" and the like are not places; only names from the database are accepted.
    if id != "UTC" && !id.contains('/') {
        return None;
    }
    TimeZone::get(id).ok()
}

/// Names of places, for the picker.
pub fn all() -> &'static [String] {
    static ALL: OnceLock<Vec<String>> = OnceLock::new();
    ALL.get_or_init(|| {
        let mut v: Vec<String> = jiff::tz::db()
            .available()
            .map(|n| n.to_string())
            .filter(|n| n == "UTC" || (n.contains('/') && !["Etc/", "SystemV/", "US/", "posix/", "right/"].iter().any(|p| n.starts_with(p))))
            .collect();
        v.sort();
        v
    })
}

pub fn offset_of_local(zone: &TimeZone, time: DateTime, twice: TwiceHour) -> Local {
    match zone.to_ambiguous_timestamp(time).offset() {
        AmbiguousOffset::Unambiguous { offset } => Local::Offset(offset),
        AmbiguousOffset::Gap { .. } => Local::Never,
        AmbiguousOffset::Fold { before, after } => match twice {
            TwiceHour::Skip => Local::Twice,
            TwiceHour::Summer => Local::Offset(before),
            TwiceHour::Winter => Local::Offset(after),
        },
    }
}

pub fn offset_of_instant(zone: &TimeZone, at: Timestamp) -> Offset {
    zone.to_offset(at)
}

/// `+05:30`. Zones with seconds (before standard time) cannot be stored in photos.
pub fn text(offset: Offset) -> Option<String> {
    let s = offset.seconds();
    (s % 60 == 0).then(|| format!("{}{:02}:{:02}", if s < 0 { '-' } else { '+' }, s.abs() / 3600, s.abs() / 60 % 60))
}

/// Reads `+05:30`, `-0800` or `Z`.
pub fn parse(text: &str) -> Option<Offset> {
    let t = text.trim();
    if t.eq_ignore_ascii_case("z") {
        return Some(Offset::UTC);
    }
    let (sign, rest) = match t.split_at_checked(1)? {
        ("+", r) => (1, r),
        ("-", r) => (-1, r),
        _ => return None,
    };
    let digits: String = rest.chars().filter(|c| *c != ':').collect();
    if digits.len() != 4 || !digits.bytes().all(|b| b.is_ascii_digit()) {
        return None;
    }
    let (h, m): (i32, i32) = (digits[..2].parse().ok()?, digits[2..].parse().ok()?);
    (h <= 14 && m < 60).then(|| Offset::from_seconds(sign * (h * 3600 + m * 60)).ok()).flatten()
}

/// The zone at a place on Earth.
pub fn at(p: Point) -> Option<&'static str> {
    static FINDER: OnceLock<tzf_rs::DefaultFinder> = OnceLock::new();
    let name = FINDER.get_or_init(tzf_rs::DefaultFinder::new).get_tz_name(p.lon, p.lat);
    (!name.is_empty() && !name.starts_with("Etc/")).then_some(name)
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum Source {
    Own,
    Inherited,
    Default,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct FolderZone {
    pub id: String,
    pub source: Source,
    /// The folder that the zone is set on.
    pub folder: Option<PathBuf>,
}

/// Folder paths are compared without a closing separator and, where the system does so, without letter case.
pub fn folder_key(path: &Path) -> String {
    let s: PathBuf = path.components().collect();
    let s = s.to_string_lossy().into_owned();
    if cfg!(any(windows, target_os = "macos")) {
        s.to_lowercase()
    } else {
        s
    }
}

/// The zone of the nearest folder upwards that has one, else the default.
pub fn of_folder(folder: &Path, zones: &BTreeMap<String, String>, default: &str) -> FolderZone {
    let keys: BTreeMap<String, &String> = zones.iter().map(|(k, v)| (folder_key(Path::new(k)), v)).collect();
    for (i, dir) in folder.ancestors().enumerate() {
        if let Some(id) = keys.get(&folder_key(dir)) {
            return FolderZone {
                id: id.to_string(),
                source: if i == 0 { Source::Own } else { Source::Inherited },
                folder: Some(dir.to_path_buf()),
            };
        }
    }
    FolderZone { id: default.into(), source: Source::Default, folder: None }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn local(id: &str, t: &str, twice: TwiceHour) -> Option<String> {
        match offset_of_local(&find(id).unwrap(), t.parse().unwrap(), twice) {
            Local::Offset(o) => text(o),
            other => Some(format!("{other:?}")),
        }
    }

    #[test]
    fn offsets_follow_the_date() {
        for (id, t, want) in [
            ("Europe/Prague", "2026-07-15T12:00:00", "+02:00"),
            ("Europe/Prague", "2026-01-15T12:00:00", "+01:00"),
            ("Asia/Kolkata", "2026-07-15T12:00:00", "+05:30"),
            ("Asia/Kathmandu", "2026-07-15T12:00:00", "+05:45"),
            ("America/St_Johns", "2026-01-15T12:00:00", "-03:30"),
            // Prague had summer time in 1979 at other dates than today.
            ("Europe/Prague", "1979-04-15T12:00:00", "+02:00"),
            ("Europe/Prague", "1978-04-15T12:00:00", "+01:00"),
        ] {
            assert_eq!(local(id, t, TwiceHour::Skip).unwrap(), want, "{id} {t}");
        }
    }

    #[test]
    fn clock_changes() {
        let twice = "2026-10-25T02:30:00";
        assert_eq!(local("Europe/Prague", twice, TwiceHour::Skip).unwrap(), "Twice");
        assert_eq!(local("Europe/Prague", twice, TwiceHour::Summer).unwrap(), "+02:00");
        assert_eq!(local("Europe/Prague", twice, TwiceHour::Winter).unwrap(), "+01:00");
        assert_eq!(local("Europe/Prague", "2026-10-25T03:00:00", TwiceHour::Skip).unwrap(), "+01:00");
        assert_eq!(local("Europe/Prague", "2026-03-29T02:30:00", TwiceHour::Summer).unwrap(), "Never");
    }

    #[test]
    fn names_and_texts() {
        assert!(find("Europe/Prague").is_some());
        assert!(find("UTC").is_some());
        for bad in ["", "Prague", "+02:00", "Europe/Nowhere"] {
            assert!(find(bad).is_none(), "{bad}");
        }
        assert!(all().len() > 300 && all().iter().any(|z| z == "Asia/Kolkata"));
        assert!(all().iter().all(|z| find(z).is_some()));
        for t in ["+05:30", "-03:30", "+00:00", "-11:00"] {
            assert_eq!(text(parse(t).unwrap()).unwrap(), t);
        }
        assert_eq!(parse("Z"), Some(Offset::UTC));
        for bad in ["", "+", "+5", "05:30", "+99:00", "+05:75", "+0530x", "ě:30"] {
            assert_eq!(parse(bad), None, "{bad}");
        }
    }

    #[test]
    fn places() {
        let zone = |lat, lon| at(Point { lat, lon });
        assert_eq!(zone(50.0875, 14.4214), Some("Europe/Prague"));
        assert_eq!(zone(28.61, 77.2), Some("Asia/Kolkata"));
        assert_eq!(zone(-33.45, -70.66), Some("America/Santiago"));
        // The open sea has no useful answer.
        assert_eq!(zone(0.0, -30.0), None);
    }

    #[test]
    fn folders_inherit() {
        let root = if cfg!(windows) { "C:\\Photos" } else { "/Photos" };
        let p = |s: &str| s.split('/').fold(PathBuf::from(root), |a, b| if b.is_empty() { a } else { a.join(b) });
        let zones = BTreeMap::from([
            (p("India").display().to_string(), "Asia/Kolkata".to_string()),
            (p("India/Nepal").display().to_string() + std::path::MAIN_SEPARATOR_STR, "Asia/Kathmandu".to_string()),
        ]);
        let get = |s: &str| of_folder(&p(s), &zones, "Europe/Prague");
        assert_eq!((get("India").id.as_str(), get("India").source), ("Asia/Kolkata", Source::Own));
        assert_eq!((get("India/Delhi/1").id.as_str(), get("India/Delhi/1").source), ("Asia/Kolkata", Source::Inherited));
        assert_eq!((get("India/Nepal").id.as_str(), get("India/Nepal").source), ("Asia/Kathmandu", Source::Own));
        assert_eq!(get("India/Nepal/2").folder, Some(p("India/Nepal")));
        assert_eq!((get("Indiana").id.as_str(), get("Indiana").source), ("Europe/Prague", Source::Default));
    }
}
