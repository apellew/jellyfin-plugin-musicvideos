using System;
using System.IO;
using System.Xml;

namespace Jellyfin.Plugin.MusicVideos.Providers;

/// <summary>
/// Looks inside a music video's own .nfo file (<c>Title.nfo</c> beside <c>Title.ext</c>), the one
/// Jellyfin reads and writes for music videos.
/// </summary>
internal static class NfoFile
{
    /// <summary>
    /// Gets a value indicating whether the video's .nfo names at least one artist.
    /// </summary>
    /// <param name="videoPath">The video file's path.</param>
    /// <returns>True if the .nfo has a non-empty <c>&lt;artist&gt;</c>.</returns>
    public static bool HasArtist(string videoPath)
    {
        var nfo = Path.ChangeExtension(videoPath, ".nfo");
        if (!File.Exists(nfo))
        {
            return false;
        }

        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, CheckCharacters = false };
            using var reader = XmlReader.Create(nfo, settings);
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Depth == 1
                    && string.Equals(reader.Name, "artist", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(reader.ReadElementContentAsString()))
                {
                    return true;
                }
            }
        }
        catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException)
        {
            // A broken .nfo: Jellyfin won't read artists from it either.
        }

        return false;
    }
}
