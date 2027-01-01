//! Serves pictures to the window: thumbnails of photos and tiles of the map.

use photo_core::exiftool::ExifTool;
use photo_core::folder::Kind;
use photo_core::thumbs::{self, Found, Thumbs};
use std::path::{Path, PathBuf};
use std::sync::{Arc, Condvar, Mutex};
use std::time::{Duration, SystemTime};
use tauri::http::{header, Response};
use tauri::UriSchemeResponder;

/// A stack of work: what was asked for last is on the screen now, so it goes first.
struct Stack<T>(Mutex<Vec<T>>, Condvar);

impl<T: Send + 'static> Stack<T> {
    fn new() -> Arc<Stack<T>> {
        Arc::new(Stack(Mutex::new(vec![]), Condvar::new()))
    }
    fn push(&self, job: T) {
        self.0.lock().unwrap().push(job);
        self.1.notify_one();
    }
    fn pop(&self, most: usize) -> Vec<T> {
        let mut jobs = self.1.wait_while(self.0.lock().unwrap(), |v| v.is_empty()).unwrap();
        let at = jobs.len().saturating_sub(most);
        jobs.split_off(at)
    }
}

type Job = Box<dyn FnOnce() + Send>;
/// A picture stored inside a file, by the index of its size.
type Wanted = (usize, PathBuf, UriSchemeResponder);

pub struct Pictures {
    photos: Arc<Stack<Job>>,
    tiles: Arc<Stack<Job>>,
    videos: Arc<Stack<Job>>,
    embedded: Arc<Stack<Wanted>>,
    /// Small pictures and large ones.
    thumbs: [Arc<Thumbs>; 2],
    tile_dir: PathBuf,
    http: ureq::Agent,
}

const TILE_DAYS: u64 = 30;

pub fn source(map: &str) -> (&'static str, &'static str) {
    match map {
        "topo" => ("topo", "https://tile.opentopomap.org"),
        _ => ("osm", "https://tile.openstreetmap.org"),
    }
}

impl Pictures {
    pub fn new(cache: &Path, exiftool: impl Fn() -> ExifTool + Send + 'static) -> Pictures {
        let thumbs = [("thumbs", thumbs::SMALL), ("views", thumbs::LARGE)].map(|(dir, size)| Arc::new(Thumbs::new(cache.join(dir), size)));
        let embedded: Arc<Stack<Wanted>> = Stack::new();
        let config = ureq::Agent::config_builder()
            .timeout_global(Some(Duration::from_secs(20)))
            // The map services ask applications to say who they are.
            .user_agent(concat!("PhotoTools/", env!("CARGO_PKG_VERSION")))
            .build();
        {
            let (queue, thumbs) = (embedded.clone(), thumbs.clone());
            std::thread::spawn(move || loop {
                let mut jobs = [vec![], vec![]];
                queue.pop(thumbs::BATCH).into_iter().for_each(|(size, path, to)| jobs[size].push((path, to)));
                for (thumbs, jobs) in thumbs.iter().zip(jobs).rev() {
                    let (paths, answers): (Vec<_>, Vec<_>) = jobs.into_iter().unzip();
                    if paths.is_empty() {
                        continue;
                    }
                    let found = thumbs.embedded(&exiftool(), &paths);
                    for (data, answer) in found.into_iter().zip(answers) {
                        respond(answer, data);
                    }
                }
            });
        }
        {
            let (thumbs, tiles) = (thumbs.clone(), cache.join("tiles"));
            std::thread::spawn(move || {
                thumbs.iter().for_each(|t| t.tidy());
                thumbs::tidy(&tiles, 200 << 20);
            });
        }
        let cores = std::thread::available_parallelism().map_or(2, |n| n.get());
        Pictures { photos: pool(cores.clamp(2, 6)), tiles: pool(4), videos: pool(3), embedded, thumbs, tile_dir: cache.join("tiles"), http: config.into() }
    }

