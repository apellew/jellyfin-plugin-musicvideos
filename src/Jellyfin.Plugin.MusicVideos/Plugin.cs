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
    /// The description on the plugin's dashboard page. meta.json and manifest.json carry the same
    /// text; a test checks they match.
    /// </summary>
    public const string PluginDescription = "Fills in metadata for Music Videos libraries, which Jellyfin has no metadata fetcher for. Choose one of three modes in Settings. Manual (the default) makes no network calls: it takes the artist from the folder name, splitting collaborations such as \"A feat. B\" or \"A, B\"; cleans the title of tags such as \"(Official Video)\" and \"[HD]\"; and takes the year from \"[1985]\" and an event tag such as \"Eurovision 1974\" from the file name. Anything already in a video's .nfo file is never overwritten, and titles that are still just the file name are cleaned on the next refresh. MusicBrainz mode also matches each video to its recording on MusicBrainz and fills in the artist credit, the year it was first released, the original album, genres and MusicBrainz ids. Identify lists the candidates, and a weak match fills nothing rather than a guess. MusicBrainz + TheAudioDB mode, with your own free or paid TheAudioDB key, adds a description, the director and stills from the video. Works best with a folder per video: Artist/Title/Title [year].mp4. Acknowledgements: metadata comes from MusicBrainz (musicbrainz.org), whose core data is CC0 and whose genres are CC BY-NC-SA 3.0 (genres can be turned off), and from TheAudioDB (theaudiodb.com), under its terms of use. This plugin is not affiliated with or endorsed by MetaBrainz, TheAudioDB or Jellyfin. It is free software under the GPL-3.0; the source code is at https://github.com/apellew/jellyfin-plugin-musicvideos.";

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
