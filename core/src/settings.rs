//! What the application remembers between runs.

use serde::{Deserialize, Serialize};
use serde_json::Value;
use std::collections::BTreeMap;
use std::io::Write;
use std::path::{Path, PathBuf};

use crate::zone::{self, TwiceHour, VideoTime};

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Settings {
    /// `en`, `cs`, or empty for the language of the system.
    pub language: String,
    pub dark: bool,
    pub default_zone: String,
    /// Zones set on folders.
    pub zones: BTreeMap<String, String>,
    pub favorites: Vec<String>,
    pub twice: TwiceHour,
    pub video: VideoTime,
    pub keep_time: bool,
    pub map: String,
    pub map_view: Option<[f64; 3]>,
    pub exiftool: String,
    pub folder: String,
    pub subfolders: bool,
    pub phone_folder: String,
    pub phone_minutes: u32,
    /// Folders of the map of all photos before 0.8. Favorite folders are on that map now; these are added to them once.
    #[serde(skip_serializing)]
    pub library: Vec<String>,
    /// The user was asked once where home is, which is the default zone.
    pub home_asked: bool,
    /// The tour of the app started once by itself.
    pub tour_shown: bool,
    /// The user was asked once who took the photos, for the copyright.
    pub author_asked: bool,
    pub spots: Vec<Spot>,
    /// Photos stand in the order in which they were taken, not by name.
    pub by_time: bool,
    /// Positions come from all photos of the library instead of one folder.
    pub phone_library: bool,
    /// Width of the panel on the right in pixels; the window keeps room for the photos.
    pub panel_width: u32,
    /// Width of a thumbnail in pixels.
    pub thumb_size: u32,
    /// The keyword library: paths of keywords, see `keywords`.
    pub keywords: Vec<String>,
    /// Keywords given to photos lately, the last first.
    pub recent_keywords: Vec<String>,
    /// The copyright that photos get with one click, such as `© 2027 Martin`; never by itself.
    pub copyright: String,
    /// The folder last shown on the map of photos.
    pub map_folder: String,
    /// The page the window was left on: `view`, or `overview` for the check of the archive.
    pub mode: String,
    /// What the check of the archive, the status line and the filter "Missing" look for:
    /// `point`, `zone`, `rights`, `author`, `text`, `keywords`, `rating`, `rejected`.
    pub watch: Vec<String>,
    /// The view shows the photos on a large map instead of a grid.
    pub view_map: bool,
    /// Asks GitHub once at start whether a newer version is out.
    pub check_updates: bool,
    /// A newer version that the user does not want to hear about again.
    pub skip_version: String,
    /// Filters the user saved under a name, such as "5 stars without a position".
    pub saved_filters: Vec<SavedFilter>,
    /// What the photos are ordered by: `name`, `time`, `rating`, `size`, `kind`, `camera` or `iso`; empty follows `by_time`.
    pub sort: String,
    /// The order is turned around.
    pub sort_desc: bool,
    /// The photos stand in a list with columns instead of a grid.
    pub list_view: bool,
    /// Height of the large preview at the top of the panel, in pixels; 0 hides it.
    pub preview_height: u32,
    /// Parts of the panel and groups of the filter panel that the user folded.
    pub closed_parts: Vec<String>,
    /// Lines of the metadata that the user does not want to see.
    pub hidden_details: Vec<String>,
    /// Width of the folders and filters on the left, in pixels.
    pub side_width: u32,
    /// Share of the height on the left that the folders take; the filters get the rest.
    pub side_split: f64,
    /// The line under a thumbnail in the view: `exposure`, `camera`, `date`, `keywords` or `none`.
    pub thumb_info: String,
    /// What a double click on a photo does: `loupe` shows it large, `open` opens it in its program,
    /// `edit` opens it in the editor below.
    pub double_click: String,
    /// The large preview at the top of the panel on the right is shown.
    pub show_preview: bool,
    /// How keywords are given to photos: `type` a field with suggestions, `tree` the whole library with check boxes.
    pub keyword_view: String,
    /// Backups older than this many days are deleted; 0 keeps them for ever.
    pub backup_days: u32,
    /// Backups take at most this many gigabytes; the oldest go first. 0 has no limit.
    pub backup_gb: u32,
    /// The program that the user chose to edit photos in, such as Photoshop; empty when none.
    pub editor: String,
    /// Of a raw file and its JPEG, the editor gets the raw file.
    pub edit_raw: bool,
}

