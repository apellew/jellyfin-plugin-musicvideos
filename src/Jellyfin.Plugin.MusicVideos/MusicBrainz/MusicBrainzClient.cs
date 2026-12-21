using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MusicVideos.MusicBrainz;

/// <summary>
/// A small MusicBrainz web-service client. All requests from the server share one queue at one
/// request a second, send the project's User-Agent, retry politely when MusicBrainz is busy, and
/// are cached on disk for 30 days.
/// </summary>
public class MusicBrainzClient
{
    /// <summary>The project URL, the contact in the User-Agent. Never a personal email.</summary>
    public const string ProjectUrl = "https://github.com/apellew/jellyfin-plugin-musicvideos";

    private const string BaseUrl = "https://musicbrainz.org/ws/2/";
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromDays(30);
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTime _lastRequest = DateTime.MinValue;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<MusicBrainzClient> _logger;
    private readonly string _cacheDir;

    /// <summary>
    /// Initializes a new instance of the <see cref="MusicBrainzClient"/> class.
    /// </summary>
    /// <param name="httpClientFactory">The server's HTTP client factory.</param>
    /// <param name="applicationPaths">The server's paths, for the cache.</param>
    /// <param name="logger">The logger.</param>
    public MusicBrainzClient(IHttpClientFactory httpClientFactory, IApplicationPaths applicationPaths, ILogger<MusicBrainzClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _cacheDir = Path.Combine(applicationPaths.CachePath, "music-video-metadata", "musicbrainz");
    }

    /// <summary>Gets the User-Agent sent with every request.</summary>
    public static string UserAgent { get; } =
        $"Jellyfin-MusicVideoMetadata/{typeof(MusicBrainzClient).Assembly.GetName().Version} ( {ProjectUrl} )";

    /// <summary>Gets or sets the smallest gap between two requests. One second by MusicBrainz's rules.</summary>
    internal static TimeSpan MinimumInterval { get; set; } = TimeSpan.FromSeconds(1.1);

    /// <summary>
    /// Searches for audio recordings of a song by an artist.
    /// </summary>
    /// <param name="artist">The artist (the first one is usually best).</param>
    /// <param name="title">The song title.</param>
    /// <param name="releasedUpTo">If set, only recordings first released in or before this year.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The recordings, or an empty list if MusicBrainz couldn't be reached.</returns>
    public async Task<IReadOnlyList<MbRecording>> SearchRecordingsAsync(string artist, string title, int? releasedUpTo, CancellationToken cancellationToken)
    {
        var query = $"artist:{Quote(artist)} AND recording:{Quote(title)}";
        if (releasedUpTo is int year)
        {
            query += $" AND firstreleasedate:[* TO {year.ToString(System.Globalization.CultureInfo.InvariantCulture)}]";
        }

        var json = await GetAsync("recording?fmt=json&limit=100&query=" + Uri.EscapeDataString(query), cancellationToken).ConfigureAwait(false);
        return json is null ? Array.Empty<MbRecording>() : MbJson.ParseSearch(json);
    }

    /// <summary>
    /// Looks a recording up by its MBID, with credits, releases, genres and relationships.
    /// </summary>
    /// <param name="recordingId">The recording MBID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The recording, or null.</returns>
    public async Task<MbRecording?> GetRecordingAsync(string recordingId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(recordingId, out var id))
        {
            return null;
        }

        var json = await GetAsync($"recording/{id:D}?fmt=json&inc=artist-credits+releases+release-groups+genres+recording-rels", cancellationToken).ConfigureAwait(false);
        return json is null ? null : MbJson.ParseLookup(json);
    }

    /// <summary>
    /// Gets an artist's genres.
    /// </summary>
    /// <param name="artistId">The artist MBID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The genres, or an empty list.</returns>
    public async Task<IReadOnlyList<MbGenre>> GetArtistGenresAsync(string artistId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(artistId, out var id))
        {
            return Array.Empty<MbGenre>();
        }

        var json = await GetAsync($"artist/{id:D}?fmt=json&inc=genres", cancellationToken).ConfigureAwait(false);
        return json is null ? Array.Empty<MbGenre>() : MbJson.ParseArtistGenres(json);
    }

    /// <summary>Quotes a value for a MusicBrainz (Lucene) search.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The quoted value.</returns>
    internal static string Quote(string value)
        => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private async Task<string?> GetAsync(string path, CancellationToken cancellationToken)
    {
        var cacheFile = Path.Combine(_cacheDir, Hash(path) + ".json");
        try
        {
            if (File.Exists(cacheFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cacheFile) < CacheLifetime)
            {
                return await File.ReadAllTextAsync(cacheFile, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (IOException ex)
        {
            _logger.LogDebug(ex, "Could not read the MusicBrainz cache file {File}", cacheFile);
        }

        for (var attempt = 1; attempt <= 6; attempt++)
        {
            HttpStatusCode status;
            await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var wait = _lastRequest + MinimumInterval - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, BaseUrl + path);
                request.Headers.UserAgent.Clear();
                request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                var client = _httpClientFactory.CreateClient(nameof(MusicBrainzClient));
                using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                _lastRequest = DateTime.UtcNow;
                status = response.StatusCode;
                if (response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    await SaveCacheAsync(cacheFile, body, cancellationToken).ConfigureAwait(false);
                    return body;
                }

                if (status == HttpStatusCode.NotFound)
                {
                    return null;
                }
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "MusicBrainz request failed: {Path}", path);
                status = HttpStatusCode.ServiceUnavailable;
                _lastRequest = DateTime.UtcNow;
            }
            finally
            {
                Gate.Release();
            }

            if (status != HttpStatusCode.ServiceUnavailable && status != HttpStatusCode.TooManyRequests)
            {
                _logger.LogWarning("MusicBrainz answered {Status} for {Path}", (int)status, path);
                return null;
            }

            // Busy: back off, with jitter so many servers don't retry in step.
            var backoff = TimeSpan.FromSeconds(Math.Min(2 << attempt, 60) + (Random.Shared.NextDouble() * 2));
            _logger.LogDebug("MusicBrainz is busy; retrying {Path} in {Seconds:F1}s", path, backoff.TotalSeconds);
            await Task.Delay(backoff, cancellationToken).ConfigureAwait(false);
        }

        _logger.LogWarning("MusicBrainz stayed busy; gave up on {Path}", path);
        return null;
    }

    private async Task SaveCacheAsync(string file, string body, CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(_cacheDir);
            await File.WriteAllTextAsync(file, body, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            _logger.LogDebug(ex, "Could not write the MusicBrainz cache file {File}", file);
        }
    }

    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..32];
}
