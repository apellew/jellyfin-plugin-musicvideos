#!/usr/bin/env python3
"""Adds a release to manifest.json (the Jellyfin plugin repository file).

  update-manifest.py <version> <md5> <zip url> <changelog>
"""
import datetime, json, os, sys

version, md5, url, changelog = sys.argv[1:5]
path = os.path.join(os.path.dirname(__file__), "..", "manifest.json")
manifest = json.load(open(path, encoding="utf-8"))
meta = json.load(open(os.path.join(os.path.dirname(__file__), "..", "src", "Jellyfin.Plugin.MusicVideos", "meta.json")))
plugin = next(p for p in manifest if p["guid"] == meta["guid"])
plugin["versions"] = [v for v in plugin["versions"] if v["version"] != version]
plugin["versions"].insert(0, {
    "version": version,
    "changelog": changelog,
    "targetAbi": meta["targetAbi"],
    "sourceUrl": url,
    "checksum": md5,
    "timestamp": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
})
with open(path, "w", encoding="utf-8") as f:
    json.dump(manifest, f, indent=2, ensure_ascii=False)
    f.write("\n")
print(f"manifest.json: {version} {md5}")
