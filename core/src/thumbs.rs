//! Small pictures for the grid, kept in a cache on the disk.

use base64::Engine;
use image::{DynamicImage, ImageDecoder, ImageReader};
use std::io::{Cursor, Write};
use std::path::{Path, PathBuf};
use std::time::SystemTime;

use crate::exiftool::{arg, ExifTool};
use crate::folder::{kind, Kind};
use crate::Stamp;

/// The longer side of a picture in the grid, and of one that fills the window.
pub const SMALL: u32 = 400;
pub const LARGE: u32 = 2000;
const LIMIT: u64 = 300 << 20;
/// Raw files read by one run of ExifTool; their previews can have several megabytes.
pub const BATCH: usize = 8;

pub struct Thumbs {
    dir: PathBuf,
    size: u32,
}

/// What a file needs to get its picture.
pub enum Found {
    Ready(Vec<u8>),
    /// Ask `embedded`, several files at once.
    Embedded,
    Nothing,
}

impl Thumbs {
    pub fn new(dir: impl Into<PathBuf>, size: u32) -> Thumbs {
        Thumbs { dir: dir.into(), size }
    }

    fn place(&self, path: &Path) -> Option<PathBuf> {
        let s = Stamp::of(path)?;
        let mut key = format!("{}|{}|{:?}|{}", path.display(), s.size, s.time, self.size);
        // Until 0.15 a grey mask of Apple ProRAW could stand in for the preview of a DNG.
        if path.extension().is_some_and(|e| e.eq_ignore_ascii_case("dng")) {
            key.push_str("|2");
        }
        let name = blake3::hash(key.as_bytes()).to_hex();
        Some(self.dir.join(&name[..2]).join(format!("{name}.jpg")))
    }

    fn keep(&self, path: &Path, img: DynamicImage) -> Option<Vec<u8>> {
        let mut out = Cursor::new(vec![]);
        let small = shrink(img, self.size).into_rgb8();
        image::codecs::jpeg::JpegEncoder::new_with_quality(&mut out, 82).encode_image(&small).ok()?;
        let data = out.into_inner();
        if let Some(to) = self.place(path) {
            let _ = write_atomic(&to, &data);
        }
        Some(data)
    }

    /// Cached, decoded from the file, or made by the system.
    pub fn get(&self, path: &Path) -> Found {
        if let Some(data) = self.place(path).and_then(|p| std::fs::read(p).ok()) {
            return Found::Ready(data);
        }
        let ext = path.extension().unwrap_or_default().to_string_lossy().to_lowercase();
        let direct = match ext.as_str() {
            "jpg" | "jpeg" | "png" | "tif" | "tiff" => decode(ImageReader::open(path).ok(), None, self.size),
            _ => None,
        };
        let video = matches!(kind(path), Some(Kind::Video | Kind::VideoReadOnly));
        let heif = ext.starts_with("hei") || ext == "hif";
        let img = direct
            .or_else(|| if video || heif { from_system(path, self.size) } else { None })
            // Without the HEIF codec of the system, a decoder of libheif or FFmpeg can help if one is installed.
            .or_else(|| if heif { from_heif_tool(path, self.size) } else { None })
            .or_else(|| if video || heif { from_ffmpeg(path, self.size) } else { None });
        match img.and_then(|i| self.keep(path, i)) {
            Some(data) => Found::Ready(data),
            None if video => Found::Nothing,
            None => Found::Embedded,
        }
    }

    /// Pictures that cameras store inside their files.
    pub fn embedded(&self, tool: &ExifTool, paths: &[PathBuf]) -> Vec<Option<Vec<u8>>> {
        let names: Vec<String> = paths.iter().map(|p| arg(p)).collect();
        // -a -G1: every picture with the part of the file it sits in. Apple ProRAW keeps grey masks
        // (skin, sky, ...) next to its preview under the same names, and without -a one of them wins.
        let tags = ["-a", "-G1", "-b", "-Orientation#", "-SubfileType#", "-PreviewImage", "-JpgFromRaw", "-OtherImage", "-ThumbnailImage"];
        let found = tool.json(&tags, &names, None).unwrap_or_default();
        names
            .iter()
            .zip(paths)
            .map(|(name, path)| {
                let name = if cfg!(windows) { name.replace('\\', "/") } else { name.clone() };
                let m = found.iter().find(|m| m.get("SourceFile").and_then(|s| s.as_str()) == Some(&name))?;
                let orientation = m
                    .get("IFD0:Orientation")
                    .or_else(|| m.iter().find(|(k, _)| k.ends_with(":Orientation")).map(|(_, v)| v))
                    .and_then(|o| o.as_u64())
                    .unwrap_or(1);
                self.keep(path, decode(reader(self.pick(pictures(m))?), Some(orientation as u8), self.size)?)
            })
            .collect()
    }