    /// A part of a video for the player, which asks for one part after another.
    pub fn video(&self, file: PathBuf, range: Option<String>, to: UriSchemeResponder) {
        if !matches!(photo_core::folder::kind(&file), Some(Kind::Video | Kind::VideoReadOnly)) {
            return respond(to, None);
        }
        self.videos.push(Box::new(move || {
            let r = read_part(&file, range.as_deref()).map(|(data, from, to, total)| {
                Response::builder()
                    .status(206)
                    .header(header::CONTENT_TYPE, video_type(&file))
                    .header(header::ACCEPT_RANGES, "bytes")
                    .header(header::CONTENT_RANGE, format!("bytes {from}-{to}/{total}"))
                    .header(header::CONTENT_LENGTH, data.len())
                    .body(data)
            });
            match r {
                Ok(r) => to.respond(r.unwrap()),
                Err(status) => to.respond(Response::builder().status(status).header(header::CONTENT_RANGE, "bytes */0").body(vec![]).unwrap()),
            }
        }));
    }

    /// `path` of the address, already decoded: `thumb/<file>`, `view/<file>` or `tile/<map>/<z>/<x>/<y>`.
    pub fn answer(&self, path: &str, to: UriSchemeResponder) {
        let photo = path.strip_prefix("thumb/").map(|p| (0, p)).or(path.strip_prefix("view/").map(|p| (1, p)));
        if let Some((size, file)) = photo.map(|(s, p)| (s, PathBuf::from(p))) {
            // Only photos and videos, nothing else on the disk.
            if photo_core::folder::kind(&file).is_none() {
                return respond(to, None);
            }
            let (thumbs, embedded) = (self.thumbs[size].clone(), self.embedded.clone());
            self.photos.push(Box::new(move || match thumbs.get(&file) {
                Found::Ready(data) => respond(to, Some(data)),
                Found::Embedded => embedded.push((size, file, to)),
                Found::Nothing => respond(to, None),
            }));
        } else if let Some((map, z, x, y)) = path.strip_prefix("tile/").and_then(tile) {
            let (name, base) = source(map);
            let file = self.tile_dir.join(name).join(z.to_string()).join(x.to_string()).join(format!("{y}.png"));
            let (url, http) = (format!("{base}/{z}/{x}/{y}.png"), self.http.clone());
            self.tiles.push(Box::new(move || respond(to, load_tile(&http, &url, &file))));
        } else {
            respond(to, None);
        }
    }
}

/// The most that one answer carries; the player asks again for the rest.
const PART: u64 = 8 << 20;

/// `bytes=10-`, `bytes=10-20` or `bytes=-500` as first and last byte, at most `PART` long.
fn part(range: Option<&str>, total: u64) -> Option<(u64, u64)> {
    if total == 0 {
        return None;
    }
    let (a, b) = match range {
        None => ("0", ""),
        Some(r) => r.trim().strip_prefix("bytes=")?.split(',').next()?.trim().split_once('-')?,
    };
    let (from, to) = match (a.trim(), b.trim()) {
        ("", n) => (total.saturating_sub(n.parse().ok()?), total - 1),
        (a, "") => (a.parse().ok()?, total - 1),
        (a, b) => (a.parse().ok()?, b.parse::<u64>().ok()?.min(total - 1)),
    };
    (from <= to && from < total).then(|| (from, to.min(from + PART - 1)))
}

fn read_part(file: &Path, range: Option<&str>) -> Result<(Vec<u8>, u64, u64, u64), u16> {
    use std::io::{Read, Seek, SeekFrom};
    let mut f = std::fs::File::open(file).map_err(|_| 404u16)?;
    let total = f.metadata().map_err(|_| 404u16)?.len();
    let (from, to) = part(range, total).ok_or(416u16)?;
    let mut data = vec![0; (to - from + 1) as usize];
    f.seek(SeekFrom::Start(from)).and_then(|_| f.read_exact(&mut data)).map_err(|_| 500u16)?;
    Ok((data, from, to, total))
}

/// The engines look inside the file; the type only has to be one that they play.
fn video_type(file: &Path) -> &'static str {
    match file.extension().unwrap_or_default().to_string_lossy().to_lowercase().as_str() {
        "mts" | "m2ts" => "video/mp2t",
        "avi" => "video/x-msvideo",
        _ => "video/mp4",
    }
}

