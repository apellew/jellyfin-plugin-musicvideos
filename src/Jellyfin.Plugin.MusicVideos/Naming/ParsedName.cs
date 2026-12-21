using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.MusicVideos.Naming;

/// <summary>
/// What a music video's folder and file name say about it.
/// </summary>
/// <param name="Artists">The artists, in order. Empty if the names don't say.</param>
/// <param name="Title">The cleaned title, or null.</param>
/// <param name="Year">The year, if the name carries one such as <c>[1985]</c>.</param>
public sealed record ParsedName(IReadOnlyList<string> Artists, string? Title, int? Year)
{
    /// <summary>Gets the tags the name carries, such as an event (<c>Eurovision 1974</c>).</summary>
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();

    /// <summary>Gets the MusicBrainz recording id from an <c>[mbid-…]</c> tag, if any.</summary>
    public string? RecordingMbid { get; init; }
}