    /// The smallest picture that fills the size, in colour if there is one; else the largest.
    fn pick(&self, pictures: Vec<Vec<u8>>) -> Option<Vec<u8>> {
        let mut seen: Vec<(Vec<u8>, bool, u32)> = pictures
            .into_iter()
            .filter_map(|d| {
                let decoder = reader(d.clone())?.into_decoder().ok()?;
                let grey = matches!(decoder.color_type(), image::ColorType::L8 | image::ColorType::L16 | image::ColorType::La8 | image::ColorType::La16);
                let (w, h) = decoder.dimensions();
                Some((d, grey, w.max(h)))
            })
            .collect();
        if seen.iter().any(|p| !p.1) {
            seen.retain(|p| !p.1);
        }
        seen.sort_by_key(|p| p.0.len());
        let at = seen.iter().position(|p| p.2 >= self.size).or(seen.len().checked_sub(1))?;
        Some(seen.swap_remove(at).0)
    }

    /// Removes the oldest pictures when there are too many.
    pub fn tidy(&self) {
        tidy(&self.dir, LIMIT);
    }
}

fn reader(data: Vec<u8>) -> Option<ImageReader<Cursor<Vec<u8>>>> {
    ImageReader::new(Cursor::new(data)).with_guessed_format().ok()
}

/// The parts of a file that ExifTool names with these types: masks and depth maps are no pictures of the scene.
fn is_picture(subfile: Option<u64>) -> bool {
    // 0 = the image, 1 = a smaller copy; 4 = transparency mask, 8 = depth map, 0x10004 = semantic mask (DNG 1.6).
    subfile.is_none_or(|t| t & !1 == 0)
}

/// The pictures in one answer of ExifTool run with -a -G1, without masks and depth maps.
fn pictures(m: &serde_json::Map<String, serde_json::Value>) -> Vec<Vec<u8>> {
    const NAMES: [&str; 4] = ["PreviewImage", "JpgFromRaw", "OtherImage", "ThumbnailImage"];
    m.iter()
        .filter_map(|(key, value)| {
            let (group, tag) = key.split_once(':').unwrap_or(("", key));
            if !NAMES.contains(&tag) {
                return None;
            }
            let subfile = m.get(&format!("{group}:SubfileType")).and_then(|t| t.as_u64());
            if !is_picture(subfile) {
                return None;
            }
            base64::engine::general_purpose::STANDARD.decode(value.as_str()?.strip_prefix("base64:")?).ok()
        })
        .collect()
}

fn shrink(img: DynamicImage, size: u32) -> DynamicImage {
    if img.width().max(img.height()) > size {
        img.thumbnail(size, size)
    } else {
        img
    }
}

pub fn write_atomic(to: &Path, data: &[u8]) -> std::io::Result<()> {
    std::fs::create_dir_all(to.parent().unwrap_or(Path::new(".")))?;
    let temp = to.with_extension(format!("{:?}.new", std::thread::current().id()).replace(['(', ')'], ""));
    std::fs::File::create(&temp)?.write_all(data)?;
    std::fs::rename(&temp, to)
}

/// Deletes the oldest files of a cache until it fits.
pub fn tidy(dir: &Path, limit: u64) {
    let mut files: Vec<(SystemTime, u64, PathBuf)> = vec![];
    let mut todo = vec![dir.to_path_buf()];
    while let Some(d) = todo.pop() {
        for e in std::fs::read_dir(d).into_iter().flatten().flatten() {
            match e.metadata() {
                Ok(m) if m.is_dir() => todo.push(e.path()),
                Ok(m) => files.push((m.modified().unwrap_or(SystemTime::UNIX_EPOCH), m.len(), e.path())),
                Err(_) => {}
            }
        }
    }
    let mut size: u64 = files.iter().map(|f| f.1).sum();
    files.sort();
    for (_, len, path) in files {
        if size <= limit {
            break;
        }
        if std::fs::remove_file(path).is_ok() {
            size -= len;
        }
    }
}

