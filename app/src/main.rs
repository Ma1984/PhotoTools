#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod pictures;

use photo_core::backup::{Backups, Keep, Pruned, Set, Undone};
use photo_core::cache::Cache;
use photo_core::cities::{self, City};
use photo_core::exiftool::{locate, ExifTool};
use photo_core::facts::{self, Facts, Fix};
use photo_core::folder::{self, Dir, Item};
use photo_core::keywords;
use photo_core::report;
use photo_core::library::{Archive, Library, Overview, Scan};
use photo_core::moving::{self, Moved};
use photo_core::nearby::{self, Suggestion};
use photo_core::plan::{self, Mark, Plan, Rules, Texts, Wishes};
use photo_core::save::{self, Options, Summary};
use photo_core::settings::{Settings, Store};
use photo_core::update;
use photo_core::zone::{self, FolderZone};
use photo_core::{Error, Point};
use pictures::Pictures;
use serde::{Deserialize, Serialize};
use serde_json::{json, Value};
use std::collections::{HashMap, HashSet};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering::Relaxed};
use std::sync::{Arc, Mutex};
use std::time::Instant;
use tauri::{AppHandle, Emitter, Manager, State, WebviewWindowBuilder, WindowEvent};
use tauri_plugin_dialog::DialogExt;

/// Errors reach the UI as `{ code, … }`, see `photo_core::Error`.
type Fail = Value;

fn fail(e: Error) -> Fail {
    serde_json::to_value(e).unwrap_or_default()
}
fn internal(e: impl ToString) -> Fail {
    json!({ "code": "internal", "text": e.to_string() })
}

struct App {
    store: Store,
    settings: Mutex<Settings>,
    backups: Backups,
    pictures: Pictures,
    /// What files said when they were read last.
    known: Mutex<HashMap<PathBuf, Facts>>,
    /// Files of the folder that is open.
    open: Mutex<Vec<PathBuf>>,
    /// The plan that the user sees in the review, and nothing else, is what `save` writes.
    reviewed: Mutex<Option<Plan>>,
    library: Mutex<Library>,
    /// Stops the scan of the library.
    scanning: Mutex<Option<Arc<AtomicBool>>>,
    library_file: PathBuf,
    /// What ExifTool said about files, on disk; made again when another ExifTool is chosen.
    answers: Mutex<Option<Arc<Cache>>>,
    answers_dir: PathBuf,
    /// Stops the reading or saving in progress.
    reading: Mutex<Arc<AtomicBool>>,
    saving: Mutex<Option<Arc<AtomicBool>>>,
    /// There are positions that were not saved.
    unsaved: AtomicBool,
    /// Files of the last move, with their new paths, so that it can be taken back.
    moved: Mutex<Vec<(PathBuf, PathBuf)>>,
    /// Tests put deleted things here instead of the trash of the system.
    test_trash: Option<PathBuf>,
}

impl App {
    fn settings(&self) -> Settings {
        self.settings.lock().unwrap().clone()
    }

    fn change(&self, change: impl FnOnce(&mut Settings)) -> Result<Settings, Fail> {
        let mut s = self.settings.lock().unwrap();
        let mut new = s.clone();
        change(&mut new);
        self.store.save(&new).map_err(internal)?;
        *s = new.clone();
        Ok(new)
    }

    fn exiftool(&self) -> ExifTool {
        ExifTool::new(locate(&self.settings.lock().unwrap().exiftool))
    }

    /// The answers of this ExifTool that are kept.
    fn answers(&self, tool: &ExifTool) -> Arc<Cache> {
        let mut a = self.answers.lock().unwrap();
        let fresh = Cache::new(&self.answers_dir, facts::tags(), &tool.path);
        match &*a {
            Some(c) if c.same(&fresh) => c.clone(),
            _ => a.insert(Arc::new(fresh)).clone(),
        }
    }

    /// Asks the scan of the library to stop; false when there is none.
    fn stop_scan(&self) -> bool {
        let scanning = self.scanning.lock().unwrap();
        scanning.iter().for_each(|c| c.store(true, Relaxed));
        scanning.is_some()
    }

    /// Windows does not replace a file that somebody is just reading, so the library waits for the next time.
    fn quiet(&self) {
        for _ in 0..100 {
            if !self.stop_scan() {
                return;
            }
            std::thread::sleep(std::time::Duration::from_millis(100));
        }
    }

    /// Reads files; those that did not change since the last time are not read again.
    fn read(&self, window: &AppHandle, tool: &ExifTool, files: &[PathBuf], phase: &str) -> Result<Vec<Facts>, Fail> {
        let new: Vec<PathBuf> = {
            let known = self.known.lock().unwrap();
            files.iter().filter(|f| !known.get(*f).is_some_and(|k| k.error.is_none() && k.unchanged())).cloned().collect()
        };
        let last = Mutex::new(Instant::now());
        let cache = self.answers(tool);
        let found = facts::read(tool, Some(&cache), &new, &|done| {
            let mut last = last.lock().unwrap();
            if last.elapsed().as_millis() > 100 {
                *last = Instant::now();
                let _ = window.emit("progress", json!({ "phase": phase, "done": files.len() - new.len() + done, "total": files.len() }));
            }
        })
        .map_err(fail)?;
        self.learn(&found);
        let mut known = self.known.lock().unwrap();
        known.extend(found.into_iter().map(|f| (f.path.clone(), f)));
        Ok(files.iter().filter_map(|f| known.get(f).cloned()).collect())
    }

    /// Keywords that photos have join the library; returns how many were new.
    fn learn(&self, found: &[Facts]) -> usize {
        let before = self.settings().keywords;
        let mut all = before.clone();
        keywords::merge(&mut all, found.iter().flat_map(|f| f.keywords.iter().cloned()));
        if all.len() == before.len() {
            return 0;
        }
        let n = all.len() - before.len();
        let _ = self.change(|s| keywords::merge(&mut s.keywords, all));
        n
    }

