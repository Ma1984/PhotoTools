//! Times reading a big archive: `cargo run --release -p photo-core --example bench -- <folder> [exiftool]`.
use photo_core::exiftool::ExifTool;
use photo_core::{cache::Cache, facts, folder, library::Library};
use std::path::PathBuf;
use std::time::Instant;

fn main() {
    let mut a = std::env::args().skip(1);
    let root = PathBuf::from(a.next().expect("folder"));
    let tool = ExifTool::new(a.next().unwrap_or("exiftool".into()));
    let t = Instant::now();
    let l = folder::list(&root, true).unwrap();
    let files: Vec<PathBuf> = l.items.iter().flat_map(|i| i.files.clone()).collect();
    println!("list {} files: {:?}", files.len(), t.elapsed());
    let dir = std::env::temp_dir().join("bench-cache");
    let _ = std::fs::remove_dir_all(&dir);
    let cache = Cache::new(&dir, facts::tags(), &tool.path);
    let t = Instant::now();
    let f = facts::read(&tool, None, &files, &|_| {}).unwrap();
    println!("read {} facts without cache: {:?}", f.len(), t.elapsed());
    let t = Instant::now();
    let c = facts::read(&tool, Some(&cache), &files, &|_| {}).unwrap();
    println!("read filling the cache: {:?}", t.elapsed());
    let t = Instant::now();
    let c2 = facts::read(&tool, Some(&cache), &files, &|_| {}).unwrap();
    println!("read from the cache: {:?}", t.elapsed());
    assert!(f == c && c == c2, "the cache gives the same facts");
    let store = std::env::temp_dir().join("bench-library.json");
    let _ = std::fs::remove_file(&store);
    let mut lib = Library::load(&store);
    let t = Instant::now();
    let s = lib.scan(&tool, Some(&cache), &[root.clone()], &|_, _| {}).unwrap();
    println!("library scan {} photos: {:?}", s.photos, t.elapsed());
    let t = Instant::now();
    let mut lib = Library::load(&store);
    println!("library load: {:?}", t.elapsed());
    let t = Instant::now();
    lib.scan(&tool, Some(&cache), &[root.clone()], &|_, _| {}).unwrap();
    println!("library rescan (nothing new): {:?}", t.elapsed());
    let t = Instant::now();
    let o = lib.overview(&[root]);
    println!("overview {} folders: {:?}", o.folders.len(), t.elapsed());
}
