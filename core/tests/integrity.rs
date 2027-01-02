//! Photos must survive everything. These tests need ExifTool: on the PATH, or given by EXIFTOOL.
//! PHOTOTOOLS_SAMPLES can name a folder with photos of many cameras; all of them are then saved and taken back.

use photo_core::backup::Backups;
use photo_core::cache::Cache;
use photo_core::exiftool::{locate, ExifTool};
use photo_core::facts::{self, Facts, Fix};
use photo_core::folder;
use photo_core::library::Library;
use photo_core::plan::{self, Mark, Plan, Rules, Texts, Wishes, ZoneChange};
use photo_core::save::{self, Options, Problem, Summary};
use photo_core::zone::{TwiceHour, VideoTime};
use photo_core::{Error, Point};
use std::collections::{BTreeMap, HashMap};
use std::path::{Path, PathBuf};
use std::sync::atomic::Ordering::Relaxed;

const PRAGUE: Point = Point { lat: 50.0875123, lon: 14.4214456 };
const SANTIAGO: Point = Point { lat: -33.45, lon: -70.66 };

fn exiftool() -> ExifTool {
    let t = ExifTool::new(std::env::var_os("EXIFTOOL").map_or_else(|| locate("exiftool"), PathBuf::from));
    assert!(t.version().is_some(), "these tests need ExifTool ({})", t.path.display());
    t
}

struct Desk {
    _temp: tempfile::TempDir,
    photos: PathBuf,
    backups: Backups,
    backup_dir: PathBuf,
    tool: ExifTool,
    /// Every test reads through the kept answers, so that they never hide a change.
    cache: Cache,
}

fn data(name: &str) -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("tests/data").join(name)
}

impl Desk {
    fn new(files: &[(&str, &str)]) -> Desk {
        let temp = tempfile::tempdir().unwrap();
        let photos = temp.path().join("Léto 50%d 写真");
        std::fs::create_dir(&photos).unwrap();
        let backup_dir = temp.path().join("backups");
        let tool = exiftool();
        let cache = Cache::new(temp.path().join("cache"), facts::tags(), &tool.path);
        let d = Desk { photos, backups: Backups::new(&backup_dir), backup_dir, tool, cache, _temp: temp };
        for (from, to) in files {
            std::fs::copy(data(from), d.path(to)).unwrap();
        }
        d
    }
    fn path(&self, name: &str) -> PathBuf {
        self.photos.join(name)
    }
    fn exif(&self, args: &[&str], name: &str) {
        let mut a = vec!["-charset", "filename=utf8", "-overwrite_original"];
        a.extend(args);
        let p = self.path(name);
        a.push(p.to_str().unwrap());
        let out = self.tool.run(&a, None).unwrap();
        assert!(String::from_utf8_lossy(&out.stdout).contains("1 image files"), "{}", out.stderr);
    }
    fn tag(&self, tag: &str, name: &str) -> String {
        let p = self.path(name);
        let out = self.tool.run(&["-charset", "filename=utf8", "-s3", "-n", tag, p.to_str().unwrap()], None).unwrap();
        String::from_utf8_lossy(&out.stdout).trim().to_string()
    }
    fn read(&self) -> Vec<Facts> {
        let files: Vec<PathBuf> = folder::list(&self.photos, true).unwrap().items.into_iter().flat_map(|i| i.files).collect();
        facts::read(&self.tool, Some(&self.cache), &files, &|_| {}).unwrap()
    }
    /// Plans a zone for everything and a position for the named files (`*` for all).
    fn plan(&self, positions: &[(&str, Option<Point>)]) -> Plan {
        let facts = self.read();
        let mut at: HashMap<PathBuf, Option<Point>> = HashMap::new();
        for (name, p) in positions {
            for f in &facts {
                if *name == "*" || f.path == self.path(name) {
                    at.insert(f.path.clone(), *p);
                }
            }
        }
        let zones = BTreeMap::new();
        plan::make(&facts, &Wishes { positions: at, add_zones: true, ..Default::default() }, &Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc })
    }
    fn save(&self, plan: &Plan) -> Summary {
        let s = save::run(&self.tool, &plan.files, &self.backups, &Options { keep_time: true, ..Default::default() }, &|_, _| {}).unwrap();
        // As the application does: a saved file can keep its size and time, and on Windows even its creation time.
        self.cache.forget(plan.files.iter().map(|f| &f.path));
        s
    }
    fn snapshot(&self) -> BTreeMap<String, (Vec<u8>, std::time::SystemTime)> {
        std::fs::read_dir(&self.photos)
            .unwrap()
            .map(|e| {
                let e = e.unwrap();
                (e.file_name().into_string().unwrap(), (std::fs::read(e.path()).unwrap(), e.metadata().unwrap().modified().unwrap()))
            })
            .collect()
    }
    fn undo(&self, s: &Summary) -> save::Problem {
        let u = self.backups.undo(s.backup.as_ref().unwrap(), &|_, _| {}).unwrap();
        self.cache.forget(&u.paths);
        u.issues.into_iter().next().map_or(Problem::Failed { text: "none".into() }, |i| i.problem)
    }
}

/// Everything at once: corrected clocks, positions.
fn plan_all(facts: &[Facts], fix: &Fix) -> Plan {
    let wishes = Wishes {
        positions: facts.iter().map(|f| (f.path.clone(), Some(PRAGUE))).collect(),
        add_zones: true,
        fixes: facts.iter().map(|f| (f.path.clone(), fix.clone())).collect(),
        ..Default::default()
    };
    let zones = BTreeMap::new();
    plan::make(facts, &wishes, &Rules { zones: &zones, default_zone: "Asia/Kolkata", twice: TwiceHour::Skip, video: VideoTime::Utc })
}

fn home() -> Fix {
    Fix { clock: Some("Europe/Prague".into()), zone: Some("Asia/Kolkata".into()), shift: 0 }
}

#[test]
fn a_wrong_clock_is_corrected_everywhere() {
    let d = Desk::new(&ALL);
    d.exif(
        &[
            "-ExifIFD:OffsetTimeOriginal=+02:00", "-ExifIFD:OffsetTime=+02:00", "-IFD0:ModifyDate=2026:08:01 10:00:00", "-ExifIFD:CreateDate=2026:07:15 12:00:01",
            "-ExifIFD:SubSecTimeOriginal=25", "-XMP-photoshop:DateCreated=2026:07:15 12:00:00.25", "-XMP-xmp:CreateDate=2026:07:15 12:00:00.25+02:00",
            "-XMP-xmp:ModifyDate=2026:08:01 10:00:00+02:00", "-IPTC:DateCreated=2026:07:15", "-IPTC:TimeCreated=12:00:00+02:00", "-Photoshop:IPTCDigest=new", "-XMP-dc:Title=Taj",
        ],
        "a.jpg",
    );
    let before = d.snapshot();
    let s = d.save(&plan_all(&d.read(), &home()));
    assert_eq!(s.issues, []);
    // The undated photo only gets its place.
    assert_eq!((s.saved.len(), s.fixed, s.positions), (5, 4, 5));
    for (tag, name, want) in [
        ("-ExifIFD:DateTimeOriginal", "a.jpg", "2026:07:15 15:30:00"),
        ("-ExifIFD:CreateDate", "a.jpg", "2026:07:15 15:30:01"),
        ("-ExifIFD:OffsetTimeOriginal", "a.jpg", "+05:30"),
        ("-ExifIFD:OffsetTimeDigitized", "a.jpg", "+05:30"),
        ("-XMP-photoshop:DateCreated", "a.jpg", "2026:07:15 15:30:00.25+05:30"),
        ("-XMP-xmp:CreateDate", "a.jpg", "2026:07:15 15:30:00.25+05:30"),
        ("-IPTC:TimeCreated", "a.jpg", "15:30:00+05:30"),
        // When the photo was edited is another matter.
        ("-IFD0:ModifyDate", "a.jpg", "2026:08:01 10:00:00"),
        ("-ExifIFD:OffsetTime", "a.jpg", "+02:00"),
        ("-XMP-xmp:ModifyDate", "a.jpg", "2026:08:01 10:00:00+02:00"),
        ("-XMP-dc:Title", "a.jpg", "Taj"),
        ("-XMP-exif:DateTimeOriginal", "b.xmp", "2026:07:15 15:30:00+05:30"),
        ("-Keys:CreationDate", "c.mp4", "2026:07:15 15:30:00+05:30"),
    ] {
        assert_eq!(d.tag(tag, name), want, "{tag} {name}");
    }
    assert_eq!(d.tag("-Photoshop:IPTCDigest", "a.jpg"), d.tag("-CurrentIPTCDigest", "a.jpg"));
    assert_eq!(d.snapshot()["b.ORF"], before["b.ORF"]);
    // Read again, the time is what it should be, and a plan without corrections has nothing to do.
    assert!(d.read().iter().filter(|f| f.taken.is_some()).all(|f| f.taken.as_deref() == Some("2026-07-15T15:30:00") && f.offset.as_deref() == Some("+05:30")));
    let again = plan::make(&d.read(), &Wishes { add_zones: true, ..Default::default() }, &Rules { zones: &BTreeMap::new(), default_zone: "Asia/Kolkata", twice: TwiceHour::Skip, video: VideoTime::Utc });
    assert!(again.files.iter().all(|f| !f.writes()), "{:?}", again.files);
    d.undo(&s);
    assert_eq!(d.snapshot(), before);
}