    fn plan(&self, request: &Request) -> Plan {
        let (s, known, open) = (self.settings(), self.known.lock().unwrap(), self.open.lock().unwrap());
        let facts: Vec<Facts> = open.iter().filter_map(|f| known.get(f).cloned()).collect();
        let positions = request.positions.iter().map(|(f, p)| (f.clone(), p.and_then(|p| Point::new(p.lat, p.lon)))).collect();
        let wishes = Wishes {
            positions,
            add_zones: request.add_zones,
            zones_for: request.zones_for.as_ref().map(|v| v.iter().cloned().collect()),
            fixes: request.fixes.iter().cloned().collect(),
            keywords: request.keywords.iter().cloned().collect(),
            marks: request.marks.iter().cloned().collect(),
            texts: request.texts.iter().cloned().collect(),
        };
        plan::make(&facts, &wishes, &rules(&s))
    }
}

fn rules(s: &Settings) -> Rules<'_> {
    Rules { zones: &s.zones, default_zone: &s.default_zone, twice: s.twice, video: s.video }
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct Request {
    /// New positions; `null` removes the one that the file has.
    positions: Vec<(PathBuf, Option<Point>)>,
    add_zones: bool,
    /// Only these files get a zone; all of them when it is missing.
    #[serde(default)]
    zones_for: Option<Vec<PathBuf>>,
    /// Corrections of wrong clocks.
    #[serde(default)]
    fixes: Vec<(PathBuf, Fix)>,
    /// All keywords that photos are to have.
    #[serde(default)]
    keywords: Vec<(PathBuf, Vec<String>)>,
    /// Stars and flags that photos are to have.
    #[serde(default)]
    marks: Vec<(PathBuf, Mark)>,
    /// Titles, descriptions and copyrights that photos are to have.
    #[serde(default)]
    texts: Vec<(PathBuf, Texts)>,
}

#[derive(Serialize)]
struct Place {
    code: &'static str,
    path: PathBuf,
}

/// Usual places with photos, as far as they exist.
fn places(app: &AppHandle) -> Vec<Place> {
    let p = app.path();
    let mut v = vec![("pictures", p.picture_dir().ok()), ("videos", p.video_dir().ok()), ("desktop", p.desktop_dir().ok()), ("home", p.home_dir().ok())];
    for name in ["OneDrive", "OneDriveConsumer", "OneDriveCommercial"] {
        v.push(("onedrive", std::env::var_os(name).map(PathBuf::from)));
    }
    if cfg!(windows) {
        v.extend((b'A'..=b'Z').map(|c| ("disk", Some(PathBuf::from(format!("{}:\\", c as char))))));
    } else {
        v.push(("disk", Some("/".into())));
    }
    let mut seen = HashSet::new();
    v.into_iter().filter_map(|(code, path)| Some(Place { code, path: path? })).filter(|p| p.path.is_dir() && seen.insert(p.path.clone())).collect()
}

#[tauri::command(async)]
fn start(window: AppHandle, app: State<App>) -> Value {
    json!({ "settings": app.settings(), "zones": zone::all(), "places": places(&window), "version": env!("CARGO_PKG_VERSION") })
}

#[tauri::command(async)]
fn exiftool_version(app: State<App>) -> Option<String> {
    app.exiftool().version()
}

/// Changes some of the settings.
#[tauri::command(async)]
fn set_settings(app: State<App>, change: serde_json::Map<String, Value>) -> Result<Settings, Fail> {
    // Merged under the lock: two changes at the same time must not undo each other.
    let mut wrong = None;
    let s = app.change(|s| match merged(s, change) {
        Ok(new) => *s = new,
        Err(e) => wrong = Some(e),
    })?;
    wrong.map_or(Ok(s), Err)
}

fn merged(s: &Settings, change: serde_json::Map<String, Value>) -> Result<Settings, Fail> {
    let mut all = serde_json::to_value(s).map_err(internal)?;
    all.as_object_mut().unwrap().extend(change);
    let new: Settings = serde_json::from_value(all).map_err(internal)?;
    if zone::find(&new.default_zone).is_none() {
        return Err(json!({ "code": "unknownZone" }));
    }
    Ok(new)
}

/// Sets the zone of a folder; without one the folder takes it from its parent again.
#[tauri::command(async)]
fn set_zone(app: State<App>, folder: PathBuf, zone: Option<String>) -> Result<Settings, Fail> {
    if zone.as_deref().is_some_and(|z| zone::find(z).is_none()) {
        return Err(json!({ "code": "unknownZone" }));
    }
    let key = zone::folder_key(&folder);
    app.change(|s| {
        s.zones.retain(|k, _| zone::folder_key(Path::new(k)) != key);
        if let Some(z) = zone {
            s.zones.insert(folder.display().to_string(), z);
        }
    })
}

