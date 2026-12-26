//! Finds positions for photos from a camera without GPS: a phone was at the same place at the same time.

use jiff::Timestamp;
use serde::Serialize;
use std::path::PathBuf;

use crate::facts::Facts;
use crate::zone::{self, TwiceHour, VideoTime};
use crate::Point;

#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct Suggestion {
    pub path: PathBuf,
    pub point: Point,
    /// The photo that the position comes from, and how far apart they were taken.
    pub from: String,
    pub seconds: i64,
}

/// `moment` gives the time of the photos that need a position; photos without one are left out.
pub fn suggest(photos: &[Facts], moment: impl Fn(&Facts) -> Option<Timestamp>, phone: &[Facts], minutes: u32) -> Vec<Suggestion> {
    let mut known: Vec<(i64, Point, &Facts)> = phone
        .iter()
        .filter_map(|f| {
            let p = f.point?;
            // The clock of a phone follows the place, so the place gives the zone when the photo does not.
            let zone = zone::at(p).and_then(zone::find);
            let zone = zone.or_else(|| f.offset.is_some().then_some(jiff::tz::TimeZone::UTC))?;
            Some((f.moment(&zone, TwiceHour::Skip, VideoTime::Utc)?.as_second(), p, f))
        })
        .collect();
    known.sort_by_key(|k| k.0);
    let limit = i64::from(minutes) * 60;
    photos
        .iter()
        .filter(|f| f.point.is_none() && f.error.is_none())
        .filter_map(|f| {
            let t = moment(f)?.as_second();
            let i = known.partition_point(|k| k.0 < t);
            let near = known[i.saturating_sub(1)..(i + 1).min(known.len())].iter().min_by_key(|k| (k.0 - t).abs())?;
            let seconds = (near.0 - t).abs();
            (seconds <= limit).then(|| Suggestion {
                path: f.path.clone(),
                point: near.1,
                from: near.2.path.file_name().unwrap_or_default().to_string_lossy().into_owned(),
                seconds,
            })
        })
        .collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    const DELHI: Point = Point { lat: 28.61, lon: 77.2 };
    const AGRA: Point = Point { lat: 27.18, lon: 78.02 };

    fn photo(name: &str, taken: &str, offset: Option<&str>, point: Option<Point>) -> Facts {
        Facts { path: name.into(), taken: Some(taken.into()), offset: offset.map(Into::into), point, ..Default::default() }
    }

    #[test]
    fn the_nearest_in_time_wins() {
        let phone = [
            photo("late.jpg", "2026-07-15T18:00:00", Some("+05:30"), Some(AGRA)),
            // No zone in the file: 12:10 at this place is 06:40 UTC.
            photo("noon.jpg", "2026-07-15T12:10:00", None, Some(DELHI)),
            photo("nowhere.jpg", "2026-07-15T12:01:00", Some("+05:30"), None),
        ];
        let photos = [
            photo("a", "2026-07-15T12:00:00", None, None),
            photo("b", "2026-07-15T17:45:00", None, None),
            photo("c", "2026-07-15T15:00:00", None, None),
            photo("d", "2026-07-15T12:00:00", None, Some(AGRA)),
            // Camera left on the time of home: 08:41 in Prague is the same moment as 12:11 in India.
            photo("e", "2026-07-15T08:41:00", Some("+02:00"), None),
        ];
        let india = zone::find("Asia/Kolkata").unwrap();
        let get = |minutes| {
            suggest(&photos, |f| f.moment(&india, TwiceHour::Skip, VideoTime::Utc), &phone, minutes)
                .into_iter()
                .map(|s| (s.path.display().to_string(), s.from, s.seconds))
                .collect::<Vec<_>>()
        };
        let t = |a: &str, b: &str, s| (a.to_string(), b.to_string(), s);
        assert_eq!(get(30), [t("a", "noon.jpg", 600), t("b", "late.jpg", 900), t("e", "noon.jpg", 60)]);
        assert_eq!(get(5), [t("e", "noon.jpg", 60)]);
        assert!(suggest(&photos, |_| None, &phone, 30).is_empty());
        assert!(suggest(&photos, |f| f.moment(&india, TwiceHour::Skip, VideoTime::Utc), &[], 30).is_empty());
    }
}
