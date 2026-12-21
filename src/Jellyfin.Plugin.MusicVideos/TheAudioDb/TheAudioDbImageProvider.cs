using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.MusicVideos.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;

namespace Jellyfin.Plugin.MusicVideos.TheAudioDb;

/// <summary>
/// Offers TheAudioDB's video stills for music videos (third mode, the user's key). Jellyfin only
/// uses them where this image fetcher is turned on, or when picked in the Images dialog.
/// </summary>
public class TheAudioDbImageProvider : IRemoteImageProvider, IHasOrder
{
    private readonly TheAudioDbClient _client;
    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="TheAudioDbImageProvider"/> class.
    /// </summary>
    /// <param name="client">The TheAudioDB client.</param>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    public TheAudioDbImageProvider(TheAudioDbClient client, IHttpClientFactory httpClientFactory)
    {
        _client = client;
        _httpClientFactory = httpClientFactory;
    }

    /// <inheritdoc />
    public string Name => "TheAudioDB (Music Video Metadata)";

    /// <inheritdoc />
    public int Order => 10;

    /// <inheritdoc />
    public bool Supports(BaseItem item) => item is MusicVideo;

    /// <inheritdoc />
    public IEnumerable<ImageType> GetSupportedImages(BaseItem item) => new[] { ImageType.Primary, ImageType.Backdrop, ImageType.Thumb };

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, CancellationToken cancellationToken)
    {
        var config = Plugin.Instance?.Configuration;
        if (config is null || config.Mode != MetadataMode.MusicBrainzAndTheAudioDb
            || string.IsNullOrWhiteSpace(config.TheAudioDbApiKey)
            || !item.TryGetProviderId(TheAudioDbClient.TrackIdKey, out var id))
        {
            return Enumerable.Empty<RemoteImageInfo>();
        }

        var track = await _client.GetTrackAsync(config.TheAudioDbApiKey, id, cancellationToken).ConfigureAwait(false);
        return track is null ? Enumerable.Empty<RemoteImageInfo>() : ToImages(track, Name);
    }

    /// <inheritdoc />
    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
        => _httpClientFactory.CreateClient(nameof(TheAudioDbClient)).GetAsync(new Uri(url), cancellationToken);

    /// <summary>
    /// The images for a track: each still as a backdrop and a thumb, the first as the primary.
    /// </summary>
    /// <param name="track">The track.</param>
    /// <param name="providerName">The provider name.</param>
    /// <returns>The images.</returns>
    internal static IEnumerable<RemoteImageInfo> ToImages(TadbTrack track, string providerName)
    {
        foreach (var (url, i) in track.Screens.Select((u, i) => (u, i)))
        {
            if (i == 0)
            {
                yield return new RemoteImageInfo { ProviderName = providerName, Url = url, Type = ImageType.Primary };
            }

            yield return new RemoteImageInfo { ProviderName = providerName, Url = url, Type = ImageType.Thumb };
            yield return new RemoteImageInfo { ProviderName = providerName, Url = url, Type = ImageType.Backdrop };
        }
    }
}