/// `orientation`: the EXIF value to use instead of the one in the picture.
fn decode<R: std::io::BufRead + std::io::Seek>(reader: Option<ImageReader<R>>, orientation: Option<u8>, size: u32) -> Option<DynamicImage> {
    let mut decoder = reader?.with_guessed_format().ok()?.into_decoder().ok()?;
    let own = decoder.orientation().ok();
    let o = orientation.and_then(image::metadata::Orientation::from_exif).or(own);
    let mut img = shrink(DynamicImage::from_decoder(decoder).ok()?, size);
    if let Some(o) = o {
        img.apply_orientation(o);
    }
    Some(img)
}

/// `heif-dec` of libheif, called `heif-convert` in older versions; it turns the picture the right way up.
fn from_heif_tool(path: &Path, size: u32) -> Option<DynamicImage> {
    let temp = std::env::temp_dir().join(format!("phototools-{}-{:?}.jpg", std::process::id(), std::thread::current().id()).replace(['(', ')'], ""));
    let ok = ["heif-dec", "heif-convert"].iter().any(|name| {
        let tool = crate::exiftool::locate(name);
        if !tool.is_file() {
            return false;
        }
        let mut c = std::process::Command::new(tool);
        #[cfg(windows)]
        {
            use std::os::windows::process::CommandExt;
            c.creation_flags(0x0800_0000);
        }
        c.args(["-q", "90"]).arg(path).arg(&temp).stdout(std::process::Stdio::null()).stderr(std::process::Stdio::null()).status().is_ok_and(|s| s.success())
    });
    let img = ok.then(|| decode(ImageReader::open(&temp).ok(), Some(1), size)).flatten();
    let _ = std::fs::remove_file(&temp);
    img
}

fn from_ffmpeg(path: &Path, size: u32) -> Option<DynamicImage> {
    let tool = crate::exiftool::locate("ffmpeg");
    let mut c = std::process::Command::new(tool);
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        c.creation_flags(0x0800_0000);
    }
    let out = c
        .args(["-v", "error", "-nostdin", "-i"])
        .arg(path)
        .args(["-frames:v", "1", "-vf", &format!("scale={size}:-2"), "-f", "image2pipe", "-c:v", "mjpeg", "-"])
        .output()
        .ok()?;
    decode(Some(ImageReader::new(Cursor::new(out.stdout))), None, size)
}

#[cfg(not(windows))]
fn from_system(_: &Path, _: u32) -> Option<DynamicImage> {
    None
}

