//! Reporting a problem: a GitHub issue that the user sends from the browser with an account of their own.
//!
//! The application holds no key to GitHub and sends nothing by itself. What goes into the issue is shown to the user
//! first, and names of folders and files are taken out of the technical details.

/// The form of a new issue of this project.
pub const NEW_ISSUE: &str = "https://github.com/Ma1984/phototools/issues/new";
/// Browsers and GitHub refuse much longer addresses.
const MOST: usize = 7000;

/// Replaces paths of files and folders with `<path>`, so that names of photos and folders stay at home.
///
/// A path starts with a drive (`C:\`), two backslashes (`\\server`), `~/` or a `/` that another `/` follows, and
/// goes on until a quote, a line break or the end. A path inside quotes may contain spaces; outside it ends at a
/// space followed by something that no longer looks like a part of it.
pub fn hide_paths(text: &str) -> String {
    let chars: Vec<char> = text.chars().collect();
    let mut out = String::new();
    let mut i = 0;
    while i < chars.len() {
        let before = if i == 0 { ' ' } else { chars[i - 1] };
        let starts = matches!(before, ' ' | '\t' | '\n' | '"' | '\'' | '(' | '[' | '=' | '`' | '«' | '„' | '“')
            && (is_drive(&chars[i..]) || chars[i..].starts_with(&['\\', '\\']) || chars[i..].starts_with(&['~', '/']) || (chars[i] == '/' && chars[i + 1..].iter().take_while(|c| !c.is_whitespace()).any(|&c| c == '/')));
        if !starts {
            out.push(chars[i]);
            i += 1;
            continue;
        }
        let quoted = matches!(before, '"' | '\'' | '`' | '„' | '“' | '«');
        let mut j = i;
        while j < chars.len() {
            let c = chars[j];
            if matches!(c, '"' | '\'' | '`' | '\n' | '\r' | '“' | '”' | '»') {
                break;
            }
            if c.is_whitespace() && !quoted {
                break;
            }
            // "…\photo.jpg: no room" or "…/a.jpg, …": the path ends before the punctuation.
            if matches!(c, ':' | ',' | ';' | ')') && chars.get(j + 1).is_none_or(|n| n.is_whitespace()) {
                break;
            }
            j += 1;
        }
        out.push_str("<path>");
        i = j;
    }
    out
}

fn is_drive(c: &[char]) -> bool {
    c.len() >= 3 && c[0].is_ascii_alphabetic() && c[1] == ':' && (c[2] == '\\' || c[2] == '/')
}

fn encode(text: &str) -> String {
    let mut out = String::new();
    for b in text.bytes() {
        if b.is_ascii_alphanumeric() || b"-_.~".contains(&b) {
            out.push(b as char);
        } else {
            out.push_str(&format!("%{b:02X}"));
        }
    }
    out
}

/// The address that opens a new issue with this title and text. A text too long for an address is cut short and
/// says so; the whole of it is on the clipboard too.
pub fn issue_url(title: &str, body: &str) -> String {
    let title: String = title.trim().chars().take(200).collect();
    let mut body = body.to_string();
    let url = |b: &str| format!("{NEW_ISSUE}?title={}&body={}", encode(&title), encode(b));
    if url(&body).len() > MOST {
        let cut = "\n\n…";
        let mut chars: Vec<char> = body.chars().collect();
        while !chars.is_empty() && url(&(chars.iter().collect::<String>() + cut)).len() > MOST {
            let less = (chars.len() / 10).max(1);
            chars.truncate(chars.len() - less);
        }
        body = chars.into_iter().collect::<String>() + cut;
    }
    url(&body)
}

/// Only the form of a new issue of this project is ever opened.
pub fn is_issue_url(url: &str) -> bool {
    url.strip_prefix(NEW_ISSUE).is_some_and(|rest| rest.starts_with('?') && rest.bytes().all(|b| b.is_ascii_alphanumeric() || b"?&=%-_.~".contains(&b)))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn paths_are_hidden() {
        let cases = [
            (r"Cannot write C:\Users\Jana\Pictures\2024\IMG_0001.JPG: access denied", "Cannot write <path>: access denied"),
            (r#"File "D:\Fotky z dovolené\a b.jpg" is locked"#, r#"File "<path>" is locked"#),
            ("read /home/jana/Photos/x.orf failed", "read <path> failed"),
            ("in ~/Pictures/a.jpg, b", "in <path>, b"),
            (r"\\nas\photos\2020 is offline", r"<path> is offline"),
            // Places in the source of PhotoTools are no secret.
            ("at core/src/save.rs:120:5", "at core/src/save.rs:120:5"),
            ("ExifTool 13.10, Windows 11", "ExifTool 13.10, Windows 11"),
            ("1/250 s and 3/4", "1/250 s and 3/4"),
            ("see https://github.com/Ma1984", "see https://github.com/Ma1984"),
            ("", ""),
        ];
        for (text, want) in cases {
            assert_eq!(hide_paths(text), want, "{text}");
        }
    }

    #[test]
    fn address_of_an_issue() {
        let u = issue_url("Crash – on save", "It stopped.\nTwice & more");
        assert_eq!(u, "https://github.com/Ma1984/phototools/issues/new?title=Crash%20%E2%80%93%20on%20save&body=It%20stopped.%0ATwice%20%26%20more");
        assert!(is_issue_url(&u));
        let long = issue_url("x", &"ř".repeat(10_000));
        assert!(long.len() <= MOST && long.ends_with("%E2%80%A6"));
        assert!(is_issue_url(&long));
    }

    #[test]
    fn only_issues_of_this_project_open() {
        for bad in [
            "https://github.com/Ma1984/phototools/issues/new",
            "https://github.com/other/phototools/issues/new?title=a",
            "https://github.com/Ma1984/phototools/issues/newx?title=a",
            "https://github.com/Ma1984/phototools/issues/new?title=a b",
            "file:///C:/Windows/system32/calc.exe",
        ] {
            assert!(!is_issue_url(bad), "{bad}");
        }
    }
}