fn pool(threads: usize) -> Arc<Stack<Job>> {
    let stack: Arc<Stack<Job>> = Stack::new();
    for _ in 0..threads {
        let stack = stack.clone();
        std::thread::spawn(move || loop {
            for job in stack.pop(1) {
                // A picture that a decoder cannot stand must not take the worker with it.
                let _ = std::panic::catch_unwind(std::panic::AssertUnwindSafe(job));
            }
        });
    }
    stack
}

fn tile(s: &str) -> Option<(&str, u32, u32, u32)> {
    let mut p = s.split('/');
    let map = p.next()?;
    let mut n = || p.next()?.parse::<u32>().ok();
    let (z, x, y) = (n()?, n()?, n()?);
    (z <= 19 && x < 1 << z && y < 1 << z).then_some((map, z, x, y))
}

fn load_tile(http: &ureq::Agent, url: &str, file: &Path) -> Option<Vec<u8>> {
    let age = std::fs::metadata(file).and_then(|m| m.modified()).ok().and_then(|t| SystemTime::now().duration_since(t).ok());
    let old = || std::fs::read(file).ok();
    if age.is_some_and(|a| a < Duration::from_secs(TILE_DAYS * 86400)) {
        return old();
    }
    let new = http.get(url).call().ok().and_then(|mut r| r.body_mut().read_to_vec().ok()).filter(|d| !d.is_empty());
    match new {
        Some(data) => {
            let _ = thumbs::write_atomic(file, &data);
            Some(data)
        }
        // Without a connection an old map is better than none.
        None => old(),
    }
}

fn respond(to: UriSchemeResponder, data: Option<Vec<u8>>) {
    let status = if data.is_some() { 200 } else { 404 };
    let data = data.unwrap_or_default();
    let mime = if data.starts_with(b"\x89PNG") { "image/png" } else { "image/jpeg" };
    let r = Response::builder().status(status).header(header::CONTENT_TYPE, mime).header(header::CACHE_CONTROL, "max-age=3600");
    to.respond(r.body(data).unwrap());
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parts_of_a_video() {
        assert_eq!(part(None, 100), Some((0, 99)));
        assert_eq!(part(Some("bytes=0-"), 100), Some((0, 99)));
        assert_eq!(part(Some("bytes=10-19"), 100), Some((10, 19)));
        assert_eq!(part(Some("bytes=90-500"), 100), Some((90, 99)));
        assert_eq!(part(Some("bytes=-30"), 100), Some((70, 99)));
        assert_eq!(part(Some("bytes=-300"), 100), Some((0, 99)));
        assert_eq!(part(Some("bytes=0-"), 3 * PART), Some((0, PART - 1)), "a long video comes in parts");
        for bad in ["bytes=100-", "bytes=20-10", "items=0-1", "bytes=a-", "bytes=5"] {
            assert_eq!(part(Some(bad), 100), None, "{bad}");
        }
        assert_eq!(part(None, 0), None);
    }

    #[test]
    fn a_part_from_the_disk() {
        let dir = std::env::temp_dir().join(format!("pt-part-{}", std::process::id()));
        std::fs::create_dir_all(&dir).unwrap();
        let file = dir.join("a.mp4");
        std::fs::write(&file, b"0123456789").unwrap();
        assert_eq!(read_part(&file, Some("bytes=2-4")), Ok((b"234".to_vec(), 2, 4, 10)));
        assert_eq!(read_part(&file, Some("bytes=20-")), Err(416));
        assert_eq!(read_part(&dir.join("none.mp4"), None), Err(404));
        assert_eq!(video_type(&file), "video/mp4");
        std::fs::remove_dir_all(dir).unwrap();
    }

    #[test]
    fn tile_addresses() {
        assert_eq!(tile("osm/2/3/1"), Some(("osm", 2, 3, 1)));
        for bad in ["osm/2/4/1", "osm/20/1/1", "osm/1/1", "osm/a/1/1", "osm/1/-1/0", ""] {
            assert_eq!(tile(bad), None, "{bad}");
        }
    }
}