#[tauri::command(async)]
fn list_dirs(path: PathBuf) -> Vec<Dir> {
    folder::dirs(&path).unwrap_or_default()
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct Opened {
    path: PathBuf,
    items: Vec<Item>,
    online_only: usize,
}

#[tauri::command(async)]
fn open_folder(app: State<App>, path: PathBuf, subfolders: bool) -> Result<Opened, Fail> {
    // A file stands for its folder.
    let path = if path.is_file() { path.parent().map(Path::to_path_buf).unwrap_or(path) } else { path };
    let path: PathBuf = path.components().collect();
    let l = folder::list(&path, subfolders).map_err(|e| json!({ "code": "io", "path": path, "text": e.to_string() }))?;
    app.reading.lock().unwrap().store(true, Relaxed);
    *app.open.lock().unwrap() = l.items.iter().flat_map(|i| i.files.clone()).collect();
    *app.reviewed.lock().unwrap() = None;
    let _ = app.change(|s| {
        s.folder = path.display().to_string();
        s.subfolders = subfolders;
    });
    Ok(Opened { path, items: l.items, online_only: l.online_only })
}

/// Reads the files of the open folder.
#[tauri::command(async)]
fn read_folder(window: AppHandle, app: State<App>, fresh: Option<bool>) -> Result<Vec<Facts>, Fail> {
    let tool = app.exiftool();
    *app.reading.lock().unwrap() = tool.cancel.clone();
    let files = app.open.lock().unwrap().clone();
    // Reloading reads everything again, also files that another program changed without changing their time.
    if fresh == Some(true) {
        forget(&app, files.iter());
    }
    app.read(&window, &tool, &files, "read")
}

#[derive(Serialize)]
struct Preview {
    plan: Plan,
    folder: Option<FolderZone>,
    /// The zone of every folder that has files in the plan, in the order of their paths.
    folders: Vec<SubZone>,
}

#[derive(Serialize)]
struct SubZone {
    path: PathBuf,
    zone: FolderZone,
}

#[tauri::command(async)]
fn make_plan(app: State<App>, request: Request, folder: Option<PathBuf>) -> Preview {
    let s = app.settings();
    let plan = app.plan(&request);
    let dirs: std::collections::BTreeSet<&Path> = plan.files.iter().filter_map(|f| f.path.parent()).collect();
    let folders = dirs.into_iter().map(|d| SubZone { path: d.to_path_buf(), zone: zone::of_folder(d, &s.zones, &s.default_zone) }).collect();
    Preview { folder: folder.map(|f| zone::of_folder(&f, &s.zones, &s.default_zone)), folders, plan }
}

/// The plan to be confirmed, for some of the files or for all.
#[tauri::command(async)]
fn review(app: State<App>, request: Request, only: Option<HashSet<PathBuf>>) -> Plan {
    let mut plan = app.plan(&request);
    if let Some(only) = only {
        plan::only(&mut plan, &only);
    }
    *app.reviewed.lock().unwrap() = Some(plan.clone());
    plan
}

/// Writes the plan that was reviewed last.
#[tauri::command(async)]
fn save(window: AppHandle, app: State<App>) -> Result<Summary, Fail> {
    let plan = app.reviewed.lock().unwrap().take().ok_or_else(|| internal("nothing to save"))?;
    let tool = app.exiftool();
    {
        let mut saving = app.saving.lock().unwrap();
        if saving.is_some() {
            return Err(internal("another operation is running"));
        }
        *saving = Some(tool.cancel.clone());
    }
    app.quiet();
    let opt = Options { keep_time: app.settings().keep_time, ..Default::default() };
    let result = save::run(&tool, &plan.files, &app.backups, &opt, &|done, total| {
        let _ = window.emit("progress", json!({ "phase": "save", "done": done, "total": total }));
    });
    // Files can keep their size and time, so what was known about them is dropped.
    forget(&app, plan.files.iter().map(|f| &f.path));
    *app.saving.lock().unwrap() = None;
    result.map_err(fail)
}

#[derive(Serialize)]
struct Written {
    summary: Summary,
    /// The written files as they are now.
    facts: Vec<Facts>,
}

/// Writes small edits at once, without a review: stars, flags, labels, keywords and positions set by hand.
/// Zones and clocks are never written here, they wait for the review.
#[tauri::command(async)]
fn write_now(window: AppHandle, app: State<App>, request: Request) -> Result<Written, Fail> {
    let files: HashSet<PathBuf> =
        request.positions.iter().map(|p| p.0.clone()).chain(request.keywords.iter().map(|k| k.0.clone())).chain(request.marks.iter().map(|m| m.0.clone()))
        .chain(request.texts.iter().map(|t| t.0.clone()))
        .collect();
    let request = Request { add_zones: false, zones_for: None, fixes: vec![], ..request };
    let mut plan = app.plan(&request);
    plan::only(&mut plan, &files);
    let tool = app.exiftool();
    {
        let mut saving = app.saving.lock().unwrap();
        if saving.is_some() {
            return Err(internal("another operation is running"));
        }
        *saving = Some(tool.cancel.clone());
    }
    app.quiet();
    let opt = Options { keep_time: app.settings().keep_time, quick: true };
    let result = save::run(&tool, &plan.files, &app.backups, &opt, &|_, _| {});
    forget(&app, plan.files.iter().map(|f| &f.path));
    *app.saving.lock().unwrap() = None;
    let summary = result.map_err(fail)?;
    let touched: Vec<PathBuf> = plan.files.iter().map(|f| f.path.clone()).collect();
    let facts = app.read(&window, &app.exiftool(), &touched, "write")?;
    Ok(Written { summary, facts })
}

fn forget<'a>(app: &App, files: impl Iterator<Item = &'a PathBuf>) {
    let files: Vec<&PathBuf> = files.collect();
    {
        let mut known = app.known.lock().unwrap();
        for f in &files {
            known.remove(*f);
        }
    }
    if let Some(c) = app.answers.lock().unwrap().clone() {
        c.forget(files);
    }
}

