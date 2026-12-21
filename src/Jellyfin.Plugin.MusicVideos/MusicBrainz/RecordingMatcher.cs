using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.MusicVideos.Naming;

namespace Jellyfin.Plugin.MusicVideos.MusicBrainz;

/// <summary>What we know about a video before asking MusicBrainz.</summary>
/// <param name="Artists">The artists, in order.</param>
/// <param name="Title">The title, possibly with a version tag such as "(Live)".</param>
public sealed record MatchQuery(IReadOnlyList<string> Artists, string Title);

/// <summary>A search result with our score for it.</summary>
/// <param name="Recording">The recording.</param>
/// <param name="Score">Our score, 0–100.</param>
/// <param name="IsVariant">Whether it is a live, remix, demo or other version the query didn't ask for.</param>
public sealed record ScoredCandidate(MbRecording Recording, int Score, bool IsVariant);

/// <summary>The outcome of matching.</summary>
/// <param name="Best">The recording chosen.</param>
/// <param name="Score">Its score.</param>
/// <param name="Year">The song's first official release year, across all recordings of it.</param>
/// <param name="Album">The earliest official studio album it appears on, if any.</param>
/// <param name="Candidates">Every candidate, best first.</param>
public sealed record MatchResult(MbRecording Best, int Score, int? Year, MbRelease? Album, IReadOnlyList<ScoredCandidate> Candidates);

/// <summary>
/// Picks the MusicBrainz recording a music video is of, and the song's year and album.
/// Pure: no network. When nothing scores at least the threshold it returns null, so the
/// plugin fills nothing rather than guess.
/// </summary>
public static partial class RecordingMatcher
{
    private static readonly string[] VariantWords =
    {
        "live", "demo", "karaoke", "instrumental", "remix", "mix", "dub", "cappella", "acapella",
        "rehearsal", "mashup", "cover", "acoustic", "unplugged", "session", "rework", "reprise",
        "orchestral", "symphonic", "behind the scenes", "making of", "medley", "snippet",
    };

    /// <summary>
    /// Scores the candidates and picks the best.
    /// </summary>
    /// <param name="query">The artists and title from the names (or .nfo).</param>
    /// <param name="candidates">The search results.</param>
    /// <param name="threshold">The lowest score accepted (0–100).</param>
    /// <returns>The match, or null when nothing is good enough.</returns>
    public static MatchResult? Match(MatchQuery query, IReadOnlyList<MbRecording> candidates, int threshold)
    {
        var scored = Score(query, candidates);
        if (scored.Count == 0 || scored[0].Score < threshold)
        {
            return null;
        }

        var top = scored[0];
        var baseTitle = BaseTitle(top.Recording.Title);

        // Every recording of the same song, as good as the best: their releases date the song.
        var same = scored
            .Where(c => c.Score >= top.Score - 5 && !c.IsVariant && BaseTitle(c.Recording.Title) == baseTitle)
            .ToList();
        if (same.Count == 0)
        {
            same.Add(top);
        }

        var best = same
            .OrderBy(c => EarliestOfficial(c.Recording) ?? "9999")
            .ThenByDescending(c => c.Recording.Releases.Count)
            .First();

        var year = same
            .Select(c => EarliestOfficial(c.Recording) ?? c.Recording.FirstReleaseDate)
            .Select(YearOf)
            .Where(y => y.HasValue)
            .DefaultIfEmpty(null)
            .Min();

        var album = same
            .SelectMany(c => c.Recording.Releases)
            .Where(r => IsOfficial(r) && string.Equals(r.PrimaryType, "Album", StringComparison.OrdinalIgnoreCase)
                && r.SecondaryTypes.Count == 0 && !string.IsNullOrEmpty(r.Date))
            .OrderBy(r => r.Date, StringComparer.Ordinal)
            .FirstOrDefault();

        return new MatchResult(best.Recording, best.Score, year, album, scored);
    }

