//! Runs ExifTool. Arguments go through a file, one per line, so that names in any language and long lists work the
//! same everywhere.

use crate::{Error, Result};
use std::ffi::OsString;
use std::io::{Read, Write};
use std::path::{Path, PathBuf};
use std::process::{Command, Stdio};
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering::Relaxed};
use std::sync::Arc;
use std::time::Duration;

#[derive(Clone, Debug)]
pub struct ExifTool {
    pub path: PathBuf,
    pub cancel: Arc<AtomicBool>,
}

#[derive(Debug, Default)]
pub struct Output {
    pub stdout: Vec<u8>,
    pub stderr: String,
}

/// Reading: UTF-8 names, plain numbers are asked for tag by tag with `#`.
pub const COMMON: [&str; 4] = ["-charset", "filename=utf8", "-api", "LargeFileSupport=1"];

impl ExifTool {
    pub fn new(path: impl Into<PathBuf>) -> ExifTool {
        ExifTool { path: path.into(), cancel: Default::default() }
    }

    pub fn version(&self) -> Option<String> {
        let out = self.command().arg("-ver").stdin(Stdio::null()).output().ok()?;
        let text = String::from_utf8_lossy(&out.stdout).trim().to_string();
        (out.status.success() && text.starts_with(|c: char| c.is_ascii_digit())).then_some(text)
    }

    fn command(&self) -> Command {
        let mut c = Command::new(&self.path);
        // The user's own ExifTool configuration must not change what is written.
        c.args(["-config", ""]);
        #[cfg(windows)]
        {
            use std::os::windows::process::CommandExt;
            c.creation_flags(0x0800_0000); // CREATE_NO_WINDOW
        }
        c
    }

    /// Runs one process. The exit code is not an error by itself: ExifTool also reports single files with it, so
    /// callers look at the results.
    pub fn run<S: AsRef<str>>(&self, args: &[S], folder: Option<&Path>) -> Result<Output> {
        let file = ArgFile::write(args)?;
        let mut cmd = self.command();
        cmd.arg("-@").arg(&file.0).stdin(Stdio::null()).stdout(Stdio::piped()).stderr(Stdio::piped());
        if let Some(dir) = folder {
            cmd.current_dir(dir);
        }
        let mut child = cmd.spawn().map_err(|_| Error::ExifToolMissing { path: self.path.display().to_string() })?;
        let (mut out, mut err) = (child.stdout.take().unwrap(), child.stderr.take().unwrap());
        // Both pipes are emptied at once, otherwise a full one would block ExifTool for good.
        let out = std::thread::spawn(move || {
            let mut v = Vec::new();
            out.read_to_end(&mut v).map(|_| v)
        });
        let err = std::thread::spawn(move || {
            let mut v = Vec::new();
            err.read_to_end(&mut v).map(|_| v)
        });
        loop {
            if self.cancel.load(Relaxed) {
                let _ = child.kill();
                let _ = child.wait();
                return Err(Error::Cancelled);
            }
            match child.try_wait() {
                Ok(Some(_)) => break,
                Ok(None) => std::thread::sleep(Duration::from_millis(5)),
                Err(e) => return Err(Error::ExifTool { text: e.to_string() }),
            }
        }
        let read = |t: std::thread::JoinHandle<std::io::Result<Vec<u8>>>| {
            t.join().ok().and_then(|r| r.ok()).ok_or(Error::ExifTool { text: "cannot read the output".into() })
        };
        Ok(Output { stdout: read(out)?, stderr: String::from_utf8_lossy(&read(err)?).into_owned() })
    }

    /// Reads tags of files as JSON objects. Files that ExifTool does not mention are missing in the result.
    pub fn json(&self, tags: &[&str], files: &[String], folder: Option<&Path>) -> Result<Vec<serde_json::Map<String, serde_json::Value>>> {
        if files.is_empty() {
            return Ok(vec![]);
        }
        let mut args: Vec<&str> = COMMON.to_vec();
        args.push("-json");
        args.extend(tags);
        args.extend(files.iter().map(String::as_str));
        let out = self.run(&args, folder)?;
        if out.stdout.iter().all(u8::is_ascii_whitespace) {
            // Nothing at all: either every file is gone or ExifTool itself is broken.
            return if out.stderr.contains("File not found") || out.stderr.is_empty() { Ok(vec![]) } else { Err(Error::ExifTool { text: out.stderr }) };
        }
        serde_json::from_slice(&out.stdout).map_err(|e| Error::ExifTool { text: format!("{e} {}", out.stderr) })
    }
}

/// Names that a line of the argument file cannot carry.
pub fn usable_name(path: &Path) -> bool {
    path.to_str().is_some_and(|p| !p.contains(['\n', '\r', '\0']))
}

struct ArgFile(PathBuf);

impl ArgFile {
    fn write<S: AsRef<str>>(args: &[S]) -> Result<ArgFile> {
        static NEXT: AtomicU64 = AtomicU64::new(0);
        let path = std::env::temp_dir().join(format!("phototools-{}-{}.args", std::process::id(), NEXT.fetch_add(1, Relaxed)));
        let file = ArgFile(path);
        let mut text = String::new();
        for a in args {
            let a = a.as_ref();
            debug_assert!(!a.contains(['\n', '\r']));
            text.push_str(a);
            text.push('\n');
        }
        std::fs::File::create(&file.0).and_then(|mut f| f.write_all(text.as_bytes())).map_err(|e| Error::io(&file.0, e))?;
        Ok(file)
    }
}

impl Drop for ArgFile {
    fn drop(&mut self) {
        let _ = std::fs::remove_file(&self.0);
    }
}

/// A path as an argument: absolute paths never look like an option or a comment line.
pub fn arg(path: &Path) -> String {
    path.to_string_lossy().into_owned()
}

/// Finds a program by its bare name: in `exiftool/` next to the application, next to it, then on the PATH.
pub fn locate(name: &str) -> PathBuf {
    let given = PathBuf::from(name);
    if given.components().count() != 1 {
        return given;
    }
    let mut dirs = vec![];
    if let Some(dir) = std::env::current_exe().ok().and_then(|p| p.parent().map(Path::to_path_buf)) {
        dirs.push(dir.join("exiftool"));
        dirs.push(dir);
    }
    dirs.extend(std::env::split_paths(&std::env::var_os("PATH").unwrap_or_default()));
    let mut file = OsString::from(name);
    if cfg!(windows) && given.extension().is_none() {
        file.push(".exe");
    }
    dirs.into_iter().map(|d| d.join(&file)).find(|p| p.is_file()).unwrap_or(given)
}
