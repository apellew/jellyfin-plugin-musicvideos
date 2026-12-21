using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.MusicVideos.Configuration;

/// <summary>
/// Where the plugin looks for metadata.
/// </summary>
public enum MetadataMode
{
    /// <summary>
    /// Folder and file names only. No network.
    /// </summary>
    Manual = 0,

    /// <summary>
    /// Names, then MusicBrainz.
    /// </summary>
    MusicBrainz = 1,

    /// <summary>
    /// Names, then MusicBrainz, then TheAudioDB with the user's own key.
    /// </summary>
    MusicBrainzAndTheAudioDb = 2,
}

/// <summary>
/// The plugin's settings.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets the mode. Manual by default: nothing leaves the server.
    /// </summary>
    public MetadataMode Mode { get; set; } = MetadataMode.Manual;

    /// <summary>
    /// Gets or sets the user's own TheAudioDB key. None is shipped.
    /// </summary>
    public string TheAudioDbApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether genres are filled from MusicBrainz
    /// (CC BY-NC-SA 3.0 data).
    /// </summary>
    public bool EnableGenres { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the album is filled in the online modes.
    /// </summary>
    public bool EnableAlbum { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether "&amp;" and "and" split an artist folder into
    /// several artists in Manual mode.
    /// </summary>
    public bool SplitAmpersand { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether run-together titles are split into words.
    /// </summary>
    public bool SplitCamelCase { get; set; } = true;

    /// <summary>
    /// Gets or sets the lowest match score (0 to 100) the online modes accept. Below it they
    /// fill nothing.
    /// </summary>
    public int MatchThreshold { get; set; } = 85;

    /// <summary>
    /// Gets or sets a value indicating whether "Organise music videos" only lists what it would do.
    /// </summary>
    public bool OrganiseDryRun { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether "Organise music videos" moves a video it can't name
    /// with confidence to a "zz ingest-failed" folder in its library.
    /// </summary>
    public bool OrganiseIngestFailed { get; set; }
}
