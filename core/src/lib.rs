//! Everything PhotoTools knows about photos, without any user interface.
//!
//! The rules that matter most:
//! - Raw files are never written; their data goes to the XMP sidecar next to them.
//! - A time zone that a file already has is never changed, unless the user corrects a wrong clock.
//! - A file is never edited in place. ExifTool writes a copy next to it, the copy is checked, the original is
//!   stored in the backups, and only then does the copy take its place. See `save`.

pub mod backup;
pub mod cache;
pub mod cities;
pub mod exiftool;
pub mod facts;
pub mod folder;
pub mod keywords;
pub mod library;
pub mod moving;
pub mod nearby;
pub mod plan;
pub mod save;
pub mod settings;
pub mod thumbs;
pub mod report;
pub mod update;
pub mod zone;

use serde::{Deserialize, Serialize};

/// A place on the map, in decimal degrees.
#[derive(Clone, Copy, Debug, PartialEq, Serialize, Deserialize)]
pub struct Point {
    pub lat: f64,
    pub lon: f64,
}

impl Point {
    /// Rounds to seven decimals (about a centimetre) and brings the longitude into range.
    pub fn new(lat: f64, lon: f64) -> Option<Point> {
        if !lat.is_finite() || !lon.is_finite() || !(-90.0..=90.0).contains(&lat) {
            return None;
        }
        let round = |v: f64| (v * 1e7).round() / 1e7 + 0.0;
        let lon = if (-180.0..=180.0).contains(&lon) { lon } else { (lon + 180.0).rem_euclid(360.0) - 180.0 };
        Some(Point { lat: round(lat), lon: round(lon) })
    }

    /// Equal up to what the formats can store.
    pub fn same(&self, other: &Point) -> bool {
        (self.lat - other.lat).abs() < 2e-5 && (self.lon - other.lon).abs() < 2e-5
    }
}

/// Failures of a whole operation. The user interface translates the codes.
#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(tag = "code", rename_all = "camelCase")]
pub enum Error {
    Cancelled,
    ExifToolMissing { path: String },
    ExifTool { text: String },
    Io { path: String, text: String },
}

impl Error {
    pub(crate) fn io(path: &std::path::Path, e: std::io::Error) -> Error {
        Error::Io { path: path.display().to_string(), text: e.to_string() }
    }
}

pub type Result<T> = std::result::Result<T, Error>;

/// Size and modification time: tells whether a file changed since it was read.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub struct Stamp {
    pub size: u64,
    pub time: Option<std::time::SystemTime>,
}

impl Stamp {
    pub fn of(path: &std::path::Path) -> Option<Stamp> {
        let (size, nanos, _) = cache::state(path)?;
        Some(Stamp { size, time: Some(std::time::UNIX_EPOCH + std::time::Duration::from_nanos(nanos)) })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn points() {
        assert_eq!(Point::new(50.123_456_789, 14.5).unwrap().lat, 50.123_456_8);
        assert_eq!(Point::new(0.0, 190.0).unwrap().lon, -170.0);
        assert_eq!(Point::new(0.0, -181.0).unwrap().lon, 179.0);
        assert_eq!(Point::new(0.0, 180.0).unwrap().lon, 180.0);
        assert!(Point::new(90.1, 0.0).is_none());
        assert!(Point::new(f64::NAN, 0.0).is_none());
        assert_eq!(Point::new(-0.0, -0.0).unwrap().lat.to_bits(), 0f64.to_bits());
    }
}