    /// <summary>
    /// Scores every candidate, best first.
    /// </summary>
    /// <param name="query">The query.</param>
    /// <param name="candidates">The candidates.</param>
    /// <returns>The scored candidates.</returns>
    public static IReadOnlyList<ScoredCandidate> Score(MatchQuery query, IReadOnlyList<MbRecording> candidates)
    {
        var queryBase = BaseTitle(query.Title);
        var queryWords = VariantsIn(query.Title);

        return candidates
            .Select(c =>
            {
                var titleScore = Similarity(queryBase, BaseTitle(c.Title));
                var artistScore = ArtistScore(query.Artists, c);
                var words = VariantsIn(c.Title + " " + c.Disambiguation);
                var unwanted = words.Except(queryWords).Any() || c.IsVideo;
                var missing = queryWords.Except(words).Any();
                var score = (int)Math.Round(100 * ((0.5 * titleScore) + (0.5 * artistScore)));
                if (unwanted)
                {
                    score -= 20;
                }

                if (missing)
                {
                    score -= 10;
                }

                return new ScoredCandidate(c, Math.Clamp(score, 0, 100), unwanted);
            })
            .OrderByDescending(c => c.Score)
            .ThenBy(c => EarliestOfficial(c.Recording) ?? "9999", StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// How well the credit matches our artists, 0–1. Every one of our artists must be credited
    /// (so "Queen, David Bowie" doesn't match Queen alone); an extra credited artist costs less.
    /// </summary>
    /// <param name="ours">Our artists.</param>
    /// <param name="candidate">The candidate.</param>
    /// <returns>The score.</returns>
    public static double ArtistScore(IReadOnlyList<string> ours, MbRecording candidate)
    {
        if (ours.Count == 0 || candidate.Credits.Count == 0)
        {
            return 0;
        }

        var theirs = candidate.Credits.Select(c => NameParser.Normalise(c.Name)).ToList();
        var oursN = ours.Select(NameParser.Normalise).ToList();

        if (NameParser.Normalise(string.Join(" ", ours)) == NameParser.Normalise(candidate.CreditText)
            || (ours.Count == 1 && oursN[0] == NameParser.Normalise(candidate.CreditText)))
        {
            return 1;
        }

        double NameMatch(string a, string b)
        {
            if (a == b)
            {
                return 1;
            }

            if (a.StartsWith(b + " ", StringComparison.Ordinal) || b.StartsWith(a + " ", StringComparison.Ordinal))
            {
                return 0.9;
            }

            return Similarity(a, b);
        }

        var perArtist = oursN.Select(o => theirs.Max(t => NameMatch(o, t))).ToList();
        var recall = perArtist.Average();
        var precision = theirs.Average(t => oursN.Max(o => NameMatch(o, t)));

        // One of ours may be a single act MusicBrainz credits as two ("Simon & Garfunkel").
        if (ours.Count == 1 && NameMatch(oursN[0], NameParser.Normalise(candidate.CreditText)) > recall)
        {
            return NameMatch(oursN[0], NameParser.Normalise(candidate.CreditText));
        }

        var score = (0.75 * recall) + (0.25 * precision);

        // One of ours not credited at all: this is someone else's recording of the song.
        return perArtist.Min() < 0.8 ? Math.Min(score, 0.5) : score;
    }

    /// <summary>The title without bracketed parts, normalised.</summary>
    /// <param name="title">The title.</param>
    /// <returns>The base title.</returns>
    public static string BaseTitle(string title)
        => NameParser.Normalise(BracketRegex().Replace(title, " "));

    /// <summary>Similarity of two normalised strings, 0–1, from their edit distance.</summary>
    /// <param name="a">One.</param>
    /// <param name="b">The other.</param>
    /// <returns>The similarity.</returns>
    public static double Similarity(string a, string b)
    {
        if (a == b)
        {
            return 1;
        }

        if (a.Length == 0 || b.Length == 0)
        {
            return 0;
        }

        var d = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            d[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            var prev = d[0];
            d[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var tmp = d[j];
                d[j] = Math.Min(Math.Min(d[j] + 1, d[j - 1] + 1), prev + (a[i - 1] == b[j - 1] ? 0 : 1));
                prev = tmp;
            }
        }

        return 1.0 - ((double)d[b.Length] / Math.Max(a.Length, b.Length));
    }

    /// <summary>The year of a MusicBrainz date.</summary>
    /// <param name="date">YYYY, YYYY-MM or YYYY-MM-DD.</param>
    /// <returns>The year, or null.</returns>
    public static int? YearOf(string? date)
        => date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var y) && y > 1800 ? y : null;

    private static string? EarliestOfficial(MbRecording r)
        => r.Releases.Where(x => IsOfficial(x) && !string.IsNullOrEmpty(x.Date))
            .Select(x => x.Date!)
            .OrderBy(x => x, StringComparer.Ordinal)
            .FirstOrDefault();

    private static bool IsOfficial(MbRelease r) => string.Equals(r.Status, "Official", StringComparison.OrdinalIgnoreCase);

    private static HashSet<string> VariantsIn(string text)
    {
        var n = " " + NameParser.Normalise(text) + " ";

        // Mixes that are the ordinary version of the song.
        foreach (var plain in new[] { " single mix ", " radio mix ", " album mix ", " original mix ", " 7 mix ", " single version ", " radio edit ", " single edit " })
        {
            n = n.Replace(plain, " ", StringComparison.Ordinal);
        }

        return VariantWords.Where(w => n.Contains(" " + w + " ", StringComparison.Ordinal))
            .Select(w => w == "acapella" ? "cappella" : w)
            .ToHashSet();
    }

    [GeneratedRegex(@"[\(\[][^\)\]]*[\)\]]")]
    private static partial Regex BracketRegex();
}