/// Moves photos of the open folder, each given by its files, into another folder.
#[tauri::command(async)]
fn move_photos(window: AppHandle, app: State<App>, items: Vec<Vec<PathBuf>>, to: PathBuf) -> Result<Moved, Fail> {
    {
        let open = app.open.lock().unwrap();
        if items.iter().flatten().any(|f| !open.contains(f)) {
            return Err(internal("not in the folder"));
        }
    }
    let stop = Arc::new(AtomicBool::new(false));
    {
        let mut saving = app.saving.lock().unwrap();
        if saving.is_some() {
            return Err(internal("another operation is running"));
        }
        *saving = Some(stop.clone());
    }
    // Windows does not move a file that ExifTool is just reading.
    app.reading.lock().unwrap().store(true, Relaxed);
    app.quiet();
    let result = moving::run(&items, &to, &|| stop.load(Relaxed), &|done, total| {
        let _ = window.emit("progress", json!({ "phase": "move", "done": done, "total": total }));
    });
    forget(&app, items.iter().flatten());
    *app.reviewed.lock().unwrap() = None;
    *app.saving.lock().unwrap() = None;
    if let Ok(r) = &result {
        *app.moved.lock().unwrap() = r.files.clone();
    }
    result.map_err(fail)
}

/// Takes the last move back.
#[tauri::command(async)]
fn undo_move(app: State<App>) -> Result<Vec<photo_core::save::Issue>, Fail> {
    if app.saving.lock().unwrap().is_some() {
        return Err(internal("another operation is running"));
    }
    let files = std::mem::take(&mut *app.moved.lock().unwrap());
    app.reading.lock().unwrap().store(true, Relaxed);
    app.quiet();
    forget(&app, files.iter().map(|f| &f.1));
    Ok(moving::back(&files))
}

impl App {
    /// Puts files or folders into the trash of the system, all of them or none where the system allows.
    fn discard(&self, paths: &[PathBuf]) -> std::io::Result<()> {
        if let Some(bin) = &self.test_trash {
            std::fs::create_dir_all(bin)?;
            for p in paths {
                let mut to = bin.join(p.file_name().unwrap_or_default());
                while to.exists() {
                    to = bin.join(format!("_{}", to.file_name().unwrap_or_default().to_string_lossy()));
                }
                std::fs::rename(p, to)?;
            }
            return Ok(());
        }
        trash::delete_all(paths).map_err(|e| std::io::Error::other(e.to_string()))
    }

    /// Runs `work` while nothing else reads or writes files.
    fn alone<T>(&self, work: impl FnOnce() -> T) -> Result<T, Fail> {
        {
            let mut saving = self.saving.lock().unwrap();
            if saving.is_some() {
                return Err(internal("another operation is running"));
            }
            *saving = Some(Arc::new(AtomicBool::new(false)));
        }
        // Windows does not delete or rename what ExifTool is just reading.
        self.reading.lock().unwrap().store(true, Relaxed);
        self.quiet();
        let r = work();
        *self.reviewed.lock().unwrap() = None;
        *self.saving.lock().unwrap() = None;
        Ok(r)
    }
}

/// Puts photos of the open folder, each given by its files, into the trash with their sidecars.
#[tauri::command(async)]
fn delete_photos(window: AppHandle, app: State<App>, items: Vec<Vec<PathBuf>>) -> Result<moving::Deleted, Fail> {
    {
        let open = app.open.lock().unwrap();
        if items.iter().flatten().any(|f| !open.contains(f)) {
            return Err(internal("not in the folder"));
        }
    }
    let r = app.alone(|| {
        moving::delete(&items, &|files| app.discard(files), &|done, total| {
            let _ = window.emit("progress", json!({ "phase": "delete", "done": done, "total": total }));
        })
    })?;
    forget(&app, items.iter().flatten());
    Ok(r)
}

/// Folders that the settings name, moved along with a folder that got another name or went away.
fn follow(s: &mut Settings, old: &Path, new: Option<&Path>) {
    let old_key = zone::folder_key(old);
    let inside = |p: &str| Path::new(&zone::folder_key(Path::new(p))).starts_with(&old_key);
    let moved = |p: &str| new.and_then(|n| moving::moved_path(p, old, n));
    let one = |p: &mut String| {
        if inside(p) {
            *p = moved(p).unwrap_or_default();
        }
    };
    one(&mut s.folder);
    one(&mut s.map_folder);
    one(&mut s.phone_folder);
    s.favorites = s.favorites.iter().filter_map(|f| if inside(f) { moved(f) } else { Some(f.clone()) }).collect();
    s.zones = std::mem::take(&mut s.zones).into_iter().filter_map(|(f, z)| if inside(&f) { moved(&f).map(|m| (m, z)) } else { Some((f, z)) }).collect();
}

/// Gives a folder another name; favorites and zones go with it.
#[tauri::command(async)]
fn rename_folder(app: State<App>, path: PathBuf, name: String) -> Result<(PathBuf, Settings), Fail> {
    if !moving::good_name(&name) {
        return Err(json!({ "code": "badName" }));
    }
    let to = app.alone(|| moving::rename_dir(&path, &name))?.map_err(fail)?;
    app.known.lock().unwrap().retain(|f, _| !f.starts_with(&path));
    let s = app.change(|s| follow(s, &path, Some(&to)))?;
    Ok((to, s))
}

/// Puts a folder with everything in it into the trash.
#[tauri::command(async)]
fn delete_folder(app: State<App>, path: PathBuf) -> Result<Settings, Fail> {
    if path.parent().is_none() || !path.is_dir() {
        return Err(internal("not a folder"));
    }
    app.alone(|| app.discard(std::slice::from_ref(&path)))?.map_err(|e| json!({ "code": "io", "path": path, "text": e.to_string() }))?;
    app.known.lock().unwrap().retain(|f, _| !f.starts_with(&path));
    app.change(|s| follow(s, &path, None))
}

