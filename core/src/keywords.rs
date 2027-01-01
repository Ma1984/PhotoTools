//! Keywords as Lightroom Classic keeps them: a tree, written to photos both as a flat list and as paths.
//!
//! A keyword is stored here as its path, the names from the top of the tree joined by `|`, such as
//! `Animals|Birds|Blackbird`. Photos get the path in `lr:hierarchicalSubject` and every name on it in `dc:subject`,
//! which is what Lightroom Classic does and what programs without a tree, Lightroom among them, read.

/// Joins the names of a path.
pub const SEP: char = '|';

/// Cleans a path typed by a user or read from a file: no empty names, no spaces around them, no control characters.
/// `>` also separates names, as in Lightroom.
pub fn normalize(path: &str) -> Option<String> {
    let names: Vec<String> = path
        .split([SEP, '>'])
        .map(|n| n.chars().filter(|c| !c.is_control()).collect::<String>().split_whitespace().collect::<Vec<_>>().join(" "))
        .filter(|n| !n.is_empty())
        .collect();
    (!names.is_empty()).then(|| names.join(&SEP.to_string()))
}

/// The last name of a path.
pub fn leaf(path: &str) -> &str {
    path.rsplit(SEP).next().unwrap_or(path)
}

fn push_unique(out: &mut Vec<String>, s: String) {
    if !out.iter().any(|o| o == &s) {
        out.push(s);
    }
}

/// The keywords of a photo from what it stores: its paths, and the flat names that are not part of any path.
pub fn from_file(flat: &[String], paths: &[String]) -> Vec<String> {
    let mut out = vec![];
    for p in paths.iter().filter_map(|p| normalize(p)) {
        push_unique(&mut out, p);
    }
    let named: Vec<String> = out.iter().flat_map(|p| p.split(SEP).map(str::to_lowercase).collect::<Vec<_>>()).collect();
    for f in flat.iter().filter_map(|f| normalize(&f.replace(SEP, " "))) {
        if !named.contains(&f.to_lowercase()) {
            push_unique(&mut out, f);
        }
    }
    out
}

/// The flat list for `dc:subject`: every name on every path, once.
pub fn flat(paths: &[String]) -> Vec<String> {
    let mut out: Vec<String> = vec![];
    for name in paths.iter().flat_map(|p| p.split(SEP)) {
        if !out.iter().any(|o| o.to_lowercase() == name.to_lowercase()) {
            out.push(name.to_string());
        }
    }
    out
}

/// The same keywords, regardless of order and of letter case.
pub fn same(a: &[String], b: &[String]) -> bool {
    let key = |v: &[String]| {
        let mut v: Vec<String> = v.iter().map(|s| s.to_lowercase()).collect();
        v.sort();
        v.dedup();
        v
    };
    key(a) == key(b)
}

/// Adds paths and all their parents to a library, which stays sorted.
pub fn merge(library: &mut Vec<String>, new: impl IntoIterator<Item = String>) {
    for p in new.into_iter().filter_map(|p| normalize(&p)) {
        // A parent that the library has keeps its spelling.
        let mut part = String::new();
        for name in p.split(SEP) {
            part = if part.is_empty() { name.to_string() } else { format!("{part}{SEP}{name}") };
            match library.iter().find(|l| l.to_lowercase() == part.to_lowercase()) {
                Some(l) => part = l.clone(),
                None => library.push(part.clone()),
            }
        }
    }
    sort(library);
}

/// Parents before their children, names in alphabetical order.
pub fn sort(library: &mut [String]) {
    library.sort_by_cached_key(|p| p.split(SEP).map(|n| (n.to_lowercase(), n.to_string())).collect::<Vec<_>>());
}

/// Removes a keyword and everything under it.
pub fn remove(library: &mut Vec<String>, path: &str) {
    let (p, under) = (path.to_lowercase(), format!("{}{SEP}", path.to_lowercase()));
    library.retain(|l| {
        let l = l.to_lowercase();
        l != p && !l.starts_with(&under)
    });
}

/// The list with a keyword renamed, the ones under it too; `to` empty removes them. Two keywords that become one stay
/// once. The order stays.
pub fn rename(list: &[String], from: &str, to: &str) -> Vec<String> {
    let (p, under) = (from.to_lowercase(), format!("{}{SEP}", from.to_lowercase()));
    let to = normalize(to);
    let mut out: Vec<String> = vec![];
    for l in list {
        let low = l.to_lowercase();
        let new = if low == p || low.starts_with(&under) {
            match &to {
                Some(t) => format!("{t}{}", &l[from.len()..]),
                None => continue,
            }
        } else {
            l.clone()
        };
        if !out.iter().any(|o| o.to_lowercase() == new.to_lowercase()) {
            out.push(new);
        }
    }
    out
}

/// Reads the text file that Lightroom Classic exports with Metadata › Export Keywords: one keyword per line, a tab
/// for each level. `[Name]` is a keyword that Lightroom does not export, which still belongs to the tree; `{Name}` is a
/// synonym of the keyword above it, which PhotoTools does not use.
pub fn import(text: &str) -> Vec<String> {
    let mut stack: Vec<String> = vec![];
    let mut out = vec![];
    for line in text.trim_start_matches('\u{feff}').lines() {
        let depth = line.chars().take_while(|c| *c == '\t').count();
        let name = line.trim();
        if name.is_empty() || name.starts_with('{') {
            continue;
        }
        let name = name.strip_prefix('[').and_then(|n| n.strip_suffix(']')).unwrap_or(name).replace(SEP, " ");
        let Some(name) = normalize(&name.replace('>', " ")) else { continue };
        stack.truncate(depth.min(stack.len()));
        stack.push(name);
        out.push(stack.join(&SEP.to_string()));
    }
    let mut library = vec![];
    merge(&mut library, out);
    library
}

