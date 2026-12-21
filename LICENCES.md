# Licences

## This plugin

**GPL-3.0-only.** Copyright (C) 2026 Andy Pellew and contributors. The full text is
in [`LICENSE`](LICENSE), and the release zip carries a copy of it. The source is this
repository, so every release has its source beside it.

## What the release zip contains

The zip holds `Jellyfin.Plugin.MusicVideos.dll` (ours), `meta.json` (ours) and
`LICENSE`. **No third-party code is shipped.** `scripts/check-licences.sh` fails the
build if anything else ends up in the publish folder.

## Built against, not shipped

The server supplies these at run time. The plugin references them with
`ExcludeAssets="runtime"`, so none of their DLLs goes in the zip. The test project
loads them in full to run the tests, which ships nothing.

| Package | Version | Licence | Source | What it asks of us |
|---|---|---|---|---|
| Jellyfin.Controller | 12.4.0 | GPL-3.0-only | https://github.com/jellyfin/jellyfin | A plugin built on it is a GPL-3.0 work: ours is GPL-3.0, with source published |
| Jellyfin.Model | 12.4.0 | GPL-3.0-only | https://github.com/jellyfin/jellyfin | As above |
| Jellyfin.Common, Jellyfin.Data, Jellyfin.Extensions, Jellyfin.Naming, Jellyfin.MediaEncoding.Keyframes (pulled in by the two above) | 12.4.0 | GPL-3.0-only | https://github.com/jellyfin/jellyfin | As above |
| Microsoft.Extensions.* (pulled in by Jellyfin.Controller) | 10.0.x | MIT | https://github.com/dotnet/runtime | Nothing, since nothing is shipped. Part of the .NET runtime the server already carries |

## Test-only, never shipped

Used by `tests/` only. Nothing from them goes in the zip.

| Package | Version | Licence | Copyright | Source |
|---|---|---|---|---|
| xunit.v3 (and its xunit.v3.* parts) | 4.0.x | Apache-2.0 | Copyright (C) .NET Foundation | https://github.com/xunit/xunit |
| xunit.runner.visualstudio | 4.0.x | Apache-2.0 | Copyright (C) .NET Foundation | https://github.com/xunit/visualstudio.xunit |
| Microsoft.NET.Test.Sdk (and Microsoft.TestPlatform.*, Microsoft.CodeCoverage) | 18.x | MIT | © Microsoft Corporation | https://github.com/microsoft/vstest |
| Microsoft.Testing.Platform (and its extensions, pulled in by xunit.v3) | 2.x | MIT | © Microsoft Corporation | https://github.com/microsoft/testfx |

Apache-2.0 and MIT ask for their notices to go with any copy *distributed*. These are
not distributed: they are restored from NuGet to run the tests.

## Build tools, not shipped

| Tool | Licence | Source |
|---|---|---|
| .NET SDK 10 (fetched by `build.sh` into `.tools/dotnet`) | MIT | https://github.com/dotnet/sdk |
| `dotnet-install.sh` | MIT | https://github.com/dotnet/install-scripts |
| GitHub Action `actions/checkout` (CI only) | MIT | https://github.com/actions/checkout |

## Data sources (online modes only)

Data is not code, but its terms apply to what the plugin fills in.

| Source | Terms | What it asks |
|---|---|---|
| MusicBrainz core data (artists, recordings, dates, ids) | CC0 | Nothing |
| MusicBrainz genres and tags | CC BY-NC-SA 3.0 (https://musicbrainz.org/doc/About/Data_License) | Credit MusicBrainz, non-commercial, share-alike. Hence the genres switch, and the credit on the configuration page and in the README |
| MusicBrainz API | https://musicbrainz.org/doc/MusicBrainz_API/Rate_Limiting | 1 request a second, a meaningful User-Agent with a contact URL |
| TheAudioDB (third mode, the user's own key) | https://www.theaudiodb.com/docs_terms_of_use.php | Name TheAudioDB as the source and link back. No key of ours is shipped |