/// How many files a folder holds with its subfolders, up to `most`; asked before it is deleted.
#[tauri::command(async)]
fn count_files(path: PathBuf) -> usize {
    fn walk(p: &Path, n: &mut usize) {
        let Ok(entries) = std::fs::read_dir(p) else { return };
        for e in entries.flatten() {
            if *n >= 100_000 {
                return;
            }
            match e.file_type() {
                Ok(t) if t.is_dir() => walk(&e.path(), n),
                Ok(_) => *n += 1,
                _ => {}
            }
        }
    }
    let mut n = 0;
    walk(&path, &mut n);
    n
}

/// Makes a new folder and returns its path.
#[tauri::command(async)]
fn make_folder(parent: PathBuf, name: String) -> Result<PathBuf, Fail> {
    if !moving::good_name(&name) {
        return Err(json!({ "code": "badName" }));
    }
    moving::make_dir(&parent, &name).map_err(fail)
}

#[tauri::command(async)]
fn cancel(app: State<App>) {
    app.reading.lock().unwrap().store(true, Relaxed);
    if let Some(c) = &*app.saving.lock().unwrap() {
        c.store(true, Relaxed);
    }
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct Suggested {
    found: Vec<Suggestion>,
    /// Photos of the phone that have a position.
    known: usize,
    online_only: usize,
}

/// Looks for positions among photos from a phone.
#[tauri::command(async)]
fn suggest(window: AppHandle, app: State<App>, folder: Option<PathBuf>, minutes: u32) -> Result<Suggested, Fail> {
    let Some(folder) = folder else {
        // Photos of the favorite folders; only what is new or changed since the last time is read.
        // While the map reads photos, what it knows already has to do.
        let _ = scan(&window, &app, &roots(&app));
        let phone = app.library.lock().unwrap().witnesses(&roots(&app));
        let s = app.change(|s| {
            s.phone_library = true;
            s.phone_minutes = minutes;
        })?;
        return Ok(suggested(&app, &s, &phone, minutes, 0));
    };
    let l = folder::list(&folder, true).map_err(|e| json!({ "code": "io", "path": folder, "text": e.to_string() }))?;
    let tool = app.exiftool();
    *app.reading.lock().unwrap() = tool.cancel.clone();
    let files: Vec<PathBuf> = l.items.into_iter().flat_map(|i| i.files).collect();
    let phone = app.read(&window, &tool, &files, "phone")?;
    let s = app.change(|s| {
        s.phone_folder = folder.display().to_string();
        s.phone_library = false;
        s.phone_minutes = minutes;
    })?;
    Ok(suggested(&app, &s, &phone, minutes, l.online_only))
}

fn suggested(app: &App, s: &Settings, phone: &[Facts], minutes: u32, online_only: usize) -> Suggested {
    let photos: Vec<Facts> = {
        let (known, open) = (app.known.lock().unwrap(), app.open.lock().unwrap());
        open.iter().filter_map(|f| known.get(f).cloned()).collect()
    };
    let moment = |f: &Facts| {
        let z = zone::of_folder(f.path.parent()?, &s.zones, &s.default_zone);
        f.moment(&zone::find(&z.id)?, s.twice, s.video)
    };
    Suggested { found: nearby::suggest(&photos, moment, phone, minutes), known: phone.iter().filter(|f| f.point.is_some()).count(), online_only }
}

fn roots(app: &App) -> Vec<PathBuf> {
    // The same folder written with another separator at the end is one folder.
    app.settings().favorites.iter().map(|r| Path::new(r).components().collect()).collect()
}

/// The folders of the map: the one folder that was chosen, otherwise the favorite folders.
fn map_roots(app: &App, folder: Option<PathBuf>) -> Vec<PathBuf> {
    folder.map_or_else(|| roots(app), |f| vec![f.components().collect()])
}

/// What is known about the photos of a folder and its subfolders, without reading any photo.
#[tauri::command(async)]
fn library(app: State<App>, folder: Option<PathBuf>) -> Overview {
    app.library.lock().unwrap().overview(&map_roots(&app, folder))
}

/// A folder and its subfolders, or without one the whole archive, that is the favorite folders:
/// what is missing in each folder, and all keywords.
#[tauri::command(async)]
fn archive(app: State<App>, folder: Option<PathBuf>) -> Archive {
    app.library.lock().unwrap().archive(&map_roots(&app, folder))
}

/// Looks for new and changed photos in a folder and its subfolders, or in the favorite folders.
#[tauri::command(async)]
fn scan_library(window: AppHandle, app: State<App>, folder: Option<PathBuf>) -> Result<Scan, Fail> {
    let roots = map_roots(&app, folder);
    scan(&window, &app, &roots)
}

fn scan(window: &AppHandle, app: &App, roots: &[PathBuf]) -> Result<Scan, Fail> {
    let tool = app.exiftool();
    {
        let mut scanning = app.scanning.lock().unwrap();
        if scanning.is_some() {
            return Err(internal("another operation is running"));
        }
        *scanning = Some(tool.cancel.clone());
    }
    // The map stays usable meanwhile, so the scan works on its own copy.
    let mut library = Library::load(&app.library_file);
    let last = Mutex::new(Instant::now());
    let cache = app.answers(&tool);
    let result = library.scan(&tool, Some(&cache), roots, &|done, total| {
        let mut last = last.lock().unwrap();
        if last.elapsed().as_millis() > 100 {
            *last = Instant::now();
            let _ = window.emit("progress", json!({ "phase": "library", "done": done, "total": total }));
        }
    });
    if library.has() || result.is_ok() {
        *app.library.lock().unwrap() = library;
    }
    *app.scanning.lock().unwrap() = None;
    result.map_err(fail)
}

#[tauri::command(async)]
fn stop_scan(app: State<App>) {
    app.stop_scan();
}

#[tauri::command(async)]
fn backups(app: State<App>) -> Vec<Set> {
    app.backups.sets()
}

#[tauri::command(async)]
fn undo(window: AppHandle, app: State<App>, id: String) -> Result<Undone, Fail> {
    {
        let mut saving = app.saving.lock().unwrap();
        if saving.is_some() {
            return Err(internal("another operation is running"));
        }
        *saving = Some(Default::default());
    }
    app.quiet();
    let r = app.backups.undo(&id, &|done, total| {
        let _ = window.emit("progress", json!({ "phase": "undo", "done": done, "total": total }));
    });
    app.known.lock().unwrap().clear();
    if let Ok(u) = &r {
        forget(&app, u.paths.iter());
    }
    *app.saving.lock().unwrap() = None;
    r.map_err(fail)
}

/// Deletes backups that are older or more than the settings allow. Nothing while a save or an undo runs.
fn prune(app: &App) -> Pruned {
    {
        let mut saving = app.saving.lock().unwrap();
        if saving.is_some() {
            return Pruned::default();
        }
        *saving = Some(Default::default());
    }
    let s = app.settings();
    let now = std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).unwrap_or_default().as_secs();
    let r = app.backups.prune(&Keep { days: s.backup_days, bytes: u64::from(s.backup_gb) << 30, now });
    *app.saving.lock().unwrap() = None;
    r
}

