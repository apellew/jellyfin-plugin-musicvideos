#!/usr/bin/env python3
"""Trims recorded MusicBrainz search fixtures to the fields the plugin reads."""
import glob, json, os

D = os.path.join(os.path.dirname(__file__), "..", "tests", "Jellyfin.Plugin.MusicVideos.Tests", "Fixtures", "musicbrainz")


def ac(l):
    return [{"name": a.get("name"), "joinphrase": a.get("joinphrase", ""),
             "artist": {"id": a["artist"]["id"], "name": a["artist"]["name"]}} for a in l or []]


def rel(r):
    o = {k: r[k] for k in ("id", "title", "status", "date") if k in r}
    g = r.get("release-group")
    if g:
        o["release-group"] = {k: g[k] for k in ("id", "title", "primary-type", "secondary-types") if k in g}
    return o


def rec(r):
    o = {k: r[k] for k in ("id", "score", "title", "disambiguation", "video", "first-release-date", "length") if k in r}
    o["artist-credit"] = ac(r.get("artist-credit"))
    o["releases"] = [rel(x) for x in r.get("releases", [])]
    return o


for f in glob.glob(os.path.join(D, "search-*.json")):
    d = json.load(open(f, encoding="utf-8"))
    d = {"count": d["count"], "offset": d.get("offset", 0), "recordings": [rec(r) for r in d["recordings"]]}
    with open(f, "w", encoding="utf-8") as out:
        json.dump(d, out, ensure_ascii=False, separators=(",", ":"))
