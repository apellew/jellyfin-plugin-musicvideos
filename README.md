<img src="images/icon-256.png" alt="" width="128" align="right">

# Music Video Metadata for Jellyfin

A Jellyfin metadata plugin for **music videos**. Jellyfin has no metadata fetcher
of its own for this library type, so music videos often show up with no artist,
the date they were added as their year, and titles like
`Artist - Song (Official Video)`.

> **Status: in development.** Nothing is released yet. The design is in
> [`docs/design.md`](docs/design.md). Comments are welcome in Issues.

## What it does

You pick one of three modes in the plugin's settings:

| Mode | Network | Fills |
|---|---|---|
| **Manual** *(default)* | none | Artist from the folder name (collaborations split), a cleaned title from the file name, the year and any event tag the name carries. Existing `.nfo` values always win |
| **MusicBrainz** | musicbrainz.org | Everything in Manual, plus the canonical artist credit, title, first-release year, album, genres and MusicBrainz ids. **Identify** lists the candidates when a match is unclear |
| **MusicBrainz + TheAudioDB** | both | Everything above, plus a description, the director and video stills. Uses your own TheAudioDB key |

The online modes **fill nothing rather than guess**: below the match threshold a
video is left as it is, and you can pick the right recording with Identify.

## Naming your files

The plugin gets the most out of this layout, one folder per video:

```
Music Videos/
  Artist/
    Title/
      Title [1985].m4v
```

- **Artist folder:** the artist as credited. `A, B`, `A feat. B`, `A vs. B` and
  `A x B` are read as several artists. `A & B` and `A and B` are one act
  (`Simon & Garfunkel`), unless you turn on the setting that splits them.
- **Title:** the song title. A year in brackets, `[1985]` or `(1985)`, becomes
  the year. Version tags such as `(Live)`, `(Acoustic)` or `(Remix)` stay in the
  title and steer the MusicBrainz search. Publication tags such as
  `(Official Video)`, `[HD]` or `(Lyric Video)` are dropped.
- **Events:** a suffix such as ` - Eurovision1974` is dropped from the title and
  becomes the tag `Eurovision 1974`.
- **Exact match:** add `[mbid-<MusicBrainz recording id>]` to the file or folder
  name, and the online modes look that recording up directly.
- `Artist/Title.m4v`, and `Artist - Title.m4v` directly in the library folder,
  are read too.

## Things worth knowing

- **Existing videos get cleaned titles too.** Jellyfin names a music video after
  its file, and with "Save metadata into media folders" on it writes that name
  into the `.nfo`, where an ordinary fetcher can't replace it. This plugin
  replaces a title after a refresh, but **only while it is still exactly the
  file name**. A title you've typed, in Jellyfin or in the `.nfo`, is never
  touched, and neither is a locked title. It only acts in libraries where the
  plugin is turned on.
- **Use "Search for missing metadata", not "Replace all metadata".** Replace all
  skips the `.nfo` and can blank fields you've corrected by hand.
- With the NFO saver on, Jellyfin writes whatever the plugin fills back into the
  `.nfo`.
- **Don't name several files `Artist/Artist - Song.m4v`.** Jellyfin reads
  `Folder/Folder - X` files as versions of one video before any plugin runs.
- **Years.** Jellyfin often fills a video's year from the file's date. In the
  online modes, when a refresh finds a confident MusicBrainz match whose
  first-release year is earlier than the stored one, the plugin replaces it.
  A video really made years after its song (a remake or anniversary video)
  would get the song's year too. To keep a year, put it in the file name
  (`Title [2019].mp4`) or lock the video's metadata: both always win.

## Organising files

The **Organise music videos** task (Dashboard → Scheduled Tasks) renames videos
to `Artist/Title/Title [year].ext` using what Jellyfin knows about them. It
never runs on its own.

- **Dry run is on by default**: the task only writes a plan, shown by **Show the
  last plan** in the plugin's settings. Untick **Dry run** to rename.
- The `.nfo`, artwork and subtitles beside a video move and are renamed with
  it, and so does its folder's artwork when it has the folder to itself.
  Folders left empty are removed. Nothing is ever overwritten: a clash is left
  alone and listed.
- A year goes into a name only when it came from the old name or a MusicBrainz
  match, never from a file date. Event tags stay: `Waterloo (Eurovision 1974)`.
- **Played state, play counts, resume points, favourites and ratings carry
  over.** Jellyfin sees a renamed file as a new video, so the task saves each
  user's data first and restores it once the library scan has found the new
  files.
- **"zz ingest-failed"** (optional): a video it can't name with confidence (no
  artist or title, or in the online modes no MusicBrainz match) moves to a
  `zz ingest-failed` folder in its library for you to sort out.
- **Undo the last music video organise** moves everything back, user data too.

## Requirements

Jellyfin **12.4** or later (.NET 10).

## Install (once released)

In Jellyfin go to **Dashboard → Plugins → Repositories**, add

```
https://raw.githubusercontent.com/apellew/jellyfin-plugin-musicvideos/main/manifest.json
```

then install **Music Video Metadata** from the catalogue, restart Jellyfin, and
turn it on as a metadata downloader for your Music Videos library. Jellyfin
checks each download against the MD5 in the manifest.

To install by hand instead, unzip a release into a folder under Jellyfin's
`plugins/` directory and restart. Add the repository above as well, or the
plugin's page shows "An error occurred while getting the plugin details from
the repository" and leaves the developer and repository blank: Jellyfin looks
the plugin up in your repositories, and finds it only in one that lists it.

## Building

`./build.sh` fetches the .NET 10 SDK into `.tools/dotnet`, runs the tests and
publishes the plugin. `./build.sh zip X.Y.Z.W` also makes the release zip and its
MD5. `scripts/e2e/` starts a throwaway Jellyfin 12.4 in Docker with generated
one-second sample videos, for testing by hand; see `scripts/e2e/README.md`.

## Data and credits

- Metadata in the online modes comes from [MusicBrainz](https://musicbrainz.org).
  Its core data is CC0. Genres and tags are
  [CC BY-NC-SA 3.0](https://musicbrainz.org/doc/About/Data_License), so you can
  turn genres off in the settings.
- Descriptions and stills come from [TheAudioDB](https://www.theaudiodb.com) when
  you enable that mode with your own key. Their
  [terms](https://www.theaudiodb.com/docs_terms_of_use.php) apply.

## Licence

GPL-3.0. See [`LICENSE`](LICENSE) and [`LICENCES.md`](LICENCES.md). Jellyfin's
plugin packages are GPL-3.0, and so are the plugins built on them.
