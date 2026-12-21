using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Jellyfin.Plugin.MusicVideos.MusicBrainz;

/// <summary>An artist in a MusicBrainz artist credit.</summary>
/// <param name="Id">The artist's MBID.</param>
/// <param name="Name">The name as credited.</param>
/// <param name="JoinPhrase">The text after it, such as " feat. ".</param>
public sealed record MbCredit(string Id, string Name, string JoinPhrase);

/// <summary>A release a recording appears on.</summary>
/// <param name="Id">The release MBID.</param>
/// <param name="Title">The release title.</param>
/// <param name="Status">Official, Promotion, Bootleg or Pseudo-Release.</param>
/// <param name="Date">The release date (YYYY, YYYY-MM or YYYY-MM-DD), if known.</param>
/// <param name="GroupId">The release group MBID.</param>
/// <param name="GroupTitle">The release group title.</param>
/// <param name="PrimaryType">Album, Single, EP, Other…</param>
/// <param name="SecondaryTypes">Compilation, Live, Soundtrack, Remix, DJ-mix…</param>
public sealed record MbRelease(
    string Id,
    string Title,
    string? Status,
    string? Date,
    string? GroupId,
    string? GroupTitle,
    string? PrimaryType,
    IReadOnlyList<string> SecondaryTypes);

/// <summary>A genre with its vote count.</summary>
/// <param name="Name">The genre.</param>
/// <param name="Count">The votes.</param>
public sealed record MbGenre(string Name, int Count);

/// <summary>A MusicBrainz recording, from a search or a lookup.</summary>
/// <param name="Id">The recording MBID.</param>
/// <param name="Title">The title.</param>
/// <param name="Disambiguation">The disambiguation comment, such as "live, 2002".</param>
/// <param name="IsVideo">Whether the recording is a video.</param>
/// <param name="FirstReleaseDate">The first release date, if known.</param>
/// <param name="SearchScore">The search score (0–100), or 0 for a lookup.</param>
/// <param name="Credits">The artist credit.</param>
/// <param name="Releases">The releases it is on.</param>
/// <param name="Genres">Its genres (lookup only).</param>
/// <param name="VideoRecordingIds">Recordings linked as its music video (lookup only).</param>
public sealed record MbRecording(
    string Id,
    string Title,
    string Disambiguation,
    bool IsVideo,
    string? FirstReleaseDate,
    int SearchScore,
    IReadOnlyList<MbCredit> Credits,
    IReadOnlyList<MbRelease> Releases,
    IReadOnlyList<MbGenre> Genres,
    IReadOnlyList<string> VideoRecordingIds)
{
    /// <summary>Gets the artist credit as one line, as MusicBrainz shows it.</summary>
    public string CreditText => string.Concat(Credits.Select(c => c.Name + c.JoinPhrase));
}

/// <summary>
/// Reads MusicBrainz JSON (web service v2) into the records above. Missing fields are tolerated.
/// </summary>
public static class MbJson
{
    /// <summary>Reads the recordings from a <c>recording?query=</c> search.</summary>
    /// <param name="json">The response body.</param>
    /// <returns>The recordings, in the order given.</returns>
    public static IReadOnlyList<MbRecording> ParseSearch(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("recordings", out var recs) || recs.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<MbRecording>();
        }

        return recs.EnumerateArray().Select(ParseRecording).ToList();
    }

    /// <summary>Reads a <c>recording/{id}</c> lookup.</summary>
    /// <param name="json">The response body.</param>
    /// <returns>The recording.</returns>
    public static MbRecording ParseLookup(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return ParseRecording(doc.RootElement);
    }

    /// <summary>Reads the genres from an <c>artist/{id}?inc=genres</c> lookup.</summary>
    /// <param name="json">The response body.</param>
    /// <returns>The genres.</returns>
    public static IReadOnlyList<MbGenre> ParseArtistGenres(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return Genres(doc.RootElement);
    }

    private static MbRecording ParseRecording(JsonElement r)
    {
        var credits = new List<MbCredit>();
        if (r.TryGetProperty("artist-credit", out var ac) && ac.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in ac.EnumerateArray())
            {
                var artist = c.TryGetProperty("artist", out var a) ? a : default;
                credits.Add(new MbCredit(
                    Str(artist, "id") ?? string.Empty,
                    Str(c, "name") ?? Str(artist, "name") ?? string.Empty,
                    Str(c, "joinphrase") ?? string.Empty));
            }
        }

        var releases = new List<MbRelease>();
        if (r.TryGetProperty("releases", out var rels) && rels.ValueKind == JsonValueKind.Array)
        {
            foreach (var rel in rels.EnumerateArray())
            {
                var g = rel.TryGetProperty("release-group", out var rg) ? rg : default;
                var secondary = g.ValueKind == JsonValueKind.Object && g.TryGetProperty("secondary-types", out var st) && st.ValueKind == JsonValueKind.Array
                    ? st.EnumerateArray().Select(x => x.GetString() ?? string.Empty).ToList()
                    : new List<string>();
                releases.Add(new MbRelease(
                    Str(rel, "id") ?? string.Empty,
                    Str(rel, "title") ?? string.Empty,
                    Str(rel, "status"),
                    Str(rel, "date"),
                    Str(g, "id"),
                    Str(g, "title"),
                    Str(g, "primary-type"),
                    secondary));
            }
        }

        var videos = new List<string>();
        if (r.TryGetProperty("relations", out var relations) && relations.ValueKind == JsonValueKind.Array)
        {
            foreach (var rel in relations.EnumerateArray())
            {
                if (string.Equals(Str(rel, "type"), "music video", StringComparison.OrdinalIgnoreCase)
                    && rel.TryGetProperty("recording", out var vr) && Str(vr, "id") is string vid)
                {
                    videos.Add(vid);
                }
            }
        }

        return new MbRecording(
            Str(r, "id") ?? string.Empty,
            Str(r, "title") ?? string.Empty,
            Str(r, "disambiguation") ?? string.Empty,
            r.TryGetProperty("video", out var v) && v.ValueKind == JsonValueKind.True,
            Str(r, "first-release-date"),
            r.TryGetProperty("score", out var s) && s.TryGetInt32(out var score) ? score : 0,
            credits,
            releases,
            Genres(r),
            videos);
    }

    private static List<MbGenre> Genres(JsonElement e)
    {
        var list = new List<MbGenre>();
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("genres", out var gs) && gs.ValueKind == JsonValueKind.Array)
        {
            foreach (var g in gs.EnumerateArray())
            {
                if (Str(g, "name") is string name && name.Length > 0)
                {
                    list.Add(new MbGenre(name, g.TryGetProperty("count", out var c) && c.TryGetInt32(out var n) ? n : 0));
                }
            }
        }

        return list;
    }

    private static string? Str(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
}
