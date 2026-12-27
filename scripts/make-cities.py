"""Makes core/data/cities.gz, the cities that the map can look for.

The data are from GeoNames (CC BY 4.0), taken from the Python package geonamescache:
    pip download --no-deps geonamescache && unzip geonamescache-*.whl
    python scripts/make-cities.py geonamescache/data/cities1000.json core/data/cities.gz
Lines, the biggest city first: country, state (USA only), latitude, longitude, name, other names.
"""
import gzip
import json
import sys
import unicodedata


def plain(s):
    return "".join(c for c in unicodedata.normalize("NFD", s.lower()) if not unicodedata.combining(c))


def latin(s):
    return all(not c.isalpha() or "LATIN" in unicodedata.name(c, "") for c in s)


cities = json.load(open(sys.argv[1], encoding="utf-8")).values()
lines = []
for c in sorted(cities, key=lambda c: (-c["population"], c["geonameid"])):
    names, seen = [c["name"]], {plain(c["name"])}
    if c["population"] >= 5000:
        # Names of the same spelling count once, the one with the most accents wins.
        others = sorted(c["alternatenames"], key=lambda n: (len(n) - len(n.encode("utf-8")), n))
        for n in others:
            # Transcriptions of other scripts are in lower case, codes of airports in upper case.
            if len(n) > 2 and n[0].isupper() and not n.isupper() and latin(n) and plain(n) not in seen:
                seen.add(plain(n))
                names.append(n)
    state = c["admin1code"] if c["countrycode"] == "US" else ""
    lines.append("\t".join([c["countrycode"], state, f"{c['latitude']:.4f}", f"{c['longitude']:.4f}", *names]))
with open(sys.argv[2], "wb") as f:
    f.write(gzip.compress("\n".join(lines).encode("utf-8"), 9, mtime=0))