#[tauri::command(async)]
fn prune_backups(app: State<App>) -> Pruned {
    prune(&app)
}

#[tauri::command(async)]
fn clear_backups(app: State<App>) -> Result<(), Fail> {
    if app.saving.lock().unwrap().is_some() {
        return Err(internal("another operation is running"));
    }
    app.backups.clear().map_err(fail)
}

#[tauri::command(async)]
fn pick_folder(window: AppHandle, start: Option<String>) -> Option<PathBuf> {
    let mut d = window.dialog().file();
    if let Some(s) = start.filter(|s| Path::new(s).is_dir()) {
        d = d.set_directory(s);
    }
    d.blocking_pick_folder()?.into_path().ok()
}

/// Adds keywords to the library.
#[tauri::command(async)]
fn learn_keywords(app: State<App>, paths: Vec<String>) -> Result<Settings, Fail> {
    app.change(|s| keywords::merge(&mut s.keywords, paths))
}

/// Removes a keyword and the ones under it from the library; photos keep theirs.
#[tauri::command(async)]
fn forget_keyword(app: State<App>, path: String) -> Result<Settings, Fail> {
    app.change(|s| keywords::remove(&mut s.keywords, &path))
}

/// Renames a keyword and the ones under it in the library; `to` empty removes them.
#[tauri::command(async)]
fn rename_keyword(app: State<App>, from: String, to: String) -> Result<Settings, Fail> {
    app.change(|s| {
        let renamed = keywords::rename(&s.keywords, &from, &to);
        s.keywords.clear();
        keywords::merge(&mut s.keywords, renamed);
        s.recent_keywords = keywords::rename(&s.recent_keywords, &from, &to);
    })
}

/// Adds the keywords from a file that Lightroom Classic exported.
#[tauri::command(async)]
fn import_keywords(window: AppHandle, app: State<App>) -> Result<Option<(Settings, usize)>, Fail> {
    let Some(path) = window.dialog().file().add_filter("Lightroom", &["txt"]).blocking_pick_file().and_then(|p| p.into_path().ok()) else { return Ok(None) };
    let data = std::fs::read(&path).map_err(|e| json!({ "code": "io", "path": path, "text": e.to_string() }))?;
    let found = keywords::import(&String::from_utf8_lossy(&data));
    let before = app.settings().keywords.len();
    let s = app.change(|s| keywords::merge(&mut s.keywords, found))?;
    let added = s.keywords.len() - before;
    Ok(Some((s, added)))
}

/// Adds the keywords of the photos in a folder and its subfolders. Nothing is written to the photos.
#[tauri::command(async)]
fn learn_from_folder(window: AppHandle, app: State<App>, start: Option<String>) -> Result<Option<(Settings, usize)>, Fail> {
    let mut d = window.dialog().file();
    if let Some(s) = start.filter(|s| Path::new(s).is_dir()) {
        d = d.set_directory(s);
    }
    let Some(path) = d.blocking_pick_folder().and_then(|p| p.into_path().ok()) else { return Ok(None) };
    let l = folder::list(&path, true).map_err(|e| json!({ "code": "io", "path": path, "text": e.to_string() }))?;
    let files: Vec<PathBuf> = l.items.into_iter().flat_map(|i| i.files).collect();
    let tool = app.exiftool();
    let last = Mutex::new(Instant::now());
    let cache = app.answers(&tool);
    let found = facts::read(&tool, Some(&cache), &files, &|done| {
        let mut last = last.lock().unwrap();
        if last.elapsed().as_millis() > 100 {
            *last = Instant::now();
            let _ = window.emit("progress", json!({ "phase": "keywords", "done": done, "total": files.len() }));
        }
    })
    .map_err(fail)?;
    let n = app.learn(&found);
    Ok(Some((app.settings(), n)))
}

/// Saves the library in the format that Lightroom Classic imports.
#[tauri::command(async)]
fn export_keywords(window: AppHandle, app: State<App>) -> Result<Option<PathBuf>, Fail> {
    let Some(path) = window.dialog().file().add_filter("Lightroom", &["txt"]).set_file_name("Shotcase keywords.txt").blocking_save_file().and_then(|p| p.into_path().ok()) else { return Ok(None) };
    std::fs::write(&path, keywords::export(&app.settings().keywords)).map_err(|e| json!({ "code": "io", "path": path, "text": e.to_string() }))?;
    Ok(Some(path))
}

#[tauri::command(async)]
fn pick_file(window: AppHandle) -> Option<PathBuf> {
    window.dialog().file().blocking_pick_file()?.into_path().ok()
}

