#!/usr/bin/env python3
"""Drive a THROWAWAY Jellyfin test container through its API. Standard library only.
Never point this at a real server: `setup` runs the first-run wizard and makes a test user.

  jf.py setup                      wizard, test user, Music Videos library (fetcher on, NFO saver on;
                                   JF_FETCHER=off makes it with the fetcher off)
  jf.py scan                       scan the library and wait for it
  jf.py items                      print each music video: path, name, artists, year, premiere
  jf.py refresh <mode>             refresh every music video and wait.
                                   mode: default | missing | replace
  jf.py fetcher on|off             turn the plugin's fetcher on or off for the library
  jf.py install <manifest url>     add a plugin repository and install the plugin from it
  jf.py lock <path fragment>       lock the Name of the video whose path contains it
  jf.py config <json>              replace the plugin's configuration with the given JSON fields

JF_URL (default http://127.0.0.1:18096) picks the container.
"""
import json, os, sys, time, urllib.parse, urllib.request

URL = os.environ.get("JF_URL", "http://127.0.0.1:18096")
USER, PW = "e2e", "e2e-test-only"
PLUGIN_ID = "15c21097-9c39-46b2-8785-ce4c16b1fd27"
AUTH = 'MediaBrowser Client="e2e", Device="e2e", DeviceId="e2e-1", Version="1"'
TOKEN_FILE = os.environ.get("JF_TOKEN_FILE", "/tmp/jf-e2e-token")


def call(method, path, body=None, token=None, ok=(200, 204)):
    data = None if body is None else json.dumps(body).encode()
    h = {"Content-Type": "application/json",
         "Authorization": AUTH + (f', Token="{token}"' if token else "")}
    req = urllib.request.Request(URL + path, data=data, method=method, headers=h)
    try:
        with urllib.request.urlopen(req, timeout=60) as r:
            raw = r.read()
            return json.loads(raw) if raw else None
    except urllib.error.HTTPError as e:
        if e.code in ok:
            return None
        raise SystemExit(f"{method} {path}: HTTP {e.code} {e.read()[:300]!r}")


def wait_up():
    for _ in range(120):
        try:
            with urllib.request.urlopen(URL + "/System/Info/Public", timeout=5) as r:
                if r.status == 200 and b"StartupWizardCompleted" in r.read():
                    return
        except Exception:
            pass
        time.sleep(1)
    raise SystemExit("Jellyfin did not come up")


def token():
    return open(TOKEN_FILE).read().strip()


def login():
    r = call("POST", "/Users/AuthenticateByName", {"Username": USER, "Pw": PW})
    open(TOKEN_FILE, "w").write(r["AccessToken"])
    return r["AccessToken"]


def setup():
    wait_up()
    call("POST", "/Startup/Configuration", {"UICulture": "en-US", "MetadataCountryCode": "GB", "PreferredMetadataLanguage": "en"})
    call("GET", "/Startup/User")
    call("POST", "/Startup/User", {"Name": USER, "Password": PW})
    call("POST", "/Startup/Complete")
    t = login()
    opts = {"LibraryOptions": {
        "MetadataSavers": ["Nfo"], "SaveLocalMetadata": False,
        "LocalMetadataReaderOrder": ["Nfo"],
        "EnableRealtimeMonitor": False,
        "TypeOptions": [{"Type": "MusicVideo", "MetadataFetchers": [] if os.environ.get("JF_FETCHER") == "off" else ["Music Video Metadata"],
                         "MetadataFetcherOrder": ["Music Video Metadata"],
                         "ImageFetchers": [] if os.environ.get("JF_FETCHER") == "off" else ["TheAudioDB (Music Video Metadata)"]}],
        "PathInfos": [{"Path": "/media/mv"}]}}
    q = urllib.parse.urlencode({"name": "Music Videos", "collectionType": "musicvideos", "refreshLibrary": "false"})
    call("POST", "/Library/VirtualFolders?" + q, opts, t)
    print("setup done")


def wait_tasks(t):
    time.sleep(2)
    for _ in range(300):
        tasks = call("GET", "/ScheduledTasks", token=t)
        running = [x["Name"] for x in tasks if x.get("State") != "Idle"]
        if not running:
            return
        time.sleep(1)
    raise SystemExit("tasks still running")


def scan():
    t = token()
    call("POST", "/Library/Refresh", token=t)
    wait_tasks(t)
    print("scan done")


def user_id(t):
    return call("GET", "/Users/Me", token=t)["Id"]


