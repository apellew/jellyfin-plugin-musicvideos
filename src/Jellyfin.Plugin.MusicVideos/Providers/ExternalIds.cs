using System.Collections.Generic;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;

namespace Jellyfin.Plugin.MusicVideos.Providers;

/// <summary>
/// The MusicBrainz recording id on music videos. Core offers it for audio tracks only.
/// </summary>
public class MusicVideoRecordingId : IExternalId
{
    /// <inheritdoc />
    public string ProviderName => "MusicBrainz";

    /// <inheritdoc />
    public string Key => nameof(MetadataProvider.MusicBrainzRecording);

    /// <inheritdoc />
    public ExternalIdMediaType? Type => ExternalIdMediaType.Recording;

    /// <inheritdoc />
    public bool Supports(IHasProviderIds item) => item is MusicVideo;
}

/// <summary>
/// The link from a music video to its MusicBrainz recording.
/// </summary>
public class MusicVideoRecordingUrl : IExternalUrlProvider
{
    /// <inheritdoc />
    public string Name => "MusicBrainz";

    /// <inheritdoc />
    public IEnumerable<string> GetExternalUrls(BaseItem item)
    {
        if (item is MusicVideo && item.TryGetProviderId(MetadataProvider.MusicBrainzRecording, out var id))
        {
            yield return "https://musicbrainz.org/recording/" + id;
        }
    }
}

/// <summary>
/// The TheAudioDB track id on music videos (third mode).
/// </summary>
public class MusicVideoTheAudioDbId : IExternalId
{
    /// <inheritdoc />
    public string ProviderName => "TheAudioDB";

    /// <inheritdoc />
    public string Key => TheAudioDb.TheAudioDbClient.TrackIdKey;

    /// <inheritdoc />
    public ExternalIdMediaType? Type => ExternalIdMediaType.Track;

    /// <inheritdoc />
    public bool Supports(IHasProviderIds item) => item is MusicVideo;
}

/// <summary>
/// The link from a music video to its TheAudioDB track.
/// </summary>
public class MusicVideoTheAudioDbUrl : IExternalUrlProvider
{
    /// <inheritdoc />
    public string Name => "TheAudioDB";

    /// <inheritdoc />
    public IEnumerable<string> GetExternalUrls(BaseItem item)
    {
        if (item is MusicVideo && item.TryGetProviderId(TheAudioDb.TheAudioDbClient.TrackIdKey, out var id))
        {
            yield return "https://www.theaudiodb.com/track/" + id;
        }
    }
}