/// Writes a library in the format that Lightroom Classic imports.
pub fn export(library: &[String]) -> String {
    let mut all = vec![];
    merge(&mut all, library.iter().cloned());
    let newline = if cfg!(windows) { "\r\n" } else { "\n" };
    all.iter().map(|p| format!("{}{}{newline}", "\t".repeat(p.matches(SEP).count()), leaf(p))).collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn v(s: &[&str]) -> Vec<String> {
        s.iter().map(|s| s.to_string()).collect()
    }

    #[test]
    fn paths_are_cleaned() {
        assert_eq!(normalize(" Zvířata | Ptáci|Kos ").as_deref(), Some("Zvířata|Ptáci|Kos"));
        assert_eq!(normalize("Zvířata > Ptáci >Kos").as_deref(), Some("Zvířata|Ptáci|Kos"));
        assert_eq!(normalize("a\n b\t  c||").as_deref(), Some("a b c"));
        assert_eq!(normalize(" | > "), None);
        assert_eq!(leaf("A|B|C"), "C");
        assert_eq!(leaf("A"), "A");
    }

    #[test]
    fn keywords_of_a_photo() {
        // Lightroom Classic: the paths and every name on them.
        assert_eq!(from_file(&v(&["Zvířata", "Ptáci", "Kos", "Praha"]), &v(&["Zvířata|Ptáci|Kos"])), v(&["Zvířata|Ptáci|Kos", "Praha"]));
        // Lightroom and most other programs: names only.
        assert_eq!(from_file(&v(&["kos", "Praha", "Praha"]), &[]), v(&["kos", "Praha"]));
        assert_eq!(from_file(&[], &v(&["A|B", "A|B", " "])), v(&["A|B"]));
        assert_eq!(from_file(&v(&["kos"]), &v(&["Zvířata|Kos"])), v(&["Zvířata|Kos"]));
    }

    #[test]
    fn flat_list() {
        assert_eq!(flat(&v(&["Zvířata|Ptáci|Kos", "Zvířata|Savci", "Praha"])), v(&["Zvířata", "Ptáci", "Kos", "Savci", "Praha"]));
        assert_eq!(flat(&v(&["Místa|Praha", "praha"])), v(&["Místa", "Praha"]));
        assert!(flat(&[]).is_empty());
        assert!(same(&v(&["b", "A"]), &v(&["a", "B", "a"])));
        assert!(!same(&v(&["a"]), &v(&["a", "b"])));
    }

    #[test]
    fn library() {
        let mut l = v(&["Praha"]);
        merge(&mut l, v(&["Zvířata > Ptáci > Kos", "zvířata|Savci", "Auta"]));
        assert_eq!(l, v(&["Auta", "Praha", "Zvířata", "Zvířata|Ptáci", "Zvířata|Ptáci|Kos", "Zvířata|Savci"]));
        remove(&mut l, "zvířata|ptáci");
        assert_eq!(l, v(&["Auta", "Praha", "Zvířata", "Zvířata|Savci"]));
    }

    #[test]
    fn renames() {
        let k = |v: &[&str]| v.iter().map(|s| s.to_string()).collect::<Vec<_>>();
        let lib = k(&["Místa", "Místa|Praha", "Místa|Praha|Vyšehrad", "Rodina", "Rodina|Jan"]);
        assert_eq!(rename(&lib, "Místa|Praha", "Místa|Hlavní město"), k(&["Místa", "Místa|Hlavní město", "Místa|Hlavní město|Vyšehrad", "Rodina", "Rodina|Jan"]));
        assert_eq!(rename(&lib, "místa", ""), k(&["Rodina", "Rodina|Jan"]), "away with everything under it");
        assert_eq!(rename(&lib, "Rodina|Jan", "Rodina"), k(&["Místa", "Místa|Praha", "Místa|Praha|Vyšehrad", "Rodina"]), "two become one");
        // The keywords of a photo keep their order.
        assert_eq!(rename(&k(&["Zvířata|Kos", "Praha"]), "Praha", "Místa > Praha"), k(&["Zvířata|Kos", "Místa|Praha"]));
    }

    #[test]
    fn lightroom_files() {
        let text = "\u{feff}[Místa]\n\tČesko\n\t\tPraha\n\t\t\t{Prague}\nZvířata\r\n\tPtáci\r\n\t\tKos\r\n\t\t\t\tdeep\n\n\tSavci|x\n";
        let l = import(text);
        assert_eq!(l, v(&["Místa", "Místa|Česko", "Místa|Česko|Praha", "Zvířata", "Zvířata|Ptáci", "Zvířata|Ptáci|Kos", "Zvířata|Ptáci|Kos|deep", "Zvířata|Savci x"]));
        let out = export(&l);
        assert_eq!(import(&out), l, "exported keywords come back the same");
        assert!(out.contains("\t\tPraha"));
        assert!(import("").is_empty());
    }
}