/// A saved filter: the values of the filters, and the chip and tab it belongs to.
#[derive(Clone, Debug, Default, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct SavedFilter {
    pub name: String,
    /// `all`, `point`, `zone`, `picked` and so on.
    pub chip: String,
    /// `view`, `time` or `place`.
    pub mode: String,
    /// Only filters that are on, by their names in the window, such as `stars` or `isoMin`.
    pub values: BTreeMap<String, FilterValue>,
}

/// The value of one filter: one value, or several of which a photo has any (filters before 0.17 had one).
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(untagged)]
pub enum FilterValue {
    One(String),
    Many(Vec<String>),
}

/// A favorite place. The name is only for the user and is never written to photos.
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
pub struct Spot {
    pub name: String,
    pub lat: f64,
    pub lon: f64,
}

impl Default for Settings {
    fn default() -> Self {
        Settings {
            language: String::new(),
            dark: false,
            default_zone: "Europe/Prague".into(),
            zones: BTreeMap::new(),
            favorites: vec![],
            twice: TwiceHour::Skip,
            video: VideoTime::Utc,
            keep_time: true,
            map: "osm".into(),
            map_view: None,
            exiftool: "exiftool".into(),
            folder: String::new(),
            subfolders: false,
            phone_folder: String::new(),
            phone_minutes: 30,
            library: vec![],
            home_asked: false,
            tour_shown: false,
            author_asked: false,
            spots: vec![],
            by_time: false,
            phone_library: false,
            panel_width: 372,
            thumb_size: 158,
            keywords: vec![],
            recent_keywords: vec![],
            copyright: String::new(),
            map_folder: String::new(),
            mode: "view".into(),
            watch: vec!["point".into(), "zone".into(), "rights".into()],
            view_map: false,
            saved_filters: vec![],
            sort: String::new(),
            sort_desc: false,
            list_view: false,
            preview_height: 260,
            closed_parts: vec![],
            hidden_details: vec![],
            side_width: 248,
            side_split: 0.42,
            thumb_info: "exposure".into(),
            double_click: "loupe".into(),
            show_preview: true,
            keyword_view: "type".into(),
            editor: String::new(),
            edit_raw: true,
            check_updates: true,
            backup_days: 30,
            backup_gb: 20,
            skip_version: String::new(),
        }
    }
}

pub struct Store {
    pub path: PathBuf,
    /// Settings of PhotoTools 0.3 and older, read once.
    pub old: Option<PathBuf>,
}

impl Store {
    pub fn load(&self) -> Settings {
        match std::fs::read(&self.path) {
            Ok(data) => {
                let mut s: Settings = serde_json::from_slice(&data).unwrap_or_else(|_| {
                    // Folder zones are work of the user; a damaged file is kept for rescue.
                    let _ = std::fs::rename(&self.path, self.path.with_extension("bad.json"));
                    Settings::default()
                });
                if zone::find(&s.default_zone).is_none() {
                    s.default_zone = Settings::default().default_zone;
                }
                for f in std::mem::take(&mut s.library) {
                    if !s.favorites.contains(&f) {
                        s.favorites.push(f);
                    }
                }
                s
            }
            Err(_) => self.old.as_deref().and_then(import).unwrap_or_default(),
        }
    }

    pub fn save(&self, s: &Settings) -> std::io::Result<()> {
        let dir = self.path.parent().unwrap_or(Path::new("."));
        std::fs::create_dir_all(dir)?;
        let temp = self.path.with_extension("new");
        let mut f = std::fs::File::create(&temp)?;
        f.write_all(&serde_json::to_vec_pretty(s)?)?;
        f.sync_all()?;
        std::fs::rename(&temp, &self.path)
    }
}