def videos(t):
    q = urllib.parse.urlencode({"userId": user_id(t), "IncludeItemTypes": "MusicVideo", "Recursive": "true",
                                "Fields": "Path,ProviderIds,Genres,Tags,Overview,PremiereDate,ProductionYear"})
    return call("GET", "/Items?" + q, token=t)["Items"]


def items():
    t = token()
    for i in sorted(videos(t), key=lambda x: x.get("Path", "")):
        p = i.get("Path", "").replace("/media/mv/", "")
        print(json.dumps({"path": p, "name": i.get("Name"), "artists": i.get("Artists"),
                          "year": i.get("ProductionYear"), "premiere": (i.get("PremiereDate") or "")[:10],
                          "album": i.get("Album"), "genres": i.get("Genres"),
                          "ids": i.get("ProviderIds")}, ensure_ascii=False))


def refresh(mode):
    t = token()
    q = {"default": dict(metadataRefreshMode="Default", imageRefreshMode="Default", replaceAllMetadata="false"),
         "missing": dict(metadataRefreshMode="FullRefresh", imageRefreshMode="FullRefresh", replaceAllMetadata="false"),
         "replace": dict(metadataRefreshMode="FullRefresh", imageRefreshMode="FullRefresh", replaceAllMetadata="true")}[mode]
    for i in videos(t):
        call("POST", f"/Items/{i['Id']}/Refresh?" + urllib.parse.urlencode(q), token=t)
    time.sleep(5)
    wait_tasks(t)
    time.sleep(3)
    print(f"refresh {mode} done")


def fetcher(on):
    t = token()
    lib = [f for f in call("GET", "/Library/VirtualFolders", token=t) if f["Name"] == "Music Videos"][0]
    opts = lib["LibraryOptions"]
    for to in opts.get("TypeOptions", []):
        if to["Type"] == "MusicVideo":
            to["MetadataFetchers"] = ["Music Video Metadata"] if on == "on" else []
            to["ImageFetchers"] = ["TheAudioDB (Music Video Metadata)"] if on == "on" else []
    call("POST", "/Library/VirtualFolders/LibraryOptions", {"Id": lib["ItemId"], "LibraryOptions": opts}, t)
    print(f"fetcher {on}")


def install(manifest_url):
    """Adds a plugin repository, installs the plugin from it, and waits for the download."""
    t = token()
    call("POST", "/Repositories", [{"Name": "e2e", "Url": manifest_url, "Enabled": True}], t)
    pkgs = call("GET", "/Packages", token=t)
    p = next(p for p in pkgs if p.get("guid", "").replace("-", "") == PLUGIN_ID.replace("-", ""))
    v = p["versions"][0]["version"]
    call("POST", "/Packages/Installed/" + urllib.parse.quote(p["name"]) + "?" + urllib.parse.urlencode({"assemblyGuid": PLUGIN_ID, "version": v, "repositoryUrl": manifest_url}), token=t)
    for _ in range(60):
        time.sleep(1)
        if any(x.get("Id", "").replace("-", "") == PLUGIN_ID.replace("-", "") for x in call("GET", "/Plugins", token=t)):
            print(f"installed {p['name']} {v}")
            return
    raise SystemExit("plugin did not install")


def lock(fragment):
    """Locks the Name field of the music video whose path contains <fragment>."""
    t = token()
    uid = user_id(t)
    v = next(i for i in videos(t) if fragment in i.get("Path", ""))
    item = call("GET", f"/Items/{v['Id']}?userId={uid}", token=t)
    item["LockedFields"] = sorted(set((item.get("LockedFields") or []) + ["Name"]))
    call("POST", f"/Items/{v['Id']}", item, t)
    print("locked Name of", v["Path"])


def config(fields):
    t = token()
    c = call("GET", f"/Plugins/{PLUGIN_ID}/Configuration", token=t)
    c.update(json.loads(fields))
    call("POST", f"/Plugins/{PLUGIN_ID}/Configuration", c, t)
    print(json.dumps(call("GET", f"/Plugins/{PLUGIN_ID}/Configuration", token=t)))


if __name__ == "__main__":
    cmd, *args = sys.argv[1:] or ["help"]
    {"setup": setup, "scan": scan, "items": items, "refresh": lambda: refresh(args[0]),
     "config": lambda: config(args[0]), "fetcher": lambda: fetcher(args[0]), "install": lambda: install(args[0]), "lock": lambda: lock(args[0])}.get(cmd, lambda: print(__doc__))()
