//! Finds cities by name in any language written in Latin script, without a network. Only for moving the map:
//! no name is ever written to a photo. Data: GeoNames, see `scripts/make-cities.py`.

use serde::Serialize;
use std::io::Read;
use std::sync::OnceLock;
use unicode_normalization::{char::is_combining_mark, UnicodeNormalization};

use crate::Point;

#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct City {
    /// The name that was found.
    pub name: String,
    /// The usual name, when it is another one.
    pub also: Option<String>,
    /// Two letters.
    pub country: String,
    /// State of the USA, where names repeat a lot.
    pub state: String,
    #[serde(flatten)]
    pub point: Point,
}

struct Data {
    text: String,
    /// The same lines without accents and in lower case, only the names.
    plain: Vec<String>,
}

/// Small letters without accents: `Řím` is `rim`.
fn plain(s: &str) -> String {
    let letters = s.nfd().filter(|c| !is_combining_mark(*c)).flat_map(char::to_lowercase);
    let mut out = String::with_capacity(s.len());
    for c in letters {
        match c {
            'ł' => out.push('l'),
            'ø' => out.push('o'),
            'đ' | 'ð' => out.push('d'),
            'ı' => out.push('i'),
            'ß' => out.push_str("ss"),
            'æ' => out.push_str("ae"),
            '-' | '\'' | '’' | 'ʻ' | '.' => out.push(' '),
            c => out.push(c),
        }
    }
    out
}

fn data() -> &'static Data {
    static DATA: OnceLock<Data> = OnceLock::new();
    DATA.get_or_init(|| {
        let mut text = String::new();
        flate2::read::GzDecoder::new(&include_bytes!("../data/cities.gz")[..]).read_to_string(&mut text).expect("built-in data");
        let plain = text.lines().map(|l| plain(l.splitn(5, '\t').nth(4).unwrap_or_default())).collect();
        Data { text, plain }
    })
}

/// The best matches first: the whole name, then its beginning, then the beginning of a word; bigger cities go first.
pub fn find(query: &str, most: usize) -> Vec<City> {
    let q = plain(query);
    let q = q.split_whitespace().collect::<Vec<_>>().join(" ");
    if q.chars().count() < 2 {
        return vec![];
    }
    let d = data();
    let mut found: Vec<(u8, usize, usize)> = vec![];
    for (line, names) in d.plain.iter().enumerate() {
        if !names.contains(&q) {
            continue;
        }
        let rank = |n: &str| match n.find(&q) {
            Some(0) if n.len() == q.len() => 0,
            Some(0) => 1,
            Some(_) if n.contains(&format!(" {q}")) => 2,
            _ => 9,
        };
        // The usual name wins over others that fit as well.
        let best = names.split('\t').enumerate().map(|(i, n)| (rank(n), i)).min().unwrap_or((9, 0));
        if best.0 < 9 {
            found.push((best.0, line, best.1));
        }
    }
    found.sort_unstable();
    found.truncate(most);
    let mut out: Vec<Option<City>> = vec![None; found.len()];
    let wanted: std::collections::HashMap<usize, (usize, usize)> = found.iter().enumerate().map(|(at, f)| (f.1, (at, f.2))).collect();
    for (line, text) in d.text.lines().enumerate() {
        let Some(&(at, which)) = wanted.get(&line) else { continue };
        let p: Vec<&str> = text.split('\t').collect();
        let (Ok(lat), Ok(lon)) = (p[2].parse(), p[3].parse()) else { continue };
        out[at] = Some(City { name: p[4 + which].into(), also: (which > 0).then(|| p[4].into()), country: p[0].into(), state: p[1].into(), point: Point { lat, lon } });
    }
    out.into_iter().flatten().collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn finds_cities_in_any_language() {
        let first = |q: &str| find(q, 5).into_iter().next().map(|c| (c.name, c.also.unwrap_or_default(), c.country)).unwrap_or_default();
        let want = |a: &str, b: &str, c: &str| (a.to_string(), b.to_string(), c.to_string());
        assert_eq!(first("Praha"), want("Praha", "Prague", "CZ"));
        assert_eq!(first("rim"), want("Řím", "Rome", "IT"));
        assert_eq!(first("ŘÍM "), want("Řím", "Rome", "IT"));
        assert_eq!(first("nove dilli"), want("Nové Dillí", "New Delhi", "IN"));
        assert_eq!(first("cesky krum"), want("Český Krumlov", "", "CZ"));
        assert_eq!(first("lodz"), want("Łódź", "", "PL"));
        assert_eq!(first("Víde"), want("Vídeň", "Vienna", "AT"));
        // Towns, not parts of words.
        assert_eq!(first("krumlov").2, "CZ");
        assert!(find("p", 5).is_empty() && find("  ", 5).is_empty() && find("qqqqq", 5).is_empty() && find("\t", 5).is_empty());
        let rome = find("Rome", 10);
        assert!(rome.len() == 10 && rome[0].country == "IT" && rome.iter().any(|c| c.state == "GA"), "{rome:?}");
        let p = rome[0].point;
        assert!((p.lat - 41.89).abs() < 0.05 && (p.lon - 12.5).abs() < 0.05);
    }
}
