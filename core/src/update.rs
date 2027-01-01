//! Tells whether a newer PhotoTools is out. Nothing is downloaded or installed: the user only gets a link.

use serde::Serialize;

/// Where GitHub says which release is the latest one. Drafts and pre-releases never are.
pub const LATEST: &str = "https://api.github.com/repos/Ma1984/phototools/releases/latest";
/// The page of all releases; the link of a release must lie below it.
pub const RELEASES: &str = "https://github.com/Ma1984/phototools/releases/";

#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct Release {
    /// Such as `0.14.0`, without the `v`.
    pub version: String,
    /// The page of the release on GitHub.
    pub url: String,
    /// The release is newer than the running application.
    pub newer: bool,
}

/// `v1.2.3` or `1.2.3` as numbers; anything after a `-` or `+` (a pre-release) is not a version to offer.
pub fn version(text: &str) -> Option<(u64, u64, u64)> {
    let text = text.trim();
    let text = text.strip_prefix(['v', 'V']).unwrap_or(text);
    let mut parts = text.split('.').map(|p| if p.is_empty() || !p.bytes().all(|b| b.is_ascii_digit()) { None } else { p.parse().ok() });
    let v = (parts.next()??, parts.next()??, parts.next()??);
    parts.next().is_none().then_some(v)
}

/// Reads the answer of GitHub to `LATEST`. An answer that is not a proper release gives `None`.
pub fn latest(answer: &str, current: &str) -> Option<Release> {
    let v: serde_json::Value = serde_json::from_str(answer).ok()?;
    if v["draft"].as_bool() == Some(true) || v["prerelease"].as_bool() == Some(true) {
        return None;
    }
    let tag = v["tag_name"].as_str()?;
    let (a, b, c) = version(tag)?;
    let number = format!("{a}.{b}.{c}");
    // Only a page of this project is ever opened, whatever the answer says.
    let url = v["html_url"].as_str().filter(|u| is_release_page(u)).map_or_else(|| format!("{RELEASES}tag/{tag}"), str::to_string);
    if !is_release_page(&url) {
        return None;
    }
    Some(Release { newer: version(current).is_some_and(|now| (a, b, c) > now), version: number, url })
}

/// A page of a release of PhotoTools on GitHub, safe to open in the browser.
pub fn is_release_page(url: &str) -> bool {
    url.strip_prefix(RELEASES).is_some_and(|rest| !rest.is_empty() && rest.bytes().all(|b| b.is_ascii_alphanumeric() || b"/._-".contains(&b)) && !rest.contains(".."))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn versions() {
        assert_eq!(version("v0.13.0"), Some((0, 13, 0)));
        assert_eq!(version("1.2.30"), Some((1, 2, 30)));
        assert_eq!(version(" V2.0.1 "), Some((2, 0, 1)));
        for bad in ["", "v", "1.2", "1.2.3.4", "1.2.x", "1.2.3-beta", "1..3", "-1.2.3", "1.2.+3"] {
            assert_eq!(version(bad), None, "{bad}");
        }
    }

    fn answer(tag: &str, url: &str) -> String {
        serde_json::json!({ "tag_name": tag, "html_url": url, "draft": false, "prerelease": false }).to_string()
    }

    #[test]
    fn newer_or_not() {
        let url = "https://github.com/Ma1984/phototools/releases/tag/v0.14.0";
        let r = latest(&answer("v0.14.0", url), "0.13.0").unwrap();
        assert_eq!(r, Release { version: "0.14.0".into(), url: url.into(), newer: true });
        // Numbers, not text: 0.10 is after 0.9.
        assert!(latest(&answer("v0.10.0", url), "0.9.5").unwrap().newer);
        assert!(!latest(&answer("v0.13.0", url), "0.13.0").unwrap().newer);
        assert!(!latest(&answer("0.12.9", url), "0.13.0").unwrap().newer);
        assert!(latest(&answer("1.0.0", url), "0.99.99").unwrap().newer);
    }

    #[test]
    fn strange_answers() {
        assert_eq!(latest("", "0.13.0"), None);
        assert_eq!(latest("<html>rate limit</html>", "0.13.0"), None);
        assert_eq!(latest(r#"{"message":"Not Found"}"#, "0.13.0"), None);
        assert_eq!(latest(&answer("nightly", RELEASES), "0.13.0"), None);
        let pre = serde_json::json!({ "tag_name": "v0.14.0", "prerelease": true }).to_string();
        assert_eq!(latest(&pre, "0.13.0"), None);
        // A link elsewhere is replaced by the page of the tag.
        let r = latest(&answer("v0.14.0", "https://example.com/evil"), "0.13.0").unwrap();
        assert_eq!(r.url, "https://github.com/Ma1984/phototools/releases/tag/v0.14.0");
        let r = latest(&serde_json::json!({ "tag_name": "v0.14.0" }).to_string(), "0.13.0").unwrap();
        assert_eq!(r.url, "https://github.com/Ma1984/phototools/releases/tag/v0.14.0");
    }

    #[test]
    fn pages() {
        assert!(is_release_page("https://github.com/Ma1984/phototools/releases/tag/v0.14.0"));
        assert!(is_release_page("https://github.com/Ma1984/phototools/releases/latest"));
        for bad in [
            "https://github.com/Ma1984/phototools/releases/",
            "https://github.com/Ma1984/phototools/releases/../../evil",
            "https://github.com/Ma1984/phototools/releases/tag/v1 & calc",
            "https://github.com.evil.com/Ma1984/phototools/releases/tag/v1",
            "http://github.com/Ma1984/phototools/releases/tag/v1",
            "file:///etc/passwd",
        ] {
            assert!(!is_release_page(bad), "{bad}");
        }
    }
}