const ALL: [(&str, &str); 5] = [("tiny.jpg", "a.jpg"), ("tiny.orf", "b.ORF"), ("tiny.mp4", "c.mp4"), ("tiny.mov", "d.MOV"), ("thumb.jpg", "undated.jpg")];

#[test]
fn saves_and_takes_back() {
    let d = Desk::new(&ALL);
    filetime::set_file_mtime(d.path("a.jpg"), filetime::FileTime::from_unix_time(1_600_000_000, 0)).unwrap();
    let before = d.snapshot();
    let s = d.save(&d.plan(&[("*", Some(PRAGUE))]));
    assert_eq!(s.issues, []);
    assert_eq!((s.saved.len(), s.positions), (5, 5));

    let after = d.snapshot();
    assert_eq!(after["b.ORF"], before["b.ORF"], "a raw file is never written");
    assert_eq!(after.len(), 6, "only the sidecar is new: {:?}", after.keys());
    assert_eq!(after["a.jpg"].1, before["a.jpg"].1, "the time of the file stays");
    assert_ne!(after["a.jpg"].0, before["a.jpg"].0);
    assert_eq!(d.tag("-ExifIFD:OffsetTimeOriginal", "a.jpg"), "+02:00");
    assert_eq!(d.tag("-XMP-exif:DateTimeOriginal", "b.xmp"), "2026:07:15 12:00:00+02:00");
    assert_eq!(d.tag("-Keys:CreationDate", "c.mp4"), "2026:07:15 12:00:00+02:00");

    // Read again: everything is in place and there is nothing left to write.
    let again = d.plan(&[("*", Some(PRAGUE))]);
    assert!(again.files.iter().all(|f| !f.writes()), "{:?}", again.files);
    assert!(again.files.iter().all(|f| f.facts.point.unwrap().same(&PRAGUE)));

    assert_eq!(d.backups.sets()[0].files, 5);
    d.undo(&s);
    assert_eq!(d.snapshot(), before);
    assert!(d.backups.sets().is_empty());
}

#[test]
fn an_existing_zone_is_sacred() {
    let d = Desk::new(&[("tiny.jpg", "one.jpg"), ("tiny.jpg", "other.jpg"), ("tiny.mp4", "v.mp4")]);
    d.exif(&["-ExifIFD:OffsetTime=+09:00"], "one.jpg");
    d.exif(&["-ExifIFD:OffsetTimeDigitized=-03:00"], "other.jpg");
    d.exif(&["-Keys:CreationDate=2026:07:15 19:00:00+09:00"], "v.mp4");
    let before = d.snapshot();
    assert!(d.save(&d.plan(&[])).saved.is_empty());
    assert_eq!(d.snapshot(), before);
    // A new position does not touch it either.
    assert_eq!(d.save(&d.plan(&[("*", Some(SANTIAGO))])).saved.len(), 3);
    assert_eq!((d.tag("-ExifIFD:OffsetTime", "one.jpg"), d.tag("-ExifIFD:OffsetTimeOriginal", "one.jpg")), ("+09:00".into(), "".into()));
    assert_eq!(d.tag("-Keys:CreationDate", "v.mp4"), "2026:07:15 19:00:00+09:00");
}

#[test]
fn positions_are_set_moved_and_removed() {
    let d = Desk::new(&ALL);
    let point = |d: &Desk| d.read().iter().map(|f| f.point).collect::<Vec<_>>();
    d.exif(&["-GPS:GPSAltitude=300", "-GPS:GPSAltitudeRef=0", "-GPS:GPSLatitude=1", "-GPS:GPSLongitude=1", "-GPS:GPSLatitudeRef=N", "-GPS:GPSLongitudeRef=E", "-XMP-exif:GPSLatitude=1", "-XMP-exif:GPSLongitude=1"], "a.jpg");
    for p in [SANTIAGO, PRAGUE] {
        assert_eq!(d.save(&d.plan(&[("*", Some(p))])).issues, []);
        assert!(point(&d).iter().all(|q| q.unwrap().same(&p)), "{:?}", point(&d));
    }
    assert_eq!(d.tag("-GPSAltitude", "a.jpg"), "", "the height of the old place is gone");
    assert_eq!(d.tag("-XMP-exif:GPSLatitude", "a.jpg"), "50.0875123", "the second copy of the position agrees");
    assert_eq!(d.save(&d.plan(&[("*", None)])).issues, []);
    assert!(point(&d).iter().all(Option::is_none), "{:?}", point(&d));
    assert_eq!(d.tag("-XMP-exif:DateTimeOriginal", "b.xmp"), "2026:07:15 12:00:00+02:00", "the zone stays");
}

#[test]
fn keywords_are_written_as_lightroom_classic_does() {
    let d = Desk::new(&ALL);
    d.exif(&["-IPTC:Keywords=old", "-IPTC:CodedCharacterSet=UTF8", "-XMP-dc:Subject=old", "-XMP-xmp:Rating=3"], "a.jpg");
    let before = d.snapshot();
    let set = |d: &Desk, kw: &[&str]| {
        let facts = d.read();
        let keywords = facts.iter().filter(|f| !f.path.ends_with("undated.jpg")).map(|f| (f.path.clone(), kw.iter().map(|s| s.to_string()).collect())).collect();
        let zones = BTreeMap::new();
        let plan = plan::make(&facts, &Wishes { keywords, ..Default::default() }, &Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc });
        d.save(&plan)
    };
    let s = set(&d, &["Zvířata|Ptáci|Kos", "Praha"]);
    assert_eq!((s.issues.len(), s.keywords), (0, 4), "{:?}", s.issues);
    for f in d.read().iter().filter(|f| !f.path.ends_with("undated.jpg")) {
        assert_eq!(f.keywords, ["Zvířata|Ptáci|Kos", "Praha"], "{}", f.path.display());
    }
    assert_eq!(d.tag("-XMP-dc:Subject", "a.jpg"), "Zvířata, Ptáci, Kos, Praha");
    assert_eq!(d.tag("-IPTC:Keywords", "a.jpg"), "Zvířata, Ptáci, Kos, Praha", "IPTC agrees");
    assert_eq!(d.tag("-XMP-xmp:Rating", "a.jpg"), "3", "the rest stays");
    assert_eq!(d.tag("-XMP-lr:HierarchicalSubject", "b.xmp"), "Zvířata|Ptáci|Kos, Praha");
    // Taking all of them away.
    let s2 = set(&d, &[]);
    assert_eq!((s2.issues.len(), s2.keywords), (0, 4), "{:?}", s2.issues);
    assert!(d.read().iter().all(|f| f.keywords.is_empty()));
    assert_eq!(d.tag("-IPTC:Keywords", "a.jpg"), "");
    d.undo(&s2);
    d.undo(&s);
    assert_eq!(d.snapshot(), before);
}

