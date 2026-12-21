# CLAUDE.md: jellyfin-plugin-musicvideos

A public, free, GPL-3.0 Jellyfin metadata plugin for the `MusicVideo` item type.
This repo is public, so nothing private goes in it: no hostnames, no personal
email, no keys, no details of any particular server or library.

## Where it lives

- **GitHub only**, at `github.com/apellew/jellyfin-plugin-musicvideos`. The repo,
  issues, releases, `manifest.json` and Actions CI all live there, and there is no
  copy on any other git host. Use `gh`.
- All work is on `main`, committed and pushed as each change is done. There are no
  branches and no pull requests.

## Design

`docs/design.md` is the design and the record of the decisions made. Read it
before writing code. The decisions settled so far:

- **Three modes.** **Manual is the default**: `.nfo` plus folder and file names,
  with no network calls. MusicBrainz, and MusicBrainz + TheAudioDB, are opt-in.
- **No API key of ours is shipped.** A TheAudioDB key, if used, is the user's own.
- **MusicBrainz User-Agent:**
  `Jellyfin-MusicVideoMetadata/<version> ( https://github.com/apellew/jellyfin-plugin-musicvideos )`.
  Never put a personal email in it. Keep to 1 request/second, with jitter on
  scheduled work.
- **Fill nothing rather than guess** when a match is weak.

## Build and test

- Target Jellyfin **12.4**: NuGet `Jellyfin.Controller` / `Jellyfin.Model` 12.4.x,
  `net10.0`, `targetAbi 12.4.0.0`. Read Jellyfin's source at tag `v12.4`, because
  master is already 13.x.
- The .NET SDK goes in `.tools/dotnet/` (gitignored), fetched by `build.sh`.
- Integration tests run in a **throwaway** `jellyfin/jellyfin:12.4` container with
  dummy files. Never run them against a real server.
- Add no NuGet dependency beyond Jellyfin's own packages without recording it in
  `LICENCES.md` first. Test-only packages are recorded too.

## Releases

1. Push a tag `vX.Y.Z.W`.
2. Actions builds `<Name>_X.Y.Z.W.zip` (the DLL, `meta.json`, `LICENSE` and the icon).
3. It attaches the zip to a GitHub Release and adds the version, with the zip's
   **MD5**, to `manifest.json` on `main`.

Jellyfin has no plugin signing, so the MD5 is the integrity check.
