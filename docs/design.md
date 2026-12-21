# Design

This plugin fills in metadata for Jellyfin's **Music Videos** library type, which
has no metadata fetcher of its own. This page is the design and the record of
decisions.

## The problem

Jellyfin ships no remote metadata provider for `MusicVideo`. Core's MusicBrainz
provider covers albums, artists and audio tracks, never music videos. A typical
library therefore shows:

- **No artist.** Jellyfin doesn't take it from the folder, and most encodes
  carry no tags.
- **The wrong year.** Jellyfin's NFO saver writes the date added into
  `<year>`/`<premiered>` when it has nothing better.
- **Messy titles**, such as `Artist - Song`, `Song (Official Video)` and
  `WalkingOnAir`.
- **Odd matches** from other providers, such as a film or concert picked up by
  TMDb.

Existing options don't cover it:

- The official **IMVDb** plugin needs an IMVDb key, and IMVDb no longer
  registers new apps.
- The **YouTube Metadata** plugin needs a YouTube id in every file name, and it
  has no 12.x build.

## Decisions

- **Public, free, GPL-3.0.** Jellyfin's plugin packages
  (`Jellyfin.Controller`, `Jellyfin.Model`) are GPL-3.0-only, and so is the
  official plugin template. The source sits beside every release.
- **Three modes. Manual is the default.** Nothing leaves the server unless the
  user turns an online mode on.
- **No API key of ours is shipped** (decided 2026-12-21). TheAudioDB's terms say "You cannot publish
  apps to an appstore unless you are a paid subscriber", so a TheAudioDB key is
  the user's own: the public free key or a paid one.
- **Fill nothing rather than guess.** A wrong artist or year is worse than an
  empty one, and much harder to notice.

## Modes