/// The picture that Explorer shows.
#[cfg(windows)]
fn from_system(path: &Path, size: u32) -> Option<DynamicImage> {
    use std::os::windows::ffi::OsStrExt;
    use windows::core::PCWSTR;
    use windows::Win32::Foundation::SIZE as Size;
    use windows::Win32::Graphics::Gdi::*;
    use windows::Win32::System::Com::{CoInitializeEx, COINIT_APARTMENTTHREADED};
    use windows::Win32::UI::Shell::*;
    let name: Vec<u16> = path.as_os_str().encode_wide().chain([0]).collect();
    // SAFETY: plain calls of the system; the bitmap is released below and its data go to a buffer of the right size.
    unsafe {
        let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        let factory: IShellItemImageFactory = SHCreateItemFromParsingName(PCWSTR(name.as_ptr()), None).ok()?;
        let bitmap = factory.GetImage(Size { cx: size as i32, cy: size as i32 }, SIIGBF_THUMBNAILONLY | SIIGBF_BIGGERSIZEOK).ok()?;
        let mut b = BITMAP::default();
        let mut img = None;
        if GetObjectW(bitmap.into(), size_of::<BITMAP>() as i32, Some(&mut b as *mut _ as *mut _)) != 0 && b.bmWidth > 0 {
            let (w, h) = (b.bmWidth, b.bmHeight.abs());
            let mut info = BITMAPINFO::default();
            info.bmiHeader = BITMAPINFOHEADER { biSize: size_of::<BITMAPINFOHEADER>() as u32, biWidth: w, biHeight: -h, biPlanes: 1, biBitCount: 32, biCompression: BI_RGB.0, ..Default::default() };
            let mut data = vec![0u8; w as usize * h as usize * 4];
            let screen = GetDC(None);
            if GetDIBits(screen, bitmap, 0, h as u32, Some(data.as_mut_ptr().cast()), &mut info, DIB_RGB_COLORS) != 0 {
                for p in data.chunks_exact_mut(4) {
                    p.swap(0, 2);
                    p[3] = 255;
                }
                img = image::RgbaImage::from_raw(w as u32, h as u32, data).map(DynamicImage::ImageRgba8);
            }
            ReleaseDC(None, screen);
        }
        let _ = DeleteObject(bitmap.into());
        img
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_rotated_photo_and_the_cache() {
        let dir = tempfile::tempdir().unwrap();
        let photo = Path::new(env!("CARGO_MANIFEST_DIR")).join("tests/data/thumb.jpg");
        let t = Thumbs::new(dir.path().join("cache"), SMALL);
        let Found::Ready(a) = t.get(&photo) else { panic!("no picture") };
        let img = image::load_from_memory(&a).unwrap();
        // 64 × 48 with orientation 6 stands upright.
        assert!(img.height() > img.width(), "{} × {}", img.width(), img.height());
        let cached = t.place(&photo).unwrap();
        assert_eq!(std::fs::read(&cached).unwrap(), a);
        tidy(dir.path(), 0);
        assert!(!cached.exists());
    }

    /// Where the system has no HEIF codec, an installed libheif gives the picture.
    #[test]
    fn heic_of_an_iphone() {
        if cfg!(windows) || !crate::exiftool::locate("heif-dec").is_file() && !crate::exiftool::locate("heif-convert").is_file() {
            eprintln!("SKIPPED: no heif-dec");
            return;
        }
        let dir = tempfile::tempdir().unwrap();
        let photo = Path::new(env!("CARGO_MANIFEST_DIR")).join("tests/data/tiny.heic");
        let Found::Ready(a) = Thumbs::new(dir.path(), SMALL).get(&photo) else { panic!("no picture") };
        let img = image::load_from_memory(&a).unwrap();
        assert_eq!((img.width(), img.height()), (64, 48));
    }

    #[test]
    fn masks_and_depth_are_no_pictures() {
        assert!(is_picture(None) && is_picture(Some(0)) && is_picture(Some(1)));
        assert!(!is_picture(Some(4)) && !is_picture(Some(8)) && !is_picture(Some(0x10004)));
    }

    /// A grey picture is taken only when there is nothing in colour, however well it fits.
    #[test]
    fn colour_before_grey() {
        let jpeg = |img: DynamicImage| {
            let mut out = Cursor::new(vec![]);
            img.write_to(&mut out, image::ImageFormat::Jpeg).unwrap();
            out.into_inner()
        };
        let grey = jpeg(DynamicImage::ImageLuma8(image::GrayImage::new(500, 400)));
        let colour = jpeg(DynamicImage::ImageRgb8(image::RgbImage::new(160, 120)));
        let t = Thumbs::new(std::env::temp_dir(), SMALL);
        assert_eq!(t.pick(vec![grey.clone(), colour.clone()]), Some(colour));
        assert_eq!(t.pick(vec![grey.clone()]), Some(grey));
        assert_eq!(t.pick(vec![]), None);
    }

    #[test]
    fn nonsense_does_not_stop_it() {
        let dir = tempfile::tempdir().unwrap();
        let bad = dir.path().join("a.jpg");
        std::fs::write(&bad, "not a photo").unwrap();
        assert!(matches!(Thumbs::new(dir.path(), SMALL).get(&bad), Found::Embedded));
        assert!(matches!(Thumbs::new(dir.path(), SMALL).get(&dir.path().join("missing.mp4")), Found::Nothing));
    }
}
