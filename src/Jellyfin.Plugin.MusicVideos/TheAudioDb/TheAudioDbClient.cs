using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.MusicVideos.MusicBrainz;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MusicVideos.TheAudioDb;

/// <summary>A TheAudioDB track, with its music-video fields.</summary>
/// <param name="Id">TheAudioDB track id.</param>
/// <param name="Title">The track title.</param>
/// <param name="Artist">The artist.</param>
/// <param name="ArtistMbid">The artist's MusicBrainz id, if TheAudioDB has it.</param>
/// <param name="Description">The English description, if any.</param>
/// <param name="Director">The video's director, if any.</param>
/// <param name="VideoUrl">The video's link, if any.</param>
/// <param name="Screens">Video stills.</param>
/// <param name="Thumb">The track thumbnail, if any.</param>
public sealed record TadbTrack(
    string Id,
    string Title,
    string Artist,
    string? ArtistMbid,
    string? Description,
    string? Director,
    string? VideoUrl,
    IReadOnlyList<string> Screens,
    string? Thumb)
{
    /// <summary>Gets a value indicating whether the track has any music-video data.</summary>
    public bool HasVideoData => VideoUrl is not null || Director is not null || Screens.Count > 0 || Description is not null;
}

/// <summary>
/// A small TheAudioDB client. It uses the user's own key (none is shipped), keeps to 30 requests a
/// minute, never logs the key, and caches for 30 days.
/// </summary>
public class TheAudioDbClient
{
    /// <summary>The provider id key for a TheAudioDB track.</summary>
    public const string TrackIdKey = "TheAudioDbTrack";

    private static readonly TimeSpan CacheLifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(2.1);
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTime _lastRequest = DateTime.MinValue;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<TheAudioDbClient> _logger;
    private readonly string _cacheDir;

    /// <summary>
    /// Initializes a new instance of the <see cref="TheAudioDbClient"/> class.
    /// </summary>
    /// <param name="httpClientFactory">The server's HTTP client factory.</param>
    /// <param name="applicationPaths">The server's paths, for the cache.</param>
    /// <param name="logger">The logger.</param>
    public TheAudioDbClient(IHttpClientFactory httpClientFactory, IApplicationPaths applicationPaths, ILogger<TheAudioDbClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _cacheDir = Path.Combine(applicationPaths.CachePath, "music-video-metadata", "theaudiodb");
    }

    /// <summary>
    /// Finds the track for a song, with music-video data if TheAudioDB has it: first by the
    /// MusicBrainz recording id, then by artist and title.
    /// </summary>
    /// <param name="key">The user's key.</param>
    /// <param name="recordingMbid">The MusicBrainz recording id, if known.</param>
    /// <param name="artist">The first artist.</param>
    /// <param name="artistMbid">The artist's MusicBrainz id, if known.</param>
    /// <param name="title">The title.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The track, or null.</returns>
    public async Task<TadbTrack?> FindTrackAsync(string key, string? recordingMbid, string artist, string? artistMbid, string title, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        if (recordingMbid is not null && Guid.TryParse(recordingMbid, out var mbid))
        {
            var byId = ParseTracks(await GetAsync(key, $"track-mb.php?i={mbid:D}", cancellationToken).ConfigureAwait(false));
            var hit = byId.FirstOrDefault(t => t.HasVideoData);
            if (hit is not null)
            {
                return hit;
            }
        }

        var found = ParseTracks(await GetAsync(
            key,
            "searchtrack.php?s=" + Uri.EscapeDataString(artist) + "&t=" + Uri.EscapeDataString(title),
            cancellationToken).ConfigureAwait(false));
        return PickTrack(found, artist, artistMbid, title);
    }