/// Opens a photo in the application that the user has for it.
#[tauri::command(async)]
fn open_file(app: State<App>, path: PathBuf) -> Result<(), Fail> {
    if !app.open.lock().unwrap().contains(&path) && !app.library.lock().unwrap().contains(&path) {
        return Err(internal("not in the folder"));
    }
    folder::show(&path).map_err(internal)
}

/// Opens photos in the editor chosen in the settings; only photos of the open folder or of the map.
#[tauri::command(async)]
fn edit_files(app: State<App>, paths: Vec<PathBuf>) -> Result<(), Fail> {
    {
        let (open, library) = (app.open.lock().unwrap(), app.library.lock().unwrap());
        if paths.is_empty() || paths.iter().any(|p| !open.contains(p) && !library.contains(p)) {
            return Err(internal("not in the folder"));
        }
    }
    let editor = PathBuf::from(app.settings().editor);
    folder::edit(&editor, &paths).map_err(|e| json!({ "code": "editor", "path": editor, "text": e.to_string() }))
}

/// Asks for the program to edit photos in.
#[tauri::command(async)]
fn pick_editor(window: AppHandle) -> Option<PathBuf> {
    let dialog = window.dialog().file();
    let dialog = if cfg!(windows) {
        dialog.add_filter("Program", &["exe"])
    } else if cfg!(target_os = "macos") {
        dialog.add_filter("Application", &["app"]).set_directory("/Applications")
    } else {
        dialog
    };
    dialog.blocking_pick_file()?.into_path().ok()
}

/// Opens the Microsoft Store at the extension that lets Windows play HEVC videos from phones.
#[tauri::command(async)]
fn get_hevc() -> Result<(), Fail> {
    if !cfg!(windows) {
        return Err(internal("only on Windows"));
    }
    folder::show(Path::new("ms-windows-store://pdp/?ProductId=9N4WGH0Z6VHQ")).map_err(internal)
}

/// Shows a photo in the file manager.
#[tauri::command(async)]
fn reveal_file(app: State<App>, path: PathBuf) -> Result<(), Fail> {
    if !app.open.lock().unwrap().contains(&path) && !app.library.lock().unwrap().contains(&path) {
        return Err(internal("not in the folder"));
    }
    folder::reveal(&path).map_err(internal)
}

#[tauri::command(async)]
fn find_cities(query: String) -> Vec<City> {
    cities::find(&query, 8)
}

/// The name of the town next to a place, offered for a favorite place.
#[tauri::command(async)]
fn nearest_city(lat: f64, lon: f64) -> Option<String> {
    cities::nearest(photo_core::Point::new(lat, lon)?, 15.0).map(|c| c.name)
}

#[tauri::command(async)]
fn set_unsaved(app: State<App>, unsaved: bool) {
    app.unsaved.store(unsaved, Relaxed);
}

/// Asks GitHub which release is the latest. Fails quietly without a connection; the UI then says nothing.
#[tauri::command(async)]
fn check_update() -> Result<update::Release, Fail> {
    // Tests answer from a server of their own.
    let url = std::env::var("PHOTOTOOLS_UPDATE_URL").unwrap_or_else(|_| update::LATEST.into());
    let http: ureq::Agent = ureq::Agent::config_builder()
        .timeout_global(Some(std::time::Duration::from_secs(10)))
        .user_agent(concat!("Shotcase/", env!("CARGO_PKG_VERSION")))
        .build()
        .into();
    let answer = http.get(&url).header("Accept", "application/vnd.github+json").call().and_then(|mut r| r.body_mut().read_to_string()).map_err(internal)?;
    update::latest(&answer, env!("CARGO_PKG_VERSION")).ok_or_else(|| internal("no release"))
}

/// Opens the page of a release in the browser; no other address is opened.
#[tauri::command(async)]
fn open_release(url: String) -> Result<(), Fail> {
    if !update::is_release_page(&url) {
        return Err(internal("not a page of a release"));
    }
    folder::show(Path::new(&url)).map_err(internal)
}

/// Where a panic of the last run is written down, for the next report of a problem.
static CRASH_FILE: std::sync::OnceLock<PathBuf> = std::sync::OnceLock::new();

/// What a report of a problem says about the computer, with names of folders and files taken out.
#[tauri::command(async)]
fn report_info(app: State<App>, log: Vec<String>) -> Value {
    let log: Vec<String> = log.iter().map(|l| report::hide_paths(l)).collect();
    let crash = CRASH_FILE.get().and_then(|f| std::fs::read_to_string(f).ok()).map(|t| report::hide_paths(&t));
    json!({
        "version": env!("CARGO_PKG_VERSION"),
        "os": format!("{} {}", std::env::consts::OS, std::env::consts::ARCH),
        "webview": tauri::webview_version().unwrap_or_default(),
        "exiftool": app.exiftool().version(),
        "crash": crash,
        "log": log,
    })
}

/// The licence of the map, which OpenStreetMap asks to link to.
#[tauri::command(async)]
fn open_map_licence() -> Result<(), Fail> {
    folder::show(Path::new("https://www.openstreetmap.org/copyright")).map_err(internal)
}

/// Shotcase stopped the last time and nobody reported it yet.
#[tauri::command(async)]
fn crashed() -> bool {
    CRASH_FILE.get().is_some_and(|f| f.exists())
}

/// Opens the form of a new GitHub issue in the browser; the user sends it there, or not.
#[tauri::command(async)]
fn open_issue(title: String, body: String) -> Result<(), Fail> {
    let url = report::issue_url(&title, &body);
    if !report::is_issue_url(&url) {
        return Err(internal("not an issue of Shotcase"));
    }
    folder::show(Path::new(&url)).map_err(internal)?;
    // Reported: the next report does not bring it up again.
    if let Some(f) = CRASH_FILE.get() {
        let _ = std::fs::remove_file(f);
    }
    Ok(())
}