| Mode | Network | What it fills |
|---|---|---|
| **Manual** *(default)* | none | Artist from the folder, split into collaborators. A cleaned title from the file name. The year, if the name carries one (`(1985)`) |
| **MusicBrainz** | musicbrainz.org | Manual, then the canonical artist credit, title, first-release year, album and genres, and a stored MusicBrainz id |
| **MusicBrainz + TheAudioDB** | both | All of the above, plus a description, the director and video stills (needs the user's TheAudioDB key) |

## Target and plugin model

- **Jellyfin 12.4+**, .NET 10 (`net10.0`), NuGet `Jellyfin.Controller` /
  `Jellyfin.Model` 12.4.x, `targetAbi 12.4.0.0`. Jellyfin released what would
  have been 10.12 as 12.0. Plugins built for 10.11 don't load on 12.x.
- The official template is still on 10.11, so we use its layout. The official
  IMVDb plugin (`net10.0`, `targetAbi 12.1.0.0`) is the working example of a
  12.x music-video provider.

| Piece | Interface | Role |
|---|---|---|
| Metadata provider | `IRemoteMetadataProvider<MusicVideo, MusicVideoInfo>` | `GetMetadata` fills the fields. `GetSearchResults` powers **Identify**, so the user can fix a match by picking from a list (online modes) |
| Order | `IHasOrder` | First among fetchers, after the NFO reader |
| Images | `IRemoteImageProvider` | TheAudioDB stills, offered in the Images dialog and never forced on |
| External id / link | `IExternalId`, `IExternalUrlProvider` | A "MusicBrainz Recording" id on music videos, and its link |
| Services | `IPluginServiceRegistrator` | The HTTP client and the shared MusicBrainz rate limiter |
| Plugin | `BasePlugin<PluginConfiguration>` + config page | Mode, TheAudioDB key, genres on/off, match threshold, credits |

`MusicVideoInfo` carries `Artists`, `Name`, `Year` and the path. Core's
`MusicVideoMetadataService` merges our result into the item.

The plugin uses the server's `IHttpClientFactory`, `System.Text.Json` and a
small MusicBrainz client of our own. It has no other runtime dependencies. We
don't use the copy of `MetaBrainz.MusicBrainz` inside the server, because it
changes with Jellyfin's releases.

## Matching

1. **NFO first.** Jellyfin's NFO reader runs before us, and a normal refresh
   only fills empty fields, so hand-corrected NFOs win.
2. **Artist**: the NFO's, if present. Otherwise the folder: the parent folder,
   or the grandparent for `Artist/Title/Title.ext`, where the parent has the
   same name as the file.
   - Split collaborations on `, `, ` Vs. `, ` feat. ` and ` ft. `.
   - ` & ` is ambiguous (`Simon & Garfunkel` is one act). Manual mode
     leaves it whole unless a setting says otherwise. The online modes let
     MusicBrainz decide.
3. **Title**: the NFO's, otherwise the file name, cleaned:
   - Drop a leading `Artist - ` that repeats the folder.
   - Drop trailing `(Official Video)`, `(Official Music Video)`, `[HD]` and
     similar.
   - Split CamelCase names.
4. **Online modes**:
   - A stored MusicBrainz id is looked up directly.
   - Otherwise, search for the **audio** recording:
     `recording?query=artist:"A" AND recording:"T"`. A `video:true` search
     mostly finds live concert-DVD recordings.
   - Score each candidate on normalised artist and title (case, accents,
     `&`/`and`, punctuation). Prefer official studio releases, and penalise
     live, remix and demo versions.
   - Look the winner up with
     `inc=artist-credits+releases+release-groups+genres+tags+recording-rels`.
     Keep its "music video" relationship's recording id as well.
   - Below the threshold, fill nothing and log the candidates for Identify.

| Field | Manual | Online |
|---|---|---|
| Artists | Folder, split | MusicBrainz artist credit, in order |
| Title | Cleaned file name | MusicBrainz recording title |
| Year / premiere date | From the name, if present | `first-release-date` of the **audio** recording (a video recording's date is usually a later DVD) |
| Album | — | Earliest album release group, or nothing (a setting) |
| Genres | — | Recording genres, then the artist's, at most three (switchable) |
| Overview, director | — | TheAudioDB (third mode) |
| Provider ids | — | MusicBrainz recording (audio and video), artist and release group; TheAudioDB track |

**Things users should know** (they go in the README when the plugin ships):
- A "Replace all metadata" refresh skips the `.nfo` and can overwrite hand
  corrections. Use "Search for missing metadata".
- With the NFO saver on, Jellyfin writes whatever the plugin fills back into
  the `.nfo`.
- Jellyfin reads `Folder/Folder - X.ext` as *versions of one item* before any
  plugin runs. Several files named `Artist - Song.ext` inside `Artist/` show up
  as one video with several versions. A plugin can't undo that, so name files
  `Artist/Song.ext`.
- Set the premiere date along with the year, or Jellyfin's probe refills both
  from the file's encode date.

**Checked in the build** (Jellyfin 12.4.0, throwaway container, 2026-12-21, #1):
- **New videos** get the plugin's title, artists and year on their first scan.
  A hand-written `.nfo` title, artist and year win.
- **Videos already in a library** keep their raw file-name title (and any
  year) on a normal refresh and on "Search for missing metadata": the `.nfo`
  that Jellyfin's own saver wrote holds the raw name, and a fetcher only fills
  empty fields. Artists do fill. "Replace all metadata" changes the title but
  blanks the year and hand-written `.nfo` titles. So a post-refresh step
  (`FileNameTitleFixer`, an `ICustomMetadataProvider`) replaces a title only
  while it is still exactly the file name, never a locked one, and only in
  libraries where the plugin is a fetcher (decided 2026-12-21, #1).
- The same step replaces a stored year with a confident MusicBrainz match's
  first-release year when that is earlier, the name has no year and the item
  isn't locked (decided 2026-12-21, #10). The fetcher hands the year over by
  path, because Jellyfin keeps an existing year over a fetcher's.
- Core **joins** a fetcher's artists to the `.nfo`'s rather than keeping the
  `.nfo`'s, so the plugin offers no artists when the video's `.nfo` names one.
- Our `IExternalId` registrations give music videos a MusicBrainz recording
  id and a TheAudioDB track id, with links.

**Matching, as built** (online modes):
- One search for the audio recording, `limit=100`. Big songs have 100+
  recordings (compilations, DJ mixes, live), and the original is often not
  first, so the **year is the earliest official release across every
  recording of the song** that scores as well as the best. When a match has a
  year, a second search asks for recordings first released before it, until
  nothing earlier turns up: Queen's "Bohemian Rhapsody" has 239 recordings,
  and the 1975 original isn't on the first page of 100.
- **Every one of our artists must be credited.** A folder `Queen, David Bowie`
  must not match Queen's own recordings.
- Live, remix, demo, karaoke, DJ-mix and similar versions, and video
  recordings, are kept out unless the title asks for one (`(Live)`).
- MusicBrainz's typographic `‐` and `’` become plain `-` and `'`, so names
  match what people type and the artists already in a library.
- MusicBrainz answers 503 when busy, often while Jellyfin's own artist lookups
  share the same per-IP allowance. The client backs off with jitter and
  retries; a video that still fails is matched on its next refresh.

## File naming convention (decided 2026-12-21)

```
Music Videos/
  Artist/
    Title/                      one folder per video, with its .nfo and artwork
      Title [1985].m4v          [year] optional
      Title (Live).m4v          version tags stay in the title
```

- **One folder per video, `Artist/Title/Title.ext`**, is the convention, and
  the layout the rename task produces. `Artist/Title.ext` and
  `Artist - Title.ext` in the library folder are still read.
- Year in square brackets: `Title [1985]`. Round brackets are read too.
- Collaborations in the artist folder: `, `, `feat.`, `vs.` and `x` split;
  `&` and `and` are one act unless the setting says otherwise.
- `[mbid-<recording id>]` in the file or video-folder name is looked up
  directly in the online modes, and dropped from the title.
- An event suffix (` - Eurovision1974`, `(Eurovision 1974)`) becomes a
  Jellyfin tag, `Eurovision 1974`.
- A re-recording's year (`Song '06`) stays in the title.
- No album folders.

## Rename task (decided 2026-12-21; #9)

Two scheduled tasks, run only by hand: "Organise music videos" and "Undo the
last music video organise" (`Organise/`).
- A **dry run** (on by default) writes the plan to
  `<data>/music-video-metadata/organise-plan.json`; the settings page shows it
  through `GET /MusicVideoMetadata/OrganisePlan` (administrators only).
- The new name is `Artist/Title/Title (Event) [year].ext`. The year is written
  only if it came from the old name or a MusicBrainz match (the plugin dates
  those to 1 January), never a file-date year. Artist order comes from the old
  name when it names the same artists, because Jellyfin doesn't keep the
  order.
- Companions move with the video (`Title.*`, `Title-*`, and folder artwork
  when the video has the folder to itself). Nothing is overwritten; clashes
  are listed and left. Empty folders are removed up to the library folder.
- **User data**: each user's played state, play count, last played, resume
  point, favourite and rating are saved before the move and set on the new
  item once the (queued) library scan has created it. They are kept in the
  undo file too, so an undo can restore them.
- **"zz ingest-failed"** (optional): no artist or title, or in an online mode
  no MusicBrainz match, moves there, keeping its relative path.

## Data sources and terms

**MusicBrainz** (online modes).
- Core data is CC0. Genres and tags are supplementary data under
  [CC BY-NC-SA 3.0](https://musicbrainz.org/doc/About/Data_License), which is
  why genres are a switch and the config page credits MusicBrainz.
- It needs no key.
- Rate limit: **1 request/second per IP**, so per user's server. All installs
  sharing our User-Agent also count together.
- User-Agent:
  `Jellyfin-MusicVideoMetadata/<version> ( https://github.com/apellew/jellyfin-plugin-musicvideos )`.
- Scheduled work gets random jitter, as MusicBrainz asks of apps "distributed
  to many users".
- About three calls per video, cached for 30 days.

**TheAudioDB** (third mode, the user's key).
- Gives a description, director, genre, style and mood, video stills, and
  MusicBrainz ids to cross-check.
- The public free key is `123`, at 30 requests/minute, with some methods
  capped. Paid tiers start at about €8/month.
- Attribution: name TheAudioDB as the source and link back.

**Not used.**
- **IMVDb**: closed to new apps, and v1 retires in 2027.
- **YouTube Data API**: stored data must be refreshed or deleted within 30
  days, and scraping is forbidden.
- **Cover Art Archive**: album covers, the wrong picture for a video.
- **Last.fm**: needs a Pro account for non-scrobbling use.
- **Wikidata**: kept as a possible later fallback for years.

## Build, test, release

- **Build:** `build.sh` fetches the .NET 10 SDK into `.tools/dotnet/`, then
  runs `dotnet test` and `dotnet publish -c Release`.
- **Unit tests** (xUnit): folder and title parsing, collaboration splitting,
  title cleaning and scoring against a fixture of real-world artist/title
  pairs, with recorded MusicBrainz responses. No network.
- **Integration:** a throwaway `jellyfin/jellyfin:12.4` container with an empty
  config and a dozen one-second dummy videos in the common layouts. Install the
  plugin, scan, and check the fields through the API.
- **CI** (GitHub Actions): tests on every push. On a tag `vX.Y.Z.W`, it builds
  `<Name>_X.Y.Z.W.zip` (the DLL, `meta.json`, `LICENSE` and the icon), takes its MD5,
  attaches it to a GitHub Release, and adds the version to `manifest.json` on
  `main`.
- **Install:** add the raw `manifest.json` URL under Dashboard → Plugins →
  Repositories. Jellyfin checks the zip's MD5 against the manifest. It has no
  plugin signing for any third-party plugin. Manual install (unzip into
  `plugins/` and restart) is the fallback.
- **Being found:** the official catalogue lists only plugins in Jellyfin's own
  GitHub organisation. Once the plugin has been out four weeks, list it in
  awesome-jellyfin (Metadata Providers) and the Jellyfin docs' third-party
  repository list.

## Open questions

None at present. The TheAudioDB key is settled: **no key is shipped**, and the
third mode takes the user's own key (the public free key or a paid one). The
config page links to TheAudioDB's API page and terms. Asking TheAudioDB for an
open-source project key can be revisited if users ask for it.