fn import(path: &Path) -> Option<Settings> {
    let data = std::fs::read(path).ok()?;
    let v: Value = serde_json::from_slice(data.strip_prefix(b"\xef\xbb\xbf").unwrap_or(&data)).ok()?;
    let text = |k: &str| v.get(k).and_then(Value::as_str).unwrap_or_default();
    let number = |k: &str| v.get(k).and_then(Value::as_f64);
    let valid = |z: &str| zone::find(z).is_some();
    let base = Settings::default();
    Some(Settings {
        language: match text("Language") {
            "English" => "en".into(),
            "Czech" => "cs".into(),
            _ => String::new(),
        },
        dark: matches!(text("Theme"), "Dark" | "Lightroom"),
        default_zone: Some(text("DefaultZoneId")).filter(|z| valid(z)).map_or(base.default_zone, Into::into),
        zones: v
            .get("FolderZones")
            .and_then(Value::as_object)
            .into_iter()
            .flatten()
            .filter_map(|(k, z)| Some((k.clone(), z.as_str().filter(|z| valid(z))?.to_string())))
            .collect(),
        favorites: v.get("FavoriteFolders").and_then(Value::as_array).into_iter().flatten().filter_map(|f| Some(f.as_str()?.to_string())).collect(),
        twice: match text("AmbiguousPolicy") {
            "Earlier" => TwiceHour::Summer,
            "Later" => TwiceHour::Winter,
            _ => TwiceHour::Skip,
        },
        video: if text("VideoTime") == "Local" { VideoTime::Local } else { VideoTime::Utc },
        keep_time: v.get("PreserveModificationTime").and_then(Value::as_bool).unwrap_or(true),
        map: if text("MapProviderId").to_lowercase().contains("topo") { "topo".into() } else { base.map },
        map_view: number("MapLatitude").zip(number("MapLongitude")).zip(number("MapZoom")).map(|((a, b), c)| [a, b, c]),
        // The old version was unpacked with its own ExifTool; only a path chosen by the user is worth keeping.
        exiftool: Some(text("ExifToolPath")).filter(|p| Path::new(p).is_file()).map_or(base.exiftool, Into::into),
        folder: text("BrowserFolder").into(),
        subfolders: v.get("TimeZoneIncludeSubfolders").and_then(Value::as_bool).unwrap_or(false),
        ..Settings::default()
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn survives_a_round_and_damage() {
        let dir = tempfile::tempdir().unwrap();
        let store = Store { path: dir.path().join("a/config.json"), old: None };
        assert_eq!(store.load(), Settings::default());
        let s = Settings { zones: [("/a".to_string(), "Asia/Kolkata".to_string())].into(), dark: true, ..Default::default() };
        store.save(&s).unwrap();
        assert_eq!(store.load(), s);
        std::fs::write(&store.path, "{ broken").unwrap();
        assert_eq!(store.load(), Settings::default());
        assert!(dir.path().join("a/config.bad.json").exists());
        // Settings written by another version: unknown keys are ignored, missing ones get their default.
        std::fs::write(&store.path, r#"{ "dark": true, "future": 1 }"#).unwrap();
        assert!(store.load().dark && store.load().keep_time);
        assert_eq!((store.load().panel_width, store.load().thumb_size), (372, 158));
    }

    #[test]
    fn the_layout_of_bridge_is_remembered() {
        let dir = tempfile::tempdir().unwrap();
        let store = Store { path: dir.path().join("config.json"), old: None };
        // Settings of 0.14 know nothing of it: the grid by time stays, the preview has its usual height.
        std::fs::write(&store.path, r#"{ "byTime": true, "viewMap": false }"#).unwrap();
        let s = store.load();
        assert_eq!((s.sort.as_str(), s.sort_desc, s.list_view, s.preview_height), ("", false, false, 260));
        assert!(s.closed_parts.is_empty() && s.hidden_details.is_empty() && s.by_time);
        assert_eq!((s.side_width, s.side_split, s.thumb_info.as_str(), s.double_click.as_str()), (248, 0.42, "exposure", "loupe"));
        let s = Settings { sort: "rating".into(), sort_desc: true, list_view: true, preview_height: 400, closed_parts: vec!["p:preview".into(), "f:aperture".into()], hidden_details: vec!["iso".into()], ..s };
        store.save(&s).unwrap();
        assert_eq!(store.load(), s);
        let text = std::fs::read_to_string(&store.path).unwrap();
        for key in ["\"sort\"", "sortDesc", "listView", "previewHeight", "closedParts", "hiddenDetails"] {
            assert!(text.contains(key), "{key}");
        }
    }

    #[test]
    fn saved_filters_keep_one_value_or_several() {
        let dir = tempfile::tempdir().unwrap();
        let store = Store { path: dir.path().join("config.json"), old: None };
        // A filter saved by 0.16 has one text per filter; the preview and the keyword field stay as they were.
        std::fs::write(&store.path, r#"{ "savedFilters": [{ "name": "Canon", "chip": "all", "mode": "view", "values": { "camera": "Canon EOS R6" } }] }"#).unwrap();
        let s = store.load();
        assert_eq!(s.saved_filters[0].values["camera"], FilterValue::One("Canon EOS R6".into()));
        assert!(s.show_preview);
        assert_eq!(s.keyword_view, "type");
        let mut values = BTreeMap::new();
        values.insert("keyword".to_string(), FilterValue::Many(vec!["Rodina|Anna".into(), "Hory".into()]));
        values.insert("stars".to_string(), FilterValue::One("3".into()));
        let s = Settings { saved_filters: vec![SavedFilter { name: "Rodina nebo hory".into(), chip: "all".into(), mode: "view".into(), values }], show_preview: false, keyword_view: "tree".into(), ..s };
        store.save(&s).unwrap();
        assert_eq!(store.load(), s);
        let text = std::fs::read_to_string(&store.path).unwrap();
        assert!(text.contains("showPreview") && text.contains("keywordView") && text.contains("Rodina|Anna"), "{text}");
    }

    #[test]
    fn folders_of_the_map_become_favorites() {
        let dir = tempfile::tempdir().unwrap();
        let store = Store { path: dir.path().join("config.json"), old: None };
        std::fs::write(&store.path, r#"{ "favorites": ["/a"], "library": ["/a", "/b"] }"#).unwrap();
        let s = store.load();
        assert_eq!((s.favorites, s.library), (vec!["/a".to_string(), "/b".to_string()], vec![]));
        store.save(&store.load()).unwrap();
        assert!(!std::fs::read_to_string(&store.path).unwrap().contains("library"));
    }

    #[test]
    fn takes_over_the_old_settings() {
        let dir = tempfile::tempdir().unwrap();
        let old = dir.path().join("settings.json");
        std::fs::write(&old, "\u{feff}".to_string() + r#"{ "Language": "Czech", "Theme": "Lightroom", "DefaultZoneId": "Asia/Kolkata", "AmbiguousPolicy": "Later",
            "PreserveModificationTime": false, "FolderZones": { "C:\\Foto\\Nepál": "Asia/Kathmandu", "x": "Nonsense" }, "FavoriteFolders": ["C:\\Foto"],
            "VideoTime": "Local", "MapProviderId": "opentopomap", "MapLatitude": 1.5, "MapLongitude": 2, "MapZoom": 7, "ExifToolPath": "exiftool" }"#).unwrap();
        let store = Store { path: dir.path().join("config.json"), old: Some(old.clone()) };
        let s = store.load();
        assert_eq!((s.language.as_str(), s.dark, s.default_zone.as_str(), s.twice, s.keep_time), ("cs", true, "Asia/Kolkata", TwiceHour::Winter, false));
        assert_eq!(s.zones, [("C:\\Foto\\Nepál".to_string(), "Asia/Kathmandu".to_string())].into());
        assert_eq!((s.favorites.len(), s.video, s.map.as_str(), s.map_view), (1, VideoTime::Local, "topo", Some([1.5, 2.0, 7.0])));
        assert!(old.exists());
    }
}