/// Writes a panic down; the window can be gone by then.
fn remember_panics(file: PathBuf) {
    let _ = CRASH_FILE.set(file.clone());
    let before = std::panic::take_hook();
    std::panic::set_hook(Box::new(move |info| {
        let what = info.payload().downcast_ref::<&str>().map(|s| s.to_string()).or_else(|| info.payload().downcast_ref::<String>().cloned()).unwrap_or_default();
        let at = info.location().map(|l| format!("{}:{}", l.file(), l.line())).unwrap_or_default();
        let now = std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).unwrap_or_default().as_secs();
        let thread = std::thread::current().name().unwrap_or("?").to_string();
        let _ = std::fs::write(&file, format!("Shotcase {} stopped at {now} (seconds since 1970)\nthread {thread} at {at}\n{what}\n", env!("CARGO_PKG_VERSION")));
        before(info);
    }));
}

#[tauri::command]
fn quit(app: AppHandle) {
    app.exit(0);
}

fn decode(s: &str) -> Option<String> {
    let mut out = vec![];
    let mut b = s.bytes();
    while let Some(c) = b.next() {
        if c != b'%' {
            out.push(c);
            continue;
        }
        let hex = [b.next()?, b.next()?];
        out.push(u8::from_str_radix(std::str::from_utf8(&hex).ok()?, 16).ok()?);
    }
    String::from_utf8(out).ok()
}

fn main() {
    tauri::Builder::default()
        .plugin(tauri_plugin_dialog::init())
        .register_asynchronous_uri_scheme_protocol("pt", |ctx, request, responder| {
            let path = decode(request.uri().path().trim_start_matches('/')).unwrap_or_default();
            let pictures = &ctx.app_handle().state::<App>().pictures;
            match path.strip_prefix("video/") {
                Some(file) => {
                    let range = request.headers().get(tauri::http::header::RANGE).and_then(|r| r.to_str().ok()).map(str::to_string);
                    pictures.video(PathBuf::from(file), range, responder)
                }
                None => pictures.answer(&path, responder),
            }
        })
        .setup(|app| {
            // Tests keep everything in a folder of their own.
            let test = std::env::var_os("PHOTOTOOLS_DIR").map(PathBuf::from);
            let test_trash = test.as_ref().map(|d| d.join("trash"));
            // The folders keep the old name of the program (PhotoTools), so that settings, favorites, keywords
            // and caches of earlier versions stay. The identifier in tauri.conf.json stays for the same reason.
            let config = test.clone().map_or_else(|| app.path().config_dir().map(|d| d.join("PhotoTools")), Ok)?;
            let data = test.map_or_else(|| app.path().local_data_dir().map(|d| d.join("PhotoTools")), Ok)?;
            let store = Store { path: config.join("config.json"), old: Some(config.join("settings.json")) };
            let settings = store.load();
            let _ = std::fs::create_dir_all(&data);
            remember_panics(data.join("last-crash.txt"));
            let handle = app.handle().clone();
            app.manage(App {
                settings: Mutex::new(settings),
                store,
                backups: Backups::new(data.join("backups")),
                pictures: Pictures::new(&data.join("cache"), move || handle.state::<App>().exiftool()),
                known: Default::default(),
                open: Default::default(),
                reviewed: Default::default(),
                reading: Default::default(),
                saving: Default::default(),
                library: Mutex::new(Library::load(&data.join("library.json"))),
                library_file: data.join("library.json"),
                answers: Default::default(),
                answers_dir: data.join("cache").join("facts"),
                scanning: Default::default(),
                unsaved: Default::default(),
                moved: Default::default(),
                test_trash,
            });
            let config = app.config().app.windows[0].clone();
            #[allow(unused_mut)]
            let mut window = WebviewWindowBuilder::from_config(app.handle(), &config)?;
            #[cfg(windows)]
            if let Ok(args) = std::env::var("PHOTOTOOLS_BROWSER_ARGS") {
                window = window.additional_browser_args(&args);
            }
            window.build()?;
            let handle = app.handle().clone();
            std::thread::spawn(move || prune(&handle.state::<App>()));
            Ok(())
        })
        .on_window_event(|window, event| {
            if let WindowEvent::CloseRequested { api, .. } = event {
                let app = window.state::<App>();
                if app.saving.lock().unwrap().is_some() || app.unsaved.load(Relaxed) {
                    api.prevent_close();
                    let _ = window.emit("close-requested", ());
                }
            }
        })
        .invoke_handler(tauri::generate_handler![
            start, archive, exiftool_version, set_settings, set_zone, list_dirs, open_folder, read_folder, make_plan, review, save, cancel, suggest, library, scan_library,
            stop_scan, backups, undo, prune_backups, clear_backups, pick_folder, pick_file, open_file, edit_files, pick_editor, reveal_file, get_hevc, find_cities, nearest_city, set_unsaved, quit, report_info, open_issue, crashed, open_map_licence,
            learn_keywords, forget_keyword, write_now, import_keywords, export_keywords, learn_from_folder, move_photos, undo_move, make_folder,
            delete_photos, rename_folder, delete_folder, count_files, rename_keyword, check_update, open_release
        ])
        .run(tauri::generate_context!())
        .expect("cannot start the application");
}

#[cfg(test)]
mod tests {
    #[test]
    fn addresses() {
        assert_eq!(super::decode("thumb/C%3A%5CL%C3%A9to%20100%25%2F1.jpg").unwrap(), "thumb/C:\\Léto 100%/1.jpg");
        assert_eq!(super::decode("a%2"), None);
        assert_eq!(super::decode("a%zz"), None);
    }
}
