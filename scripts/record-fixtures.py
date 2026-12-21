#!/usr/bin/env python3
"""Records MusicBrainz responses for the unit tests, the way the plugin asks for them.
Keeps to MusicBrainz's 1 request a second (with retries on 503). Strips genres and tags,
which are CC BY-NC-SA, so the fixtures hold only CC0 data. Run trim-fixtures.py after,
to keep only the fields the plugin reads. Standard library only.

  record-fixtures.py <name> <artist> <title> [<year>]
                                                 recording search (released up to <year>, if given)
  record-fixtures.py lookup <recording-id>       recording lookup (genres stripped)
"""
import json, os, sys, time, urllib.parse, urllib.request

UA = "Jellyfin-MusicVideoMetadata/0.1.0.0 ( https://github.com/apellew/jellyfin-plugin-musicvideos )"
OUT = os.path.join(os.path.dirname(__file__), "..", "tests", "Jellyfin.Plugin.MusicVideos.Tests", "Fixtures", "musicbrainz")


def q(s):
    return '"' + s.replace("\\", "\\\\").replace('"', '\\"') + '"'


def strip(o):
    if isinstance(o, dict):
        return {k: strip(v) for k, v in o.items() if k not in ("tags", "genres")}
    if isinstance(o, list):
        return [strip(v) for v in o]
    return o


def get(path):
    for i in range(6):
        time.sleep(1.5)
        req = urllib.request.Request("https://musicbrainz.org/ws/2/" + path, headers={"User-Agent": UA, "Accept": "application/json"})
        try:
            with urllib.request.urlopen(req, timeout=30) as r:
                return json.load(r)
        except urllib.error.HTTPError as e:
            if e.code != 503:
                raise
            time.sleep(3 * (i + 1))
    raise SystemExit("MusicBrainz kept answering 503")


def save(name, data):
    os.makedirs(OUT, exist_ok=True)
    with open(os.path.join(OUT, name + ".json"), "w", encoding="utf-8") as f:
        json.dump(strip(data), f, ensure_ascii=False, indent=1)
    print(name)


if __name__ == "__main__":
    if sys.argv[1] == "lookup":
        rid = sys.argv[2]
        save("lookup-" + rid, get(f"recording/{rid}?fmt=json&inc=artist-credits+releases+release-groups+genres+tags+recording-rels"))
    else:
        name, artist, title = sys.argv[1:4]
        query = f"artist:{q(artist)} AND recording:{q(title)}"
        if len(sys.argv) > 4:
            query += f" AND firstreleasedate:[* TO {sys.argv[4]}]"
            name += "-to-" + sys.argv[4]
        save("search-" + name, get("recording?fmt=json&limit=100&query=" + urllib.parse.quote(query)))