#[test]
fn stars_and_flags_are_written_as_lightroom_classic_does() {
    let d = Desk::new(&ALL);
    d.exif(&["-XMP-dc:Subject=keep"], "a.jpg");
    let before = d.snapshot();
    let set = |d: &Desk, rating: u8, flag: i8| {
        let facts = d.read();
        let marks = facts.iter().filter(|f| !f.path.ends_with("undated.jpg")).map(|f| (f.path.clone(), Mark { rating, flag, label: String::new() })).collect();
        let zones = BTreeMap::new();
        let plan = plan::make(&facts, &Wishes { marks, ..Default::default() }, &Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc });
        d.save(&plan)
    };
    let s = set(&d, 4, 1);
    assert_eq!((s.issues.len(), s.marks), (0, 4), "{:?}", s.issues);
    for f in d.read().iter().filter(|f| !f.path.ends_with("undated.jpg")) {
        assert_eq!((f.rating, f.flag), (4, 1), "{}", f.path.display());
    }
    assert_eq!(d.tag("-XMP-xmp:Rating", "a.jpg"), "4");
    assert_eq!(d.tag("-XMP-xmpDM:Pick", "a.jpg"), "1");
    assert_eq!(d.tag("-XMP-xmpDM:Good", "b.xmp"), "True");
    assert_eq!(d.tag("-XMP-dc:Subject", "a.jpg"), "keep", "the rest stays");
    let s2 = set(&d, 0, -1);
    assert_eq!((s2.issues.len(), s2.marks), (0, 4), "{:?}", s2.issues);
    assert!(d.read().iter().filter(|f| !f.path.ends_with("undated.jpg")).all(|f| (f.rating, f.flag) == (0, -1)));
    let s3 = set(&d, 0, 0);
    assert_eq!(s3.issues.len(), 0, "{:?}", s3.issues);
    assert_eq!(d.tag("-XMP-xmpDM:Pick", "a.jpg"), "", "no flag leaves nothing behind");
    d.undo(&s3);
    d.undo(&s2);
    d.undo(&s);
    assert_eq!(d.snapshot(), before);
}

#[test]
fn title_description_and_copyright_are_written_as_lightroom_classic_does() {
    let d = Desk::new(&ALL);
    // A camera text, an old caption in IPTC that must follow, and a copyright in EXIF.
    d.exif(&["-IFD0:ImageDescription=OLYMPUS DIGITAL CAMERA", "-IPTC:Caption-Abstract=old", "-IPTC:CodedCharacterSet=UTF8", "-IFD0:Copyright=old ©", "-XMP-xmp:Rating=3"], "a.jpg");
    let facts = d.read();
    let a = facts.iter().find(|f| f.path.ends_with("a.jpg")).unwrap();
    assert_eq!((a.title.as_str(), a.description.as_str(), a.rights.as_str()), ("", "old", "old ©"));
    let before = d.snapshot();
    let set = |d: &Desk, t: &Texts| {
        let facts = d.read();
        let texts = facts.iter().filter(|f| !f.path.ends_with("undated.jpg")).map(|f| (f.path.clone(), t.clone())).collect();
        let zones = BTreeMap::new();
        let plan = plan::make(&facts, &Wishes { texts, ..Default::default() }, &Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc });
        d.save(&plan)
    };
    let new = Texts { title: "Západ slunce".into(), description: "Na Sněžce\nv zimě".into(), rights: "© 2027 Martin".into() };
    let s = set(&d, &new);
    assert_eq!((s.issues.len(), s.texts), (0, 4), "{:?}", s.issues);
    for f in d.read().iter().filter(|f| !f.path.ends_with("undated.jpg")) {
        assert_eq!((f.title.as_str(), f.description.as_str(), f.rights.as_str()), ("Západ slunce", "Na Sněžce v zimě", "© 2027 Martin"), "{}", f.path.display());
    }
    assert_eq!(d.tag("-XMP-dc:Title", "a.jpg"), "Západ slunce");
    assert_eq!(d.tag("-IPTC:Caption-Abstract", "a.jpg"), "Na Sněžce v zimě", "IPTC agrees");
    assert_eq!(d.tag("-IFD0:ImageDescription", "a.jpg"), "Na Sněžce v zimě", "the camera text is replaced");
    assert_eq!(d.tag("-IFD0:Copyright", "a.jpg"), "© 2027 Martin");
    assert_eq!(d.tag("-IPTC:ObjectName", "a.jpg"), "", "no new IPTC copies");
    assert_eq!(d.tag("-XMP-xmp:Rating", "a.jpg"), "3", "the rest stays");
    assert_eq!(d.tag("-XMP-dc:Rights", "b.xmp"), "© 2027 Martin", "raw files get a sidecar");
    // Only the copyright changes; the title stays, and clearing the description clears every copy.
    let s2 = set(&d, &Texts { description: String::new(), ..new.clone() });
    assert_eq!((s2.issues.len(), s2.texts), (0, 4), "{:?}", s2.issues);
    assert!(d.read().iter().filter(|f| !f.path.ends_with("undated.jpg")).all(|f| f.description.is_empty() && f.title == "Západ slunce"));
    assert_eq!(d.tag("-IPTC:Caption-Abstract", "a.jpg"), "");
    assert_eq!(d.tag("-IFD0:ImageDescription", "a.jpg"), "");
    let s3 = set(&d, &Texts { description: String::new(), ..new.clone() });
    assert_eq!(s3.texts, 0, "nothing new");
    d.undo(&s2);
    d.undo(&s);
    assert_eq!(d.snapshot(), before);
}

/// Lightroom Classic writes pick 0 into photos without a flag: they have none, and stars alone do not give them one.
#[test]
fn lightroom_pick_zero_is_no_flag() {
    let d = Desk::new(&ALL);
    d.exif(&["-XMP-xmpDM:Pick=0"], "a.jpg");
    d.exif(&["-XMP-xmpDM:Pick=0"], "b.xmp");
    let facts = d.read();
    let two: Vec<_> = facts.iter().filter(|f| f.path.ends_with("a.jpg") || f.path.ends_with("b.ORF")).collect();
    assert_eq!(two.len(), 2);
    for f in two {
        assert_eq!(f.flag, 0, "{}", f.path.display());
    }
    let marks = facts.iter().filter(|f| f.path.ends_with("a.jpg")).map(|f| (f.path.clone(), Mark { rating: 3, flag: f.flag, label: String::new() })).collect();
    let zones = BTreeMap::new();
    let plan = plan::make(&facts, &Wishes { marks, ..Default::default() }, &Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc });
    let s = d.save(&plan);
    assert_eq!(s.issues.len(), 0, "{:?}", s.issues);
    assert_eq!(d.tag("-XMP-xmp:Rating", "a.jpg"), "3");
    assert_eq!(d.tag("-XMP-xmpDM:Pick", "a.jpg"), "0", "stars leave Lightroom's flag as it was");
    assert!(d.read().iter().all(|f| f.flag == 0));
}

/// A sidecar as Lightroom Classic 13.2+ writes it with "Automatically write changes into XMP".
fn lightroom_sidecar(attrs: &str) -> String {
    format!(
        r#"<?xpacket begin="﻿" id="W5M0MpCehiHzreSzNTczkc9d"?>
<x:xmpmeta xmlns:x="adobe:ns:meta/" x:xmptk="Adobe XMP Core 7.0-c000 1.000000, 0000/00/00-00:00:00        ">
 <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
  <rdf:Description rdf:about=""
    xmlns:xmp="http://ns.adobe.com/xap/1.0/"
    xmlns:xmpDM="http://ns.adobe.com/xmp/1.0/DynamicMedia/"
    xmlns:dc="http://purl.org/dc/elements/1.1/"
    xmlns:lr="http://ns.adobe.com/lightroom/1.0/"
    xmlns:crs="http://ns.adobe.com/camera-raw-settings/1.0/"
   xmp:ModifyDate="2026-07-20T18:02:11+02:00"
   xmp:MetadataDate="2026-07-20T18:02:11+02:00"
   {attrs}
   crs:Version="16.5"
   crs:ProcessVersion="15.4"
   crs:WhiteBalance="As Shot"
   crs:Exposure2012="+0.35"
   crs:Shadows2012="+22"
   crs:HasSettings="True">
   <dc:subject>
    <rdf:Bag>
     <rdf:li>Jan</rdf:li>
    </rdf:Bag>
   </dc:subject>
   <lr:hierarchicalSubject>
    <rdf:Bag>
     <rdf:li>Rodina|Jan</rdf:li>
    </rdf:Bag>
   </lr:hierarchicalSubject>
  </rdf:Description>
 </rdf:RDF>
</x:xmpmeta>
<?xpacket end="w"?>"#
    )
}

