using System;
using System.Collections.Generic;
using System.Globalization;
using Jellyfin.Plugin.MusicVideos.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.MusicVideos;

/// <summary>
/// The Music Video Metadata plugin.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>
    /// The name shown in the dashboard, and the metadata fetcher's name.
    /// </summary>
    public const string PluginName = "Music Video Metadata";

    /// <summary>
    /// The description on the plugin's dashboard page. Jellyfin shows it as one plain paragraph, so
    /// it stays short; the details are on the settings page. meta.json and manifest.json carry the
    /// same text; a test checks they match.
    /// </summary>
    public const string PluginDescription = "Fills in the artist, title, year, album and genres of music videos, which Jellyfin has no metadata fetcher for. Manual mode, the default, works offline from folder and file names. MusicBrainz mode matches each video to its recording on MusicBrainz. MusicBrainz + TheAudioDB mode, with your own key, also adds a description, the director and stills. Values in a video's .nfo are never overwritten, and a weak match fills nothing rather than guess. Open Settings for the modes, how to name files and the full acknowledgements. Data from MusicBrainz (CC0; genres CC BY-NC-SA 3.0) and TheAudioDB. Not affiliated with MetaBrainz, TheAudioDB or Jellyfin. Free software under the GPL-3.0.";

    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">Instance of the <see cref="IApplicationPaths"/> interface.</param>
    /// <param name="xmlSerializer">Instance of the <see cref="IXmlSerializer"/> interface.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>
    /// Gets the running instance, once the server has loaded the plugin.
    /// </summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public override string Name => PluginName;

    /// <inheritdoc />
    public override Guid Id => Guid.Parse("15c21097-9c39-46b2-8785-ce4c16b1fd27");

    /// <inheritdoc />
    public override string Description => PluginDescription;

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        return new[]
        {
            new PluginPageInfo
            {
                Name = Name,
                EmbeddedResourcePath = string.Format(CultureInfo.InvariantCulture, "{0}.Configuration.configPage.html", GetType().Namespace)
            }
        };
    }
}