    /// <summary>Gets a track by its TheAudioDB id.</summary>
    /// <param name="key">The user's key.</param>
    /// <param name="trackId">The track id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The track, or null.</returns>
    public async Task<TadbTrack?> GetTrackAsync(string key, string trackId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key) || !long.TryParse(trackId, out var id))
        {
            return null;
        }

        return ParseTracks(await GetAsync(key, "track.php?h=" + id, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
    }

    /// <summary>
    /// Picks the search result that is our song: same title, and the same artist (by MusicBrainz
    /// id when both have one). Prefers one with music-video data.
    /// </summary>
    /// <param name="tracks">The search results.</param>
    /// <param name="artist">Our artist.</param>
    /// <param name="artistMbid">Our artist's MusicBrainz id, if known.</param>
    /// <param name="title">Our title.</param>
    /// <returns>The track, or null.</returns>
    internal static TadbTrack? PickTrack(IReadOnlyList<TadbTrack> tracks, string artist, string? artistMbid, string title)
    {
        var t = RecordingMatcher.BaseTitle(title);
        var a = Naming.NameParser.Normalise(artist);
        return tracks
            .Where(x => RecordingMatcher.BaseTitle(x.Title) == t)
            .Where(x => artistMbid is not null && x.ArtistMbid is not null
                ? string.Equals(x.ArtistMbid, artistMbid, StringComparison.OrdinalIgnoreCase)
                : Naming.NameParser.Normalise(x.Artist) == a)
            .OrderByDescending(x => x.HasVideoData)
            .ThenByDescending(x => x.Screens.Count)
            .FirstOrDefault();
    }

    /// <summary>Reads the <c>track</c> array of a TheAudioDB response.</summary>
    /// <param name="json">The body, or null.</param>
    /// <returns>The tracks.</returns>
    internal static IReadOnlyList<TadbTrack> ParseTracks(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return Array.Empty<TadbTrack>();
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("track", out var arr) || arr.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<TadbTrack>();
            }

            return arr.EnumerateArray().Select(t => new TadbTrack(
                    S(t, "idTrack") ?? string.Empty,
                    S(t, "strTrack") ?? string.Empty,
                    S(t, "strArtist") ?? string.Empty,
                    S(t, "strMusicBrainzArtistID"),
                    S(t, "strDescriptionEN"),
                    S(t, "strMusicVidDirector"),
                    S(t, "strMusicVid"),
                    new[] { "strMusicVidScreen1", "strMusicVidScreen2", "strMusicVidScreen3", "strMusicVidScreen4" }
                        .Select(k => S(t, k)).OfType<string>().ToList(),
                    S(t, "strTrackThumb")))
                .Where(t => t.Id.Length > 0)
                .ToList();
        }
        catch (JsonException)
        {
            return Array.Empty<TadbTrack>();
        }
    }

    private static string? S(JsonElement e, string name)
        => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.GetString()) ? p.GetString()!.Trim() : null;

    private async Task<string?> GetAsync(string key, string path, CancellationToken cancellationToken)
    {
        // The cache name leaves the key out: changing the key doesn't empty the cache.
        var cacheFile = Path.Combine(_cacheDir, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..32] + ".json");
        try
        {
            if (File.Exists(cacheFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cacheFile) < CacheLifetime)
            {
                return await File.ReadAllTextAsync(cacheFile, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (IOException)
        {
        }

        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var wait = _lastRequest + MinimumInterval - DateTime.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
            }

            var url = "https://www.theaudiodb.com/api/v1/json/" + Uri.EscapeDataString(key.Trim()) + "/" + path;
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.Clear();
            request.Headers.TryAddWithoutValidation("User-Agent", MusicBrainzClient.UserAgent);
            var client = _httpClientFactory.CreateClient(nameof(TheAudioDbClient));
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            _lastRequest = DateTime.UtcNow;
            if (!response.IsSuccessStatusCode)
            {
                // The path, never the URL: the URL holds the key.
                _logger.LogWarning("TheAudioDB answered {Status} for {Path}", (int)response.StatusCode, path);
                return null;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                Directory.CreateDirectory(_cacheDir);
                await File.WriteAllTextAsync(cacheFile, body, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException)
            {
            }

            return body;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("TheAudioDB request failed for {Path}: {Message}", path, ex.Message);
            _lastRequest = DateTime.UtcNow;
            return null;
        }
        finally
        {
            Gate.Release();
        }
    }
}
