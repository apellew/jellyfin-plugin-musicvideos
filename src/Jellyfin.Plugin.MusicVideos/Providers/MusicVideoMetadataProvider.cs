using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.MusicVideos.Configuration;
using Jellyfin.Plugin.MusicVideos.MusicBrainz;
using Jellyfin.Plugin.MusicVideos.Naming;
using Jellyfin.Plugin.MusicVideos.TheAudioDb;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Jellyfin.Data.Enums;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MusicVideos.Providers;

/// <summary>
/// The metadata fetcher for music videos.
/// </summary>
public class MusicVideoMetadataProvider : IRemoteMetadataProvider<MusicVideo, MusicVideoInfo>, IHasOrder
{
    /// <summary>
    /// The first-release year of each video's confident MusicBrainz match, by path, for
    /// <see cref="FileNameTitleFixer"/> to apply after the refresh: Jellyfin keeps an existing year
    /// over a fetcher's.
    /// </summary>
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> MatchedYears = new(StringComparer.Ordinal);

    private readonly ILibraryManager _libraryManager;
    private readonly MusicBrainzClient _musicBrainz;
    private readonly TheAudioDbClient _theAudioDb;
    private readonly ILogger<MusicVideoMetadataProvider> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="MusicVideoMetadataProvider"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="musicBrainz">The MusicBrainz client.</param>
    /// <param name="theAudioDb">The TheAudioDB client.</param>
    /// <param name="logger">The logger.</param>
    public MusicVideoMetadataProvider(ILibraryManager libraryManager, MusicBrainzClient musicBrainz, TheAudioDbClient theAudioDb, ILogger<MusicVideoMetadataProvider> logger)
    {
        _libraryManager = libraryManager;
        _musicBrainz = musicBrainz;
        _theAudioDb = theAudioDb;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => Plugin.PluginName;

    /// <inheritdoc />
    public int Order => 0;

    private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

    /// <inheritdoc />
    public async Task<MetadataResult<MusicVideo>> GetMetadata(MusicVideoInfo info, CancellationToken cancellationToken)
    {
        var result = new MetadataResult<MusicVideo> { Item = new MusicVideo() };
        if (string.IsNullOrEmpty(info.Path))
        {
            return result;
        }

        var config = Config;
        var parsed = ParsePath(info.Path, config);
        _logger.LogDebug(
            "Names of {Path}: artists [{Artists}], title {Title}, year {Year}",
            info.Path,
            string.Join("; ", parsed.Artists),
            parsed.Title,
            parsed.Year);

        // Core joins a fetcher's artists to the .nfo's instead of keeping the .nfo's, so when the
        // .nfo names an artist we offer none: hand-written artists win.
        var existing = info.Artists;
        var nfoHasArtist = existing is not { Count: > 0 } && NfoFile.HasArtist(info.Path);
        if (nfoHasArtist)
        {
            parsed = parsed with { Artists = Array.Empty<string>() };
        }

        Fill(result, parsed, existing);

        if (config.Mode != MetadataMode.Manual)
        {
            var artists = existing is { Count: > 0 } ? existing : parsed.Artists;
            var title = IsRawFileName(info.Name, info.Path) ? parsed.Title : info.Name;
            await FillFromMusicBrainz(result, info, parsed.RecordingMbid, artists, title, parsed.Year, existing is { Count: > 0 } || nfoHasArtist, config, cancellationToken).ConfigureAwait(false);
        }

        if (config.Mode == MetadataMode.MusicBrainzAndTheAudioDb && !string.IsNullOrWhiteSpace(config.TheAudioDbApiKey))
        {
            var item = result.Item;
            var artist = item.Artists.FirstOrDefault() ?? existing?.FirstOrDefault();
            var song = item.Name ?? parsed.Title;
            if (artist is not null && song is not null)
            {
                var track = await _theAudioDb.FindTrackAsync(
                    config.TheAudioDbApiKey,
                    item.GetProviderId(MetadataProvider.MusicBrainzRecording),
                    artist,
                    item.GetProviderId(MetadataProvider.MusicBrainzArtist),
                    song,
                    cancellationToken).ConfigureAwait(false);
                if (track is not null)
                {
                    FillFromTheAudioDb(result, track);
                }
            }
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(MusicVideoInfo searchInfo, CancellationToken cancellationToken)
    {
        var config = Config;
        if (config.Mode == MetadataMode.Manual)
        {
            return Enumerable.Empty<RemoteSearchResult>();
        }

        var results = new List<RemoteSearchResult>();
        if (searchInfo.TryGetProviderId(MetadataProvider.MusicBrainzRecording, out var id))
        {
            var r = await _musicBrainz.GetRecordingAsync(id, cancellationToken).ConfigureAwait(false);
            if (r is not null)
            {
                results.Add(ToSearchResult(r, null));
            }

            return results;
        }

        var parsed = string.IsNullOrEmpty(searchInfo.Path) ? null : ParsePath(searchInfo.Path, config);
        var artists = searchInfo.Artists is { Count: > 0 } ? searchInfo.Artists : parsed?.Artists ?? Array.Empty<string>();
        var title = string.IsNullOrWhiteSpace(searchInfo.Name) || IsRawFileName(searchInfo.Name, searchInfo.Path) ? parsed?.Title : searchInfo.Name;
        if (artists.Count == 0 || string.IsNullOrWhiteSpace(title))
        {
            return results;
        }

        var found = await _musicBrainz.SearchRecordingsAsync(artists[0], title, null, cancellationToken).ConfigureAwait(false);
        foreach (var c in RecordingMatcher.Score(new MatchQuery(artists, title), found).Take(15))
        {
            results.Add(ToSearchResult(c.Recording, c.Score));
        }

        return results;
    }

    /// <inheritdoc />
    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    /// <summary>
    /// Fills a result from what the names say. Artists already on the item (from its .nfo or
    /// an edit) are kept as they are: core joins ours to them, so we hand back the same list.
    /// </summary>
    /// <param name="result">The result to fill.</param>
    /// <param name="parsed">What the names say.</param>
    /// <param name="existingArtists">The item's artists now.</param>
    internal static void Fill(MetadataResult<MusicVideo> result, ParsedName parsed, IReadOnlyList<string>? existingArtists)
    {
        var item = result.Item;
        if (parsed.Title is not null)
        {
            item.Name = parsed.Title;
            result.HasMetadata = true;
        }

        if (existingArtists is { Count: > 0 })
        {
            item.Artists = existingArtists.ToArray();
        }
        else if (parsed.Artists.Count > 0)
        {
            item.Artists = parsed.Artists.ToArray();
            result.HasMetadata = true;
        }

        if (parsed.Year is int year)
        {
            SetYear(item, year);
            result.HasMetadata = true;
        }

        if (parsed.Tags.Count > 0)
        {
            item.Tags = parsed.Tags.ToArray();
            result.HasMetadata = true;
        }

        if (parsed.RecordingMbid is not null)
        {
            item.SetProviderId(MetadataProvider.MusicBrainzRecording, parsed.RecordingMbid);
            result.HasMetadata = true;
        }
    }

    /// <summary>
    /// Fills a result from a MusicBrainz match.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <param name="recording">The recording looked up (with genres and relations).</param>
    /// <param name="year">The song's year.</param>
    /// <param name="album">The album, if any.</param>
    /// <param name="genres">Genres to set, at most three.</param>
    /// <param name="keepArtists">Whether the item's artists are already set and must be kept.</param>
    /// <param name="keepYear">Whether the name's own year is kept.</param>
    internal static void FillFromRecording(MetadataResult<MusicVideo> result, MbRecording recording, int? year, MbRelease? album, IReadOnlyList<string> genres, bool keepArtists, bool keepYear)
    {
        var item = result.Item;
        result.HasMetadata = true;
        item.Name = Plain(recording.Title);
        if (!keepArtists && recording.Credits.Count > 0)
        {
            item.Artists = recording.Credits.Select(c => Plain(c.Name)).ToArray();
        }

        if (!keepYear && year is int y)
        {
            SetYear(item, y);
        }

        if (album is not null)
        {
            item.Album = Plain(album.GroupTitle ?? album.Title);
            if (album.GroupId is not null)
            {
                item.SetProviderId(MetadataProvider.MusicBrainzReleaseGroup, album.GroupId);
            }
        }

        if (genres.Count > 0)
        {
            item.Genres = genres.ToArray();
        }

        item.SetProviderId(MetadataProvider.MusicBrainzRecording, recording.Id);
        if (recording.Credits.Count > 0 && recording.Credits[0].Id.Length > 0)
        {
            item.SetProviderId(MetadataProvider.MusicBrainzArtist, recording.Credits[0].Id);
        }
    }

    /// <summary>
    /// Fills the description and director from TheAudioDB, and stores its track id for the images.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <param name="track">The track.</param>
    internal static void FillFromTheAudioDb(MetadataResult<MusicVideo> result, TadbTrack track)
    {
        var item = result.Item;
        item.SetProviderId(TheAudioDbClient.TrackIdKey, track.Id);
        result.HasMetadata = true;
        if (track.Description is not null)
        {
            item.Overview = track.Description;
        }

        if (track.Director is not null)
        {
            result.AddPerson(new PersonInfo { Name = track.Director, Type = PersonKind.Director });
        }
    }

    /// <summary>
    /// Picks up to three genres: the recording's, else the first artist's, by votes.
    /// </summary>
    /// <param name="recordingGenres">The recording's genres.</param>
    /// <param name="artistGenres">The artist's genres.</param>
    /// <returns>The genres, title-cased.</returns>
    internal static IReadOnlyList<string> PickGenres(IReadOnlyList<MbGenre> recordingGenres, IReadOnlyList<MbGenre> artistGenres)
    {
        var source = recordingGenres.Count > 0 ? recordingGenres : artistGenres;
        return source
            .OrderByDescending(g => g.Count)
            .Take(3)
            .Select(g => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(g.Name))
            .ToList();
    }

    /// <summary>
    /// Gets a value indicating whether a name is still just the video's file name.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="path">The video's path.</param>
    /// <returns>True if the name is the file name without its extension.</returns>
    internal static bool IsRawFileName(string? name, string? path)
    {
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path))
        {
            return string.IsNullOrEmpty(name);
        }

        return string.Equals(
            name.Normalize(NormalizationForm.FormC),
            Path.GetFileNameWithoutExtension(path).Normalize(NormalizationForm.FormC),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Swaps MusicBrainz's typographic hyphens, apostrophes and quotes for plain ones, so names
    /// match what people type and the artists already in a library.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The plain text.</returns>
    internal static string Plain(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            sb.Append(c switch
            {
                '\u2010' or '\u2011' or '\u2012' or '\u2013' => '-',
                '\u2018' or '\u2019' or '\u02BC' => '\'',
                '\u201C' or '\u201D' => '"',
                _ => c,
            });
        }

        return sb.ToString();
    }

    private static void SetYear(MusicVideo item, int year)
    {
        item.ProductionYear = year;
        item.PremiereDate = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    }

    private RemoteSearchResult ToSearchResult(MbRecording r, int? score)
    {
        var date = r.Releases.Where(x => string.Equals(x.Status, "Official", StringComparison.OrdinalIgnoreCase) && x.Date is not null)
            .Select(x => x.Date).OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault() ?? r.FirstReleaseDate;
        var result = new RemoteSearchResult
        {
            Name = r.Title,
            ProductionYear = RecordingMatcher.YearOf(date),
            SearchProviderName = Name,
            Overview = string.Join(
                " · ",
                new[] { r.CreditText, r.Disambiguation, score is null ? null : "match " + score.Value.ToString(CultureInfo.InvariantCulture) + "%" }
                    .Where(s => !string.IsNullOrEmpty(s))),
            Artists = r.Credits.Select(c => new RemoteSearchResult { Name = c.Name }).ToArray(),
        };
        result.SetProviderId(MetadataProvider.MusicBrainzRecording, r.Id);
        return result;
    }

    private async Task FillFromMusicBrainz(
        MetadataResult<MusicVideo> result,
        MusicVideoInfo info,
        string? nameMbid,
        IReadOnlyList<string> artists,
        string? title,
        int? nameYear,
        bool keepArtists,
        PluginConfiguration config,
        CancellationToken cancellationToken)
    {
        MbRecording? recording;
        int? year;
        MbRelease? album;

        // A stored id (from Identify, an earlier match or the .nfo), else an [mbid-…] in the
        // name, is looked up directly.
        var storedId = info.GetProviderId(MetadataProvider.MusicBrainzRecording) ?? nameMbid;
        if (storedId is not null)
        {
            recording = await _musicBrainz.GetRecordingAsync(storedId, cancellationToken).ConfigureAwait(false);
            if (recording is null)
            {
                return;
            }

            var m = RecordingMatcher.Match(new MatchQuery(recording.Credits.Select(c => c.Name).ToList(), recording.Title), new[] { recording }, 0);
            year = m?.Year;
            album = m?.Album;
        }
        else
        {
            if (artists.Count == 0 || string.IsNullOrWhiteSpace(title))
            {
                return;
            }

            var query = new MatchQuery(artists, title);
            var found = (await _musicBrainz.SearchRecordingsAsync(artists[0], title, null, cancellationToken).ConfigureAwait(false)).ToList();
            var match = RecordingMatcher.Match(query, found, config.MatchThreshold);

            // A big song has hundreds of recordings, and the original may not be on the first page:
            // ask again for recordings released before the year found, until nothing earlier turns up.
            for (var i = 0; i < 3 && match?.Year is int y; i++)
            {
                var earlier = await _musicBrainz.SearchRecordingsAsync(artists[0], title, y - 1, cancellationToken).ConfigureAwait(false);
                var seen = found.Select(r => r.Id).ToHashSet();
                var added = earlier.Where(r => seen.Add(r.Id)).ToList();
                if (added.Count == 0)
                {
                    break;
                }

                found.AddRange(added);
                var better = RecordingMatcher.Match(query, found, config.MatchThreshold);
                if (better?.Year is not int by || by >= y)
                {
                    break;
                }

                match = better;
            }

            if (match is null)
            {
                _logger.LogInformation(
                    "No MusicBrainz match good enough for {Path} ({Artists} - {Title}); best: {Best}. Use Identify to pick one.",
                    info.Path,
                    string.Join(", ", artists),
                    title,
                    string.Join(" | ", RecordingMatcher.Score(new MatchQuery(artists, title), found).Take(3)
                        .Select(c => $"{c.Recording.CreditText} - {c.Recording.Title} ({c.Score})")));
                return;
            }

            _logger.LogDebug("MusicBrainz match for {Path}: {Id} score {Score}", info.Path, match.Best.Id, match.Score);
            year = match.Year;
            album = match.Album;
            recording = await _musicBrainz.GetRecordingAsync(match.Best.Id, cancellationToken).ConfigureAwait(false) ?? match.Best;
        }

        IReadOnlyList<string> genres = Array.Empty<string>();
        if (config.EnableGenres)
        {
            var artistGenres = recording.Genres.Count == 0 && recording.Credits.Count > 0
                ? await _musicBrainz.GetArtistGenresAsync(recording.Credits[0].Id, cancellationToken).ConfigureAwait(false)
                : Array.Empty<MbGenre>();
            genres = PickGenres(recording.Genres, artistGenres);
        }

        if (year is int matchedYear && nameYear is null && !string.IsNullOrEmpty(info.Path))
        {
            MatchedYears[info.Path] = matchedYear;
        }

        FillFromRecording(result, recording, year, config.EnableAlbum ? album : null, genres, keepArtists, nameYear.HasValue);
    }

    private ParsedName ParsePath(string path, PluginConfiguration config)
    {
        return NameParser.Parse(
            path,
            LibraryRoots.Find(_libraryManager, path),
            new NameParserOptions { SplitAmpersand = config.SplitAmpersand, SplitCamelCase = config.SplitCamelCase });
    }
}