/// Every tag of a file with its value, without the ones about the file itself.
fn all_tags(d: &Desk, name: &str) -> BTreeMap<String, String> {
    let p = d.path(name);
    let out = d.tool.run(&["-charset", "filename=utf8", "-j", "-G1", "-a", "-n", p.to_str().unwrap()], None).unwrap();
    let v: serde_json::Value = serde_json::from_slice(&out.stdout).unwrap();
    v[0].as_object()
        .unwrap()
        .iter()
        .filter(|(k, _)| !(k.starts_with("System:") || k.starts_with("ExifTool:") || k.starts_with("File:") || *k == "SourceFile"))
        .map(|(k, v)| (k.clone(), v.to_string()))
        .collect()
}

/// What differs between two dumps: tag → (before, after).
fn changed(a: &BTreeMap<String, String>, b: &BTreeMap<String, String>) -> BTreeMap<String, (String, String)> {
    let keys: std::collections::BTreeSet<_> = a.keys().chain(b.keys()).collect();
    keys.into_iter()
        .filter(|k| a.get(*k) != b.get(*k))
        .map(|k| (k.clone(), (a.get(k).cloned().unwrap_or_default(), b.get(k).cloned().unwrap_or_default())))
        .collect()
}

/// Stars, flags and labels as Lightroom Classic writes them are read as Lightroom shows them, and one change
/// in PhotoTools writes that change alone: the develop settings, keywords and the rest of the sidecar stay.
#[test]
fn lightroom_sidecars_read_right_and_only_the_change_is_written() {
    // (what Lightroom wrote, what Lightroom shows: stars, flag, label)
    let cases: [(&str, (u8, i8, &str)); 7] = [
        (r#"xmp:Rating="0" xmpDM:pick="0""#, (0, 0, "")),
        (r#"xmp:Rating="3" xmp:Label="Red" xmpDM:pick="0""#, (3, 0, "Red")),
        (r#"xmp:Rating="5" xmpDM:pick="1" xmpDM:good="true""#, (5, 1, "")),
        (r#"xmp:Rating="2" xmp:Label="Blue" xmpDM:pick="-1" xmpDM:good="false""#, (2, -1, "Blue")),
        // Lightroom before 13.2 wrote no flags at all.
        (r#"xmp:Rating="4" xmp:Label="Green""#, (4, 0, "Green")),
        // Bridge rejects with -1 stars.
        (r#"xmp:Rating="-1""#, (0, -1, "")),
        (r#"xmp:Label="Yellow""#, (0, 0, "Yellow")),
    ];
    // (the change, the tags it may change)
    type Change = fn(&mut Mark);
    let changes: [(&str, Change, &[&str]); 5] = [
        ("stars", |m| m.rating = if m.rating == 4 { 1 } else { 4 }, &["XMP-xmp:Rating"]),
        ("label", |m| m.label = if m.label == "Purple" { "Red".into() } else { "Purple".into() }, &["XMP-xmp:Label"]),
        ("pick", |m| m.flag = if m.flag == 1 { 0 } else { 1 }, &["XMP-xmpDM:Pick", "XMP-xmpDM:Good", "XMP-xmp:Rating"]),
        ("reject", |m| m.flag = if m.flag == -1 { 0 } else { -1 }, &["XMP-xmpDM:Pick", "XMP-xmpDM:Good", "XMP-xmp:Rating"]),
        ("nothing", |_| {}, &[]),
    ];
    let allowed_always = ["XMP-xmp:MetadataDate", "XMP-x:XMPToolkit"];
    for (attrs, want) in cases {
        for (what, change, may) in changes {
            let d = Desk::new(&[("tiny.orf", "b.ORF"), ("tiny.jpg", "a.jpg")]);
            std::fs::write(d.path("b.xmp"), lightroom_sidecar(attrs)).unwrap();
            // The same in a JPG, as Lightroom saves it into the file. ExifTool reads % in the name of a source
            // as a format code, so the copy comes from outside the folder.
            let source = d.photos.parent().unwrap().join("lightroom.xmp");
            std::fs::write(&source, lightroom_sidecar(attrs)).unwrap();
            d.exif(&["-tagsFromFile", source.to_str().unwrap(), "-XMP:all"], "a.jpg");
            assert!(!all_tags(&d, "a.jpg").is_empty() && all_tags(&d, "a.jpg").contains_key("XMP-crs:Version"));
            let raw_before = std::fs::read(d.path("b.ORF")).unwrap();
            let before = [all_tags(&d, "b.xmp"), all_tags(&d, "a.jpg")];
            let facts = d.read();
            let mut marks = HashMap::new();
            for f in &facts {
                assert_eq!((f.rating, f.flag, f.label.as_str()), want, "{attrs}: {}", f.path.display());
                let mut m = Mark { rating: f.rating, flag: f.flag, label: f.label.clone() };
                change(&mut m);
                marks.insert(f.path.clone(), m);
            }
            let zones = BTreeMap::new();
            let wished = marks.clone();
            let plan = plan::make(&facts, &Wishes { marks, ..Default::default() }, &Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc });
            let s = d.save(&plan);
            assert!(s.issues.is_empty(), "{attrs} {what}: {:?}", s.issues);
            assert_eq!(std::fs::read(d.path("b.ORF")).unwrap(), raw_before, "the raw file is never written");
            for (i, name) in ["b.xmp", "a.jpg"].iter().enumerate() {
                let diff = changed(&before[i], &all_tags(&d, name));
                for k in diff.keys() {
                    // Stars replace the -1 of Bridge, so its rejection moves into the flag.
                    let bridge = what == "stars" && attrs.contains(r#"Rating="-1""#) && k.starts_with("XMP-xmpDM:");
                    assert!(may.contains(&k.as_str()) || allowed_always.contains(&k.as_str()) || bridge, "{attrs} {what} {name}: {k} changed: {diff:?}");
                }
                if what == "nothing" {
                    assert!(diff.is_empty(), "{attrs} {name}: {diff:?}");
                }
            }
            // And it reads back as what was wished.
            for f in d.read() {
                let w = &wished[&f.path];
                assert_eq!((f.rating, f.flag, f.label.as_str()), (w.rating, w.flag, w.label.as_str()), "{attrs} {what}: {}", f.path.display());
            }
        }
    }
}

/// What Martin's Olympus and iPhone give: raw with a sidecar, HEIC and DNG with everything in the file.
#[test]
fn olympus_and_iphone_files() {
    let d = Desk::new(&[("tiny.orf", "P1.ORF"), ("tiny.jpg", "P1.JPG"), ("tiny.heic", "IMG_1.HEIC"), ("tiny.heic", "IMG_2.heif"), ("tiny.dng", "IMG_3.DNG")]);
    // Some phones leave the zone out; the other copy keeps its own.
    d.exif(&["-ExifIFD:OffsetTimeOriginal="], "IMG_1.HEIC");
    let before = d.snapshot();
    let facts = d.read();
    let heic = facts.iter().find(|f| f.path.ends_with("IMG_2.heif")).unwrap();
    assert_eq!((heic.camera.as_deref(), heic.iso, heic.offset.as_deref()), (Some("Apple iPhone 17 Pro"), Some(64), Some("+02:00")));
    assert_eq!(facts.iter().find(|f| f.path.ends_with("IMG_3.DNG")).unwrap().camera.as_deref(), Some("Apple iPhone 17 Pro"));

    let mut wishes = Wishes { add_zones: true, ..Default::default() };
    for f in &facts {
        wishes.positions.insert(f.path.clone(), Some(PRAGUE));
        wishes.keywords.insert(f.path.clone(), vec!["Cesty|Praha".into()]);
        wishes.marks.insert(f.path.clone(), Mark { rating: 3, flag: 1, label: "Red".into() });
    }
    let zones = BTreeMap::new();
    let plan = plan::make(&facts, &wishes, &Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc });
    let s = d.save(&plan);
    assert_eq!(s.issues, []);
    assert_eq!(s.saved.len(), 5);
    let after = d.snapshot();
    assert_eq!(after["P1.ORF"], before["P1.ORF"], "the raw file is never written");
    assert!(after.contains_key("P1.xmp"));
    assert_eq!(d.tag("-ExifIFD:OffsetTimeOriginal", "IMG_1.HEIC"), "+02:00");
    assert_eq!(d.tag("-XMP-xmp:Label", "IMG_3.DNG"), "Red");
    assert_eq!(d.tag("-XMP-lr:HierarchicalSubject", "IMG_2.heif"), "Cesty|Praha");
    for f in d.read() {
        let name = f.path.file_name().unwrap().to_string_lossy().to_string();
        assert!(f.point.unwrap().same(&PRAGUE), "{name}");
        assert_eq!((f.rating, f.flag, f.label.as_str(), f.keywords.clone()), (3, 1, "Red", vec!["Cesty|Praha".to_string()]), "{name}");
        assert!(f.offset.is_some(), "{name}");
    }
    // The picture of the HEIC still opens, where a decoder is at hand.
    if let Ok(out) = std::process::Command::new("heif-convert").arg(d.path("IMG_1.HEIC")).arg(d._temp.path().join("check.png")).output() {
        assert!(out.status.success(), "{}", String::from_utf8_lossy(&out.stderr));
    }
    let again = plan::make(&d.read(), &wishes, &Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc });
    assert!(again.files.iter().all(|f| !f.writes()), "nothing left to write: {:?}", again.files.iter().filter(|f| f.writes()).map(|f| f.args()).collect::<Vec<_>>());
    d.undo(&s);
    assert_eq!(d.snapshot(), before);
}

#[test]
fn strange_names() {
    let mut names = vec!["100% d %f.jpg", "-dash.jpg", "#hash.jpg", "Žluťoučký kůň 写真 🐎.jpg", " space .jpg", "a'b $x & (1);.jpg", "@.jpg", "~.jpg"];
    if cfg!(not(windows)) {
        names.extend(["quote\".jpg", "back\\slash.jpg", "star*?.jpg"]);
    }
    let d = Desk::new(&names.iter().map(|n| ("tiny.jpg", *n)).collect::<Vec<_>>());
    let before = d.snapshot();
    let s = d.save(&d.plan(&[("*", Some(PRAGUE))]));
    assert_eq!(s.issues, []);
    assert_eq!(s.saved.len(), names.len());
    assert_eq!(d.snapshot().keys().collect::<Vec<_>>(), before.keys().collect::<Vec<_>>());
    d.undo(&s);
    assert_eq!(d.snapshot(), before);
}

#[test]
fn a_sidecar_keeps_the_work_of_photo_editors() {
    let d = Desk::new(&[("tiny.orf", "a.orf")]);
    let xmp = r#"<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
<rdf:Description rdf:about="" xmlns:crs="http://ns.adobe.com/camera-raw-settings/1.0/" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmp:Rating="4" crs:Exposure2012="+0.85" crs:Contrast2012="12">
<crs:ToneCurvePV2012><rdf:Seq><rdf:li>0, 0</rdf:li><rdf:li>64, 50</rdf:li></rdf:Seq></crs:ToneCurvePV2012></rdf:Description></rdf:RDF></x:xmpmeta>"#;
    std::fs::write(d.path("a.xmp"), xmp).unwrap();
    let before = d.snapshot();
    let s = d.save(&d.plan(&[("*", Some(PRAGUE))]));
    assert_eq!((s.issues.len(), s.saved.len()), (0, 1));
    for (tag, want) in [("-XMP:Rating", "4"), ("-XMP-crs:Exposure2012", "+0.85"), ("-XMP-crs:ToneCurvePV2012", "0, 0, 64, 50")] {
        assert_eq!(d.tag(tag, "a.xmp").trim_start_matches('+'), want.trim_start_matches('+'));
    }
    d.undo(&s);
    assert_eq!(d.snapshot(), before);
}

#[test]
fn a_file_changed_in_the_meantime_is_left_alone() {
    let d = Desk::new(&[("tiny.jpg", "a.jpg"), ("tiny.jpg", "b.jpg"), ("tiny.orf", "c.orf"), ("tiny.jpg", "d.jpg")]);
    let plan = d.plan(&[]);
    std::fs::write(d.path("a.jpg"), "edited elsewhere").unwrap();
    std::fs::write(d.path("c.xmp"), "a new sidecar").unwrap();
    std::fs::remove_file(d.path("d.jpg")).unwrap();
    let s = d.save(&plan);
    assert_eq!(s.saved, [d.path("b.jpg")]);
    let codes: Vec<_> = s.issues.iter().map(|i| i.problem.clone()).collect();
    assert_eq!(codes, [Problem::Changed, Problem::Changed, Problem::Missing]);
    assert_eq!(std::fs::read(d.path("a.jpg")).unwrap(), b"edited elsewhere");
    assert_eq!(std::fs::read(d.path("c.xmp")).unwrap(), b"a new sidecar");
}

#[test]
fn undo_respects_later_changes() {
    let d = Desk::new(&[("tiny.jpg", "a.jpg"), ("tiny.jpg", "b.jpg"), ("tiny.orf", "c.orf")]);
    let original = std::fs::read(d.path("b.jpg")).unwrap();
    let s = d.save(&d.plan(&[]));
    std::fs::write(d.path("a.jpg"), "edited later").unwrap();
    assert_eq!(d.undo(&s), Problem::ChangedSince);
    assert_eq!(std::fs::read(d.path("a.jpg")).unwrap(), b"edited later");
    assert_eq!(std::fs::read(d.path("b.jpg")).unwrap(), original);
    assert!(!d.path("c.xmp").exists());
    // The original that did not go back is still there.
    assert_eq!(d.backups.sets()[0].files, 1);
    let kept = d.backup_dir.join(&d.backups.sets()[0].id);
    assert!(std::fs::read_dir(kept).unwrap().any(|e| std::fs::read(e.unwrap().path()).unwrap() == original));
}

#[test]
fn damaged_and_foreign_files() {
    let d = Desk::new(&[("tiny.jpg", "good.jpg"), ("tiny.mp4", "photo.jpg")]);
    let whole = std::fs::read(data("tiny.jpg")).unwrap();
    std::fs::write(d.path("cut.jpg"), &whole[..whole.len() / 3]).unwrap();
    std::fs::write(d.path("empty.jpg"), "").unwrap();
    std::fs::write(d.path("text.jpg"), "hello").unwrap();
    let before = d.snapshot();
    let s = d.save(&d.plan(&[("*", Some(PRAGUE))]));
    assert!(s.saved.contains(&d.path("good.jpg")));
    let after = d.snapshot();
    for (name, old) in &before {
        if !s.saved.contains(&d.path(name)) {
            assert_eq!(&after[name], old, "{name}");
        }
    }
    assert_eq!(after.len(), before.len());
    d.undo(&s);
    assert_eq!(d.snapshot(), before);
}

#[test]
fn cancelling_and_a_missing_exiftool() {
    let d = Desk::new(&ALL);
    let before = d.snapshot();
    let plan = d.plan(&[]);
    d.tool.cancel.store(true, Relaxed);
    let s = d.save(&plan);
    assert!(s.cancelled && s.saved.is_empty() && s.backup.is_none());
    let nothing = ExifTool::new(d.path("no exiftool"));
    let e = save::run(&nothing, &plan.files, &d.backups, &Options { keep_time: true, ..Default::default() }, &|_, _| {}).unwrap_err();
    assert!(matches!(e, Error::ExifToolMissing { .. }));
    assert_eq!(d.snapshot(), before);
    assert!(d.backups.sets().is_empty());
}

/// An ExifTool that does its work and then spoils it.
#[cfg(unix)]
fn saboteur(d: &Desk, damage: &str) -> ExifTool {
    use std::os::unix::fs::PermissionsExt;
    let path = d.photos.parent().unwrap().join("saboteur.sh");
    let script = format!(
        "#!/bin/sh\n'{}' \"$@\"\nif grep -qx -e -execute \"$4\"; then for f in '~phototools-'*; do {damage}; done; fi\n",
        d.tool.path.display()
    );
    std::fs::write(&path, script).unwrap();
    std::fs::set_permissions(&path, std::fs::Permissions::from_mode(0o755)).unwrap();
    ExifTool::new(path)
}

#[cfg(unix)]
#[test]
fn a_spoiled_copy_never_replaces_the_photo() {
    let et = exiftool().path.display().to_string();
    let damages = [
        ("truncated", "truncate -s -7 \"$f\"".to_string()),
        ("emptied", ": > \"$f\"".to_string()),
        ("lost", "rm \"$f\"".to_string()),
        ("one byte of the picture", "printf 'X' | dd of=\"$f\" bs=1 seek=$(($(stat -c %s \"$f\" 2>/dev/null || stat -f %z \"$f\") - 4)) conv=notrunc 2>/dev/null".to_string()),
        ("another tag lost", format!("'{et}' -q -overwrite_original -DateTimeOriginal= -Make= \"$f\"")),
        ("another tag changed", format!("'{et}' -q -overwrite_original -XMP:Title=x \"$f\"")),
        ("wrong zone", format!("'{et}' -q -overwrite_original -OffsetTimeOriginal=+07:00 -Keys:CreationDate='2020:01:01 00:00:00+07:00' \"$f\"")),
    ];
    for (what, damage) in damages {
        let d = Desk::new(&[("tiny.jpg", "a.jpg"), ("tiny.mp4", "b.mp4")]);
        let before = d.snapshot();
        let tool = saboteur(&d, &damage);
        let s = save::run(&tool, &d.plan(&[]).files, &d.backups, &Options { keep_time: true, ..Default::default() }, &|_, _| {}).unwrap();
        assert_eq!((s.saved.len(), s.issues.len()), (0, 2), "{what}: {:?}", s);
        assert_eq!(d.snapshot(), before, "{what}");
        assert!(d.backups.sets().is_empty(), "{what}");
    }
}

#[cfg(unix)]
#[test]
fn write_protection_is_respected() {
    use std::os::unix::fs::PermissionsExt;
    let d = Desk::new(&[("tiny.jpg", "a.jpg"), ("tiny.jpg", "b.jpg")]);
    std::fs::set_permissions(d.path("a.jpg"), std::fs::Permissions::from_mode(0o444)).unwrap();
    std::fs::set_permissions(d.path("b.jpg"), std::fs::Permissions::from_mode(0o640)).unwrap();
    let s = d.save(&d.plan(&[]));
    assert_eq!(s.issues[0].problem, Problem::ReadOnlyFile);
    assert_eq!(s.saved, [d.path("b.jpg")]);
    assert_eq!(std::fs::metadata(d.path("b.jpg")).unwrap().permissions().mode() & 0o777, 0o640);
}

#[test]
fn a_save_that_cannot_make_backups_changes_nothing() {
    let d = Desk::new(&[("tiny.jpg", "a.jpg")]);
    let before = d.snapshot();
    std::fs::write(&d.backup_dir, "a file where the folder should be").unwrap();
    let s = d.save(&d.plan(&[]));
    assert!(matches!(s.issues[0].problem, Problem::Failed { .. }) && s.saved.is_empty());
    assert_eq!(d.snapshot(), before);
}

/// One folder, one zone, a whole year: +01:00 in winter and +02:00 in summer, for each kind of file alike.
#[test]
fn seasons() {
    // Written out by hand. Summer time in Prague lasted from March 29 to October 25, 2026.
    let local = [
        ("2026:01:15 12:00:00", "+01:00"),
        ("2026:02:15 12:00:00", "+01:00"),
        ("2026:03:28 23:59:59", "+01:00"),
        ("2026:03:29 01:59:59", "+01:00"),
        ("2026:03:29 03:00:00", "+02:00"),
        ("2026:04:15 12:00:00", "+02:00"),
        ("2026:07:15 12:00:00", "+02:00"),
        ("2026:10:25 01:59:59", "+02:00"),
        ("2026:10:25 03:00:00", "+01:00"),
        ("2026:12:26 12:00:00", "+01:00"),
    ];
    // Videos keep UTC; the change of clocks is at 1:00 UTC.
    let videos = [
        ("2026:01:15 11:00:00", "2026:01:15 12:00:00+01:00"),
        ("2026:03:29 00:59:59", "2026:03:29 01:59:59+01:00"),
        ("2026:03:29 01:00:00", "2026:03:29 03:00:00+02:00"),
        ("2026:07:15 10:00:00", "2026:07:15 12:00:00+02:00"),
        ("2026:10:25 00:59:59", "2026:10:25 02:59:59+02:00"),
        ("2026:10:25 01:00:00", "2026:10:25 02:00:00+01:00"),
        ("2026:12:26 11:00:00", "2026:12:26 12:00:00+01:00"),
    ];
    let d = Desk::new(&[]);
    for (i, (t, _)) in local.iter().enumerate() {
        for (from, name) in [("tiny.jpg", format!("p{i}.jpg")), ("tiny.orf", format!("r{i}.orf"))] {
            std::fs::copy(data(from), d.path(&name)).unwrap();
            d.exif(&[&format!("-EXIF:DateTimeOriginal={t}")], &name);
        }
    }
    for (i, (t, _)) in videos.iter().enumerate() {
        std::fs::copy(data("tiny.mp4"), d.path(&format!("v{i}.mp4"))).unwrap();
        d.exif(&[&format!("-QuickTime:CreateDate={t}")], &format!("v{i}.mp4"));
    }
    let s = d.save(&d.plan(&[]));
    assert_eq!((s.issues.len(), s.zones), (0, 2 * local.len() + videos.len()));
    for (i, (t, offset)) in local.iter().enumerate() {
        assert_eq!(d.tag("-ExifIFD:OffsetTimeOriginal", &format!("p{i}.jpg")), *offset, "{t}");
        assert_eq!(d.tag("-ExifIFD:DateTimeOriginal", &format!("p{i}.jpg")), *t, "the clock of the photo stays");
        assert_eq!(d.tag("-XMP-exif:DateTimeOriginal", &format!("r{i}.xmp")), format!("{t}{offset}"));
    }
    for (i, (t, want)) in videos.iter().enumerate() {
        assert_eq!(d.tag("-Keys:CreationDate", &format!("v{i}.mp4")), *want, "{t} UTC");
    }
}

/// Saves photos in a folder and gets killed by the test below.
#[test]
fn killed_child() {
    let Some(root) = std::env::var_os("PHOTOTOOLS_KILL").map(PathBuf::from) else { return };
    let tool = exiftool();
    let files: Vec<PathBuf> = folder::list(&root.join("photos"), false).unwrap().items.into_iter().flat_map(|i| i.files).collect();
    let facts = facts::read(&tool, None, &files, &|_| {}).unwrap();
    let zones = BTreeMap::new();
    let plan = plan::make(&facts, &Wishes { add_zones: true, ..Default::default() }, &Rules { zones: &zones, default_zone: "Europe/Prague", twice: TwiceHour::Skip, video: VideoTime::Utc });
    std::fs::write(root.join("started"), "").unwrap();
    save::run(&tool, &plan.files, &Backups::new(root.join("backups")), &Options { keep_time: true, ..Default::default() }, &|_, _| {}).unwrap();
}

#[test]
fn killing_the_program_harms_nothing() {
    let original = std::fs::read(data("tiny.jpg")).unwrap();
    let raw = std::fs::read(data("tiny.orf")).unwrap();
    let partly = std::sync::atomic::AtomicUsize::new(0);
    let round = &|round: usize| {
        let temp = tempfile::tempdir().unwrap();
        let photos = temp.path().join("photos");
        std::fs::create_dir(&photos).unwrap();
        for i in 0..45 {
            std::fs::write(photos.join(format!("{i:03}.jpg")), &original).unwrap();
            std::fs::write(photos.join(format!("{i:03}r.orf")), &raw).unwrap();
        }
        let mut child = std::process::Command::new(std::env::current_exe().unwrap())
            .args(["--exact", "killed_child", "--test-threads=1"])
            .env("PHOTOTOOLS_KILL", temp.path())
            .stdout(std::process::Stdio::null())
            .stderr(std::process::Stdio::null())
            .spawn()
            .unwrap();
        // Different moments of the work, from the first copies to the last ones.
        let changed = || std::fs::read_dir(&photos).unwrap().flatten().filter(|e| e.path().extension().is_some_and(|x| x == "xmp")).count();
        let until = std::time::Instant::now() + std::time::Duration::from_secs(60);
        while child.try_wait().unwrap().is_none() && std::time::Instant::now() < until {
            if round > 0 && changed() >= round * 9 || round == 0 && temp.path().join("started").exists() {
                break;
            }
            std::thread::sleep(std::time::Duration::from_millis(1));
        }
        let _ = child.kill();
        child.wait().unwrap();

        let tool = exiftool();
        let mut new = 0;
        for i in 0..45 {
            let p = photos.join(format!("{i:03}.jpg"));
            assert_eq!(std::fs::read(photos.join(format!("{i:03}r.orf"))).unwrap(), raw);
            if std::fs::read(&p).unwrap() != original {
                new += 1;
                let f = &facts::read(&tool, None, &[p], &|_| {}).unwrap()[0];
                assert_eq!((f.offset.as_deref(), &f.error), (Some("+02:00"), &None), "neither old nor new");
            }
        }
        partly.fetch_add((new > 0 && new < 45) as usize, Relaxed);
        let backups = Backups::new(temp.path().join("backups"));
        for s in backups.sets() {
            assert_eq!(backups.undo(&s.id, &|_, _| {}).unwrap().issues, []);
        }
        for e in std::fs::read_dir(&photos).unwrap().flatten() {
            let (name, d) = (e.file_name().into_string().unwrap(), std::fs::read(e.path()).unwrap());
            assert!(d == original && name.ends_with(".jpg") || d == raw || name.starts_with(save::TEMP_PREFIX), "{name}");
        }
    };
    std::thread::scope(|s| {
        for r in 0..5 {
            s.spawn(move || round(r));
        }
    });
    let partly = partly.into_inner();
    assert!(partly >= 2, "the program was hardly killed in the middle ({partly})");
}

/// Photos of real cameras. Any of them may be refused, none may be harmed.
#[test]
fn samples_of_many_cameras() {
    let Some(from) = std::env::var_os("PHOTOTOOLS_SAMPLES") else {
        assert!(std::env::var_os("CI").is_none(), "PHOTOTOOLS_SAMPLES is not set");
        eprintln!("SKIPPED: set PHOTOTOOLS_SAMPLES to a folder with photos of many cameras");
        return;
    };
    let d = Desk::new(&[]);
    let mut n = 0;
    for e in std::fs::read_dir(from).unwrap().flatten() {
        if folder::kind(&e.path()).is_some() && e.path().is_file() {
            std::fs::copy(e.path(), d.photos.join(e.file_name())).unwrap();
            n += 1;
        }
    }
    let before = d.snapshot();
    let plan = d.plan(&[("*", Some(SANTIAGO))]);
    let s = d.save(&plan);
    let after = d.snapshot();
    for f in plan.files.iter().filter(|f| f.sidecar.is_some()) {
        let name = f.path.file_name().unwrap().to_str().unwrap();
        assert_eq!(after[name], before[name], "raw file {name}");
    }
    for p in &s.saved {
        let name = p.file_name().unwrap().to_str().unwrap();
        // The same picture by another decoder than the one used for the check.
        let pixels = |b: &[u8]| image::load_from_memory(b).ok().map(|i| i.into_rgb8());
        assert!(pixels(&before[name].0) == pixels(&after[name].0), "{name}");
    }
    let refused: Vec<_> = s.issues.iter().map(|i| format!("{}: {:?}", i.path.file_name().unwrap().to_string_lossy(), i.problem)).collect();
    println!("{n} files, {} saved, refused:\n{}", s.saved.len(), refused.join("\n"));
    let again = d.read();
    for f in again.iter().filter(|f| s.saved.contains(&f.path)) {
        assert!(f.point.unwrap().same(&SANTIAGO), "{:?}", f);
        let was = plan.files.iter().find(|p| p.path == f.path).unwrap();
        if let ZoneChange::Has { offset, .. } = &was.zone {
            assert_eq!(f.offset.as_ref(), Some(offset));
        }
    }
    // The AFCP trailer of FotoStation says where it lies in the file, so it changes with every other change.
    let afcp = |name: &str| before[name].0.windows(4).any(|w| w == b"AXS!" || w == b"AXS*");
    for i in &s.issues {
        let name = i.path.file_name().unwrap().to_str().unwrap();
        assert!(matches!(i.problem, save::Problem::Refused { .. }) || afcp(name), "a sound copy was turned down: {name}");
    }
    assert!(s.saved.len() * 10 >= n * 8, "too many were refused");
    d.undo(&s);
    assert_eq!(d.snapshot(), before);
}

#[test]
fn the_library_only_reads() {
    let d = Desk::new(&ALL);
    let sub = d.path("Řím");
    std::fs::create_dir(&sub).unwrap();
    std::fs::copy(data("tiny.jpg"), sub.join("r.jpg")).unwrap();
    std::fs::copy(data("tiny.orf"), sub.join("r.orf")).unwrap();
    d.save(&d.plan(&[("a.jpg", Some(PRAGUE))]));
    let files = |dir: &Path| -> BTreeMap<PathBuf, Vec<u8>> {
        std::fs::read_dir(dir).unwrap().map(|e| e.unwrap().path()).filter(|p| p.is_file()).map(|p| (p.clone(), std::fs::read(p).unwrap())).collect()
    };
    let before = (files(&d.photos), files(&sub));
    let index = d.backup_dir.join("library.json");
    // One root inside the other: nothing counts twice.
    let roots = [d.photos.clone(), sub.clone()];
    let mut l = Library::load(&index);
    let s = l.scan(&d.tool, Some(&d.cache), &roots, &|_, _| {}).unwrap();
    assert_eq!((s.photos, s.read, s.missing.len(), s.cancelled), (6, 7, 0, false));
    let o = l.overview(&roots);
    let sum: Vec<_> = o.folders.iter().map(|f| (f.photos, f.position, f.zone, f.date)).collect();
    assert_eq!(sum, [(5, 4, 0, 1), (1, 1, 0, 0)], "{:?}", o.folders);
    assert_eq!(o.points.iter().map(|p| p.3.as_str()).collect::<Vec<_>>(), ["a.jpg"]);

    // Photos of the library tell positions of others that were taken at the same time.
    let near = photo_core::nearby::suggest(&d.read(), |_| "2026-07-15T10:00:30Z".parse().ok(), &l.witnesses(&roots), 5);
    assert!(near.len() == 6 && near.iter().all(|s| s.from == "a.jpg" && s.point.same(&PRAGUE) && s.seconds == 30), "{near:?}");
    assert!(l.witnesses(&[sub.clone()]).is_empty(), "only photos of the given folders tell positions");

    // The map of one folder reads only that folder and forgets nothing about the others.
    let only = [sub.clone()];
    let s = l.scan(&d.tool, Some(&d.cache), &only, &|_, _| {}).unwrap();
    assert_eq!((s.photos, s.read), (1, 0));
    assert_eq!(l.overview(&only).folders.len(), 1);
    assert_eq!(l.overview(&roots).points.len(), 1, "the other folders are still known");

    // The next time only what changed is read.
    let mut l = Library::load(&index);
    assert_eq!(l.scan(&d.tool, Some(&d.cache), &roots, &|_, _| {}).unwrap().read, 0);
    d.exif(&["-Artist=Somebody"], "undated.jpg");
    std::fs::remove_file(d.path("a.jpg")).unwrap();
    let s = l.scan(&d.tool, Some(&d.cache), &roots, &|_, _| {}).unwrap();
    assert_eq!((s.photos, s.read), (5, 1));
    assert!(l.overview(&roots).points.is_empty());

    // A disk that is not connected does not empty the library, and a cancelled scan keeps what is known.
    let moved = d.photos.with_file_name("away");
    std::fs::rename(&d.photos, &moved).unwrap();
    let s = l.scan(&d.tool, Some(&d.cache), &roots, &|_, _| {}).unwrap();
    assert_eq!((s.missing.len(), s.photos, s.read), (2, 5, 0));
    std::fs::rename(&moved, &d.photos).unwrap();
    let tool = exiftool();
    tool.cancel.store(true, Relaxed);
    assert!(l.scan(&tool, None, &roots, &|_, _| {}).unwrap().cancelled);
    assert_eq!(l.overview(&roots).folders.len(), 2);

    let after = (files(&d.photos), files(&sub));
    assert_eq!(after.1, before.1);
    for (p, data) in &after.0 {
        assert!(p.ends_with("undated.jpg") || before.0[p] == *data, "{}", p.display());
    }
    std::fs::write(&index, "{ broken").unwrap();
    assert!(!Library::load(&index).has());
}

#[test]
fn kept_answers_are_the_same_and_notice_changes() {
    let d = Desk::new(&[("tiny.jpg", "a.jpg"), ("tiny.orf", "b.orf"), ("tiny.mp4", "c.mp4"), ("tiny.mov", "d.mov"), ("tiny.jpg", "e.jpg")]);
    d.exif(&["-XMP:Subject=Dovolená", "-XMP:Rating=3", "-GPSLatitude=50.1", "-GPSLatitudeRef=N", "-GPSLongitude=14.4", "-GPSLongitudeRef=E"], "e.jpg");
    std::fs::write(d.path("b.xmp"), r#"<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
<rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmp:Rating="2"/></rdf:RDF></x:xmpmeta>"#).unwrap();
    let files: Vec<PathBuf> = folder::list(&d.photos, false).unwrap().items.into_iter().flat_map(|i| i.files).collect();
    let plain = facts::read(&d.tool, None, &files, &|_| {}).unwrap();
    let first = d.read();
    // The second time nothing is read: ExifTool is not even there.
    let gone = ExifTool::new(d.photos.join("no-exiftool"));
    let kept = facts::read(&gone, Some(&d.cache), &files, &|_| {}).unwrap();
    assert_eq!(plain, first);
    assert_eq!(plain, kept);
    assert!(kept.iter().any(|f| f.rating == 2 && f.path.ends_with("b.orf")));
    assert!(kept.iter().all(Facts::unchanged), "a kept answer can be saved");

    // Lightroom changes the sidecar; a photo is edited; the next reading notices both.
    std::thread::sleep(std::time::Duration::from_millis(20));
    std::fs::write(d.path("b.xmp"), std::fs::read_to_string(d.path("b.xmp")).unwrap().replace("xmp:Rating=\"2\"", "xmp:Rating=\"5\"")).unwrap();
    d.exif(&["-XMP:Rating=1"], "e.jpg");
    assert!(matches!(facts::read(&gone, Some(&d.cache), &files, &|_| {}), Err(Error::ExifToolMissing { .. })));
    let again = d.read();
    let stars = |name: &str| again.iter().find(|f| f.path.ends_with(name)).unwrap().rating;
    assert_eq!((stars("b.orf"), stars("e.jpg")), (5, 1));
    let s = d.save(&d.plan(&[("*", Some(PRAGUE))]));
    assert!(s.issues.is_empty(), "{:?}", s.issues);
    assert!(d.read().iter().filter(|f| f.kind != Some(folder::Kind::VideoReadOnly)).all(|f| f.point.is_some_and(|p| p.same(&PRAGUE))));
}

#[test]
fn the_archive_counts_gaps_and_keywords() {
    let d = Desk::new(&[("tiny.jpg", "a.jpg"), ("tiny.jpg", "b.jpg"), ("tiny.orf", "c.orf")]);
    let sub = d.path("2019-07");
    std::fs::create_dir(&sub).unwrap();
    std::fs::copy(data("tiny.jpg"), sub.join("r.jpg")).unwrap();
    d.exif(&["-XMP:HierarchicalSubject=Rodina|Děti", "-XMP:Subject=Rodina", "-XMP:Subject=Děti"], "a.jpg");
    d.exif(&["-XMP:HierarchicalSubject=rodina|děti"], "2019-07/r.jpg");
    d.exif(&["-XMP:Subject=Hory"], "b.jpg");
    let mut l = Library::load(&d.backup_dir.join("library.json"));
    l.scan(&d.tool, Some(&d.cache), &[d.photos.clone()], &|_, _| {}).unwrap();
    let a = l.archive(&[d.photos.clone()]);
    let words: Vec<_> = a.keywords.iter().map(|k| (k.keyword.to_lowercase(), k.photos, k.root == d.photos)).collect();
    assert_eq!(words, [("hory".into(), 1, true), ("rodina|děti".into(), 2, true)]);
    assert_eq!(a.folders.iter().map(|f| (f.path.clone(), f.photos)).collect::<Vec<_>>(), [(d.photos.clone(), 3), (sub.clone(), 1)]);
    // The nearest root of the archive is the one that holds them.
    assert!(l.archive(&[d.photos.clone(), sub.clone()]).keywords.iter().any(|k| k.keyword.to_lowercase() == "rodina|děti" && k.root == d.photos));
    assert!(l.archive(&[sub.clone()]).keywords.iter().all(|k| k.root == sub && k.photos == 1));
}

#[test]
fn the_archive_counts_what_the_check_watches() {
    let d = Desk::new(&[("tiny.jpg", "a.jpg"), ("tiny.jpg", "b.jpg"), ("tiny.jpg", "c.jpg")]);
    d.exif(&["-XMP-dc:Rights=© Jan", "-XMP-dc:Creator=Jan", "-XMP-dc:Title=Sněžka", "-XMP:Rating=3", "-XMP:Subject=Hory"], "a.jpg");
    d.exif(&["-XMP-dc:Description=Chata", "-XMP-xmpDM:Pick=-1"], "b.jpg");
    let mut l = Library::load(&d.backup_dir.join("library.json"));
    l.scan(&d.tool, Some(&d.cache), &[d.photos.clone()], &|_, _| {}).unwrap();
    let f = &l.archive(&[d.photos.clone()]).folders[0];
    assert_eq!((f.photos, f.rights, f.author, f.text, f.keywords, f.rating, f.rejected), (3, 2, 2, 1, 2, 2, 1));
}

#[test]
fn video_details_from_real_files() {
    let d = Desk::new(&[("tiny.mp4", "camera.mp4"), ("hevc.mov", "IMG_0001.MOV"), ("tiny.jpg", "a.jpg")]);
    let facts = d.read();
    let of = |name: &str| facts.iter().find(|f| f.path == d.path(name)).unwrap().video.clone();
    let v = of("camera.mp4").unwrap();
    assert_eq!((v.seconds, v.width, v.height, v.fps, v.codec.as_deref(), v.hdr), (Some(1.0), Some(64), Some(48), Some(5.0), Some("H.264"), false));
    let v = of("IMG_0001.MOV").unwrap();
    assert_eq!((v.fps, v.codec.as_deref(), v.hdr), (Some(60.0), Some("HEVC"), true), "as an iPhone records in HDR");
    assert_eq!(of("a.jpg"), None);
}

/// Apple ProRAW keeps grey masks (skin, sky, ...) in the DNG next to its preview; the grid shows the preview in colour.
#[test]
fn proraw_preview_is_not_a_mask() {
    use photo_core::thumbs::{Thumbs, SMALL};
    let dir = tempfile::tempdir().unwrap();
    let photo = dir.path().join("IMG_0001.DNG");
    std::fs::copy(data("proraw.dng"), &photo).unwrap();
    let found = Thumbs::new(dir.path().join("cache"), SMALL).embedded(&exiftool(), std::slice::from_ref(&photo));
    let img = image::load_from_memory(found[0].as_ref().expect("a picture")).unwrap().into_rgb8();
    assert_eq!(img.dimensions(), (400, 300));
    // The preview is orange, the masks are grey.
    let [r, g, b] = img.get_pixel(20, 20).0;
    assert!(r > 150 && g < 160 && b < 90, "{r} {g} {b}");
}
