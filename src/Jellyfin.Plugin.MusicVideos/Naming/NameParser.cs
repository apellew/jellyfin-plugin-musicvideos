using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.MusicVideos.Naming;

/// <summary>
/// Reads the artist, title and year of a music video from its folder and file name.
/// No network, no file access: it works on the path alone.
/// </summary>
/// <remarks>
/// Layouts understood, relative to the library folder:
/// <list type="bullet">
/// <item><c>Artist/Title.ext</c></item>
/// <item><c>Artist/Title/Title.ext</c> (the parent folder has the file's name)</item>
/// <item><c>Artist - Title.ext</c> directly in the library folder</item>
/// </list>
/// </remarks>
public static partial class NameParser
{
    // Trailing tags that say how the video was published, not what the song is.
    // Matched case-insensitively inside () or [] at the end of the title.
    private static readonly string[] NoiseTags =
    {
        "official video", "official music video", "official hd video", "official 4k video",
        "official video hd", "official lyric video", "official lyrics video", "lyric video", "lyrics video",
        "official audio", "official visualizer", "visualizer", "official clip", "videoclip", "video clip",
        "official", "music video", "video", "hd", "hq", "4k", "1080p", "720p", "uhd", "remastered video",
        "remastered in 4k", "remastered in hd", "explicit", "clean", "dirty", "clip officiel",
    };

    /// <summary>
    /// Parses a music video's path.
    /// </summary>
    /// <param name="path">The video file's full path.</param>
    /// <param name="libraryRoot">The library folder the file sits under, if known. Used to tell
    /// a file directly in the library (<c>Artist - Title.ext</c>) from one in an artist folder.</param>
    /// <param name="options">Parsing options.</param>
    /// <returns>What the names say. Empty fields mean the names don't say.</returns>
    public static ParsedName Parse(string path, string? libraryRoot, NameParserOptions? options = null)
    {
        options ??= new NameParserOptions();
        ArgumentException.ThrowIfNullOrEmpty(path);

        path = path.Normalize(NormalizationForm.FormC);
        var fileName = Path.GetFileNameWithoutExtension(path).Trim();
        var parent = Path.GetDirectoryName(path);

        // [mbid-<recording id>] in the file name, or in the video's own folder name.
        string? mbid = TakeMbid(ref fileName);
        var root = libraryRoot is null ? null : TrimSeparators(libraryRoot.Normalize(NormalizationForm.FormC));

        string? artistFolder = null;
        if (parent is not null && !IsSameFolder(parent, root))
        {
            var parentName = Path.GetFileName(TrimSeparators(parent));
            var parentMbid = TakeMbid(ref parentName);
            var grand = Path.GetDirectoryName(TrimSeparators(parent));
            if (IsTitleFolder(parentName, fileName) && grand is not null && !IsSameFolder(grand, root))
            {
                // Artist/Title/Title.ext
                artistFolder = Path.GetFileName(TrimSeparators(grand));
                mbid ??= parentMbid;
            }
            else
            {
                artistFolder = parentName;
            }
        }

        var title = fileName;
        string? artistText = artistFolder;

        if (artistText is null)
        {
            // Directly in the library: only "Artist - Title" says who the artist is.
            var dash = title.IndexOf(" - ", StringComparison.Ordinal);
            if (dash > 0)
            {
                artistText = title[..dash].Trim();
                title = title[(dash + 3)..].Trim();
            }
        }
        else
        {
            title = StripLeadingArtist(title, artistText);
        }

        int? year = null;
        var tags = new List<string>();
        title = CleanTitle(title, ref year, tags);

        // "Song (feat. X)" or "Song ft. X": the featured artists belong with the artists.
        string? featuredText = null;
        var feat = TitleFeatRegex().Match(title);
        if (feat.Success && feat.Index > 0)
        {
            featuredText = feat.Groups["who"].Value;
            title = title[..feat.Index].TrimEnd();
            title = CleanTitle(title, ref year, tags);
        }

        if (options.SplitCamelCase)
        {
            title = SplitCamelCase(title);
        }

        var artists = string.IsNullOrWhiteSpace(artistText)
            ? new List<string>()
            : SplitArtists(artistText, options.SplitAmpersand).ToList();
        if (featuredText is not null)
        {
            foreach (var name in SplitArtists("x feat. " + featuredText, false).Skip(1))
            {
                Add(artists, name);
            }
        }

        return new ParsedName(artists, string.IsNullOrWhiteSpace(title) ? null : title, year)
        {
            Tags = tags,
            RecordingMbid = mbid,
        };
    }

    /// <summary>
    /// Splits a collaboration into its artists, in order.
    /// <list type="bullet">
    /// <item><c> feat. </c>, <c> ft. </c> and <c> featuring </c> always split, and the featured part
    /// is a list: it splits on <c>, </c>, <c> &amp; </c> and <c> and </c> as well.</item>
    /// <item><c> vs. </c>, <c> vs </c> and <c> x </c> always split.</item>
    /// <item><c>, </c> splits, unless the name also has <c>&amp;</c> or <c>and</c>: then it reads
    /// as one act (<c>Earth, Wind &amp; Fire</c>).</item>
    /// <item><c> &amp; </c>, <c> and </c> and <c> with </c> split only when
    /// <paramref name="splitAmpersand"/> is set, because they are often one act's name
    /// (<c>Simon &amp; Garfunkel</c>).</item>
    /// </list>
    /// </summary>
    /// <param name="text">The artist text, such as a folder name.</param>
    /// <param name="splitAmpersand">Whether to split the main artist on <c>&amp;</c> and <c>and</c> too.</param>
    /// <returns>The artists.</returns>
    public static IReadOnlyList<string> SplitArtists(string text, bool splitAmpersand)
    {
        var result = new List<string>();
        var featParts = FeatSplitRegex().Split(text.Trim());

        // The main credit.
        foreach (var part in VersusSplitRegex().Split(featParts[0]))
        {
            var hasAnd = AmpersandSplitRegex().IsMatch(part);
            IEnumerable<string> pieces = hasAnd && !splitAmpersand ? new[] { part } : CommaSplitRegex().Split(part);
            if (splitAmpersand)
            {
                pieces = pieces.SelectMany(p => AmpersandSplitRegex().Split(p));
            }

            foreach (var piece in pieces)
            {
                Add(result, piece);
            }
        }

        // Featured artists: always a list.
        foreach (var featured in featParts.Skip(1))
        {
            foreach (var piece in VersusSplitRegex().Split(featured)
                .SelectMany(p => CommaSplitRegex().Split(p))
                .SelectMany(p => AmpersandSplitRegex().Split(p)))
            {
                Add(result, piece);
            }
        }

        return result;
    }

    private static void Add(List<string> result, string piece)
    {
        var name = piece.Trim().Trim(',', ')', ']').Trim();
        if (name.Length > 0 && !result.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            result.Add(name);
        }
    }

    /// <summary>
    /// Cleans a title: drops trailing publication tags such as <c>(Official Video)</c> or <c>[HD]</c>,
    /// and takes a bare <c>(1985)</c> or <c>[1985]</c> as the year. A trailing event such as
    /// <c> - Eurovision1974</c> is dropped too. Tags that change what the recording is, such as
    /// <c>(Live)</c>, <c>(Remix)</c> or a re-recording's <c> '06</c>, are kept.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="year">Set to the year if the title carries one.</param>
    /// <returns>The cleaned title.</returns>
    public static string CleanTitle(string title, ref int? year) => CleanTitle(title, ref year, null);

    /// <summary>
    /// Cleans a title as <see cref="CleanTitle(string, ref int?)"/> does, and collects the events
    /// dropped from it (<c>Eurovision 1974</c>) as tags.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="year">Set to the year if the title carries one.</param>
    /// <param name="tags">Receives the events, if not null.</param>
    /// <returns>The cleaned title.</returns>
    public static string CleanTitle(string title, ref int? year, List<string>? tags)
    {
        title = title.Replace('_', ' ');
        title = MultiSpaceRegex().Replace(title, " ").Trim();

        var changed = true;
        while (changed)
        {
            changed = false;

            var m = TrailingBracketRegex().Match(title);
            if (m.Success)
            {
                var inner = m.Groups["inner"].Value.Trim();
                if (YearOnlyRegex().IsMatch(inner) && m.Index > 0)
                {
                    year ??= int.Parse(inner, CultureInfo.InvariantCulture);
                    title = title[..m.Index].TrimEnd();
                    changed = true;
                    continue;
                }

                if (EventOnlyRegex().IsMatch(inner) && m.Index > 0)
                {
                    AddTag(tags, inner);
                    title = title[..m.Index].TrimEnd();
                    changed = true;
                    continue;
                }

                if (IsNoise(inner) && m.Index > 0)
                {
                    title = title[..m.Index].TrimEnd();
                    changed = true;
                    continue;
                }
            }

            var ev = TrailingEventRegex().Match(title);
            if (ev.Success && ev.Index > 0)
            {
                AddTag(tags, ev.Groups["event"].Value);
                title = title[..ev.Index].TrimEnd();
                changed = true;
            }
        }

        return title.Trim().TrimEnd('-').Trim();
    }

    /// <summary>
    /// Splits a run-together name such as <c>WalkingOnAir</c> into words. Only names with no
    /// spaces and at least two lower-to-upper changes are split, so <c>ABBA</c>, <c>TiK ToK</c>,
    /// <c>McFly</c> and <c>iPhone</c> are left alone.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <returns>The title, split if it was run together.</returns>
    public static string SplitCamelCase(string title)
    {
        if (title.Contains(' ', StringComparison.Ordinal))
        {
            return title;
        }

        var boundaries = CamelBoundaryRegex().Matches(title).Count;
        if (boundaries < 2)
        {
            return title;
        }

        return CamelBoundaryRegex().Replace(title, "$1 $2");
    }

    /// <summary>
    /// Drops a leading <c>Artist - </c> from a title when it repeats the artist folder, or one of
    /// the artists in it.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="artistText">The artist folder's name.</param>
    /// <returns>The title without the artist.</returns>
    public static string StripLeadingArtist(string title, string artistText)
    {
        var dash = title.IndexOf(" - ", StringComparison.Ordinal);
        if (dash <= 0)
        {
            return title;
        }

        var lead = Normalise(title[..dash]);
        var folder = Normalise(artistText);
        var first = SplitArtists(artistText, true).Select(Normalise).ToList();
        if (lead == folder || first.Contains(lead) || folder.StartsWith(lead + " ", StringComparison.Ordinal))
        {
            var rest = title[(dash + 3)..].Trim();
            return rest.Length > 0 ? rest : title;
        }

        return title;
    }

    /// <summary>
    /// Normalises a name for comparison: composed Unicode, no accents, lower case, <c>&amp;</c> as
    /// <c>and</c>, punctuation dropped and spaces collapsed.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The normalised text.</returns>
    public static string Normalise(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (c == '&')
            {
                sb.Append(" and ");
            }
            else if (char.IsLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
            }
            else if (char.IsWhiteSpace(c) || c == '/' || cat == UnicodeCategory.DashPunctuation)
            {
                sb.Append(' ');
            }

            // Other punctuation (apostrophes, dots, commas, brackets) is dropped.
        }

        return MultiSpaceRegex().Replace(sb.ToString(), " ").Trim();
    }

    private static void AddTag(List<string>? tags, string text)
    {
        if (tags is null)
        {
            return;
        }

        // "Eurovision1974" -> "Eurovision 1974"
        var tag = MultiSpaceRegex().Replace(LetterDigitRegex().Replace(text.Trim(), "$1 $2"), " ");
        if (tag.Length > 0 && !tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
        {
            tags.Add(tag);
        }
    }

    private static string? TakeMbid(ref string name)
    {
        var m = MbidRegex().Match(name);
        if (!m.Success)
        {
            return null;
        }

        name = MultiSpaceRegex().Replace(name.Remove(m.Index, m.Length), " ").Trim();
        return m.Groups["id"].Value.ToLowerInvariant();
    }

    private static bool IsNoise(string inner)
    {
        var n = Normalise(inner);
        return NoiseTags.Any(t => Normalise(t) == n);
    }

    /// <summary>
    /// Gets a value indicating whether a folder is the video's own folder (<c>Artist/Title/Title.ext</c>):
    /// its name is the file's title, once both are cleaned, so <c>Title/Title [1985].ext</c> and
    /// <c>Title [1985]/Title.ext</c> count too.
    /// </summary>
    private static bool IsTitleFolder(string? folder, string fileName)
    {
        if (folder is null)
        {
            return false;
        }

        if (Normalise(folder) == Normalise(fileName))
        {
            return true;
        }

        int? y1 = null, y2 = null;
        var a = Normalise(CleanTitle(folder, ref y1));
        var b = Normalise(CleanTitle(fileName, ref y2));
        return a.Length > 0 && (a == b || b.StartsWith(a + " ", StringComparison.Ordinal) && IsVersionSuffix(b[a.Length..]));
    }

    // "Title (Live)" in the folder "Title": a version of the same song.
    private static bool IsVersionSuffix(string rest)
        => rest.Trim().Split(' ').Length <= 3;

    private static bool IsSameFolder(string folder, string? root)
        => root is not null && string.Equals(TrimSeparators(folder), root, StringComparison.Ordinal);

    private static string TrimSeparators(string p) => p.TrimEnd('/', '\\');

    [GeneratedRegex(@"\s+(?:feat\.?|ft\.?|featuring)\s+|\s*\((?:feat\.?|ft\.?|featuring)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex FeatSplitRegex();

    [GeneratedRegex(@"\s*[\(\[]?\b(?:feat\.?|ft\.|featuring)\s+(?<who>[^\(\)\[\]]+?)[\)\]]?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex TitleFeatRegex();

    [GeneratedRegex(@"\s+(?:vs\.?|versus|x)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex VersusSplitRegex();

    [GeneratedRegex(@"\s*,\s+")]
    private static partial Regex CommaSplitRegex();

    [GeneratedRegex(@"\s+(?:&|and|with)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex AmpersandSplitRegex();

    [GeneratedRegex(@"\s*[\(\[](?<inner>[^\(\)\[\]]*)[\)\]]\s*$")]
    private static partial Regex TrailingBracketRegex();

    [GeneratedRegex(@"^(19|20)\d\d$")]
    private static partial Regex YearOnlyRegex();

    [GeneratedRegex(@"\s+-\s+(?<event>(?:Eurovision|ESC|Melodifestivalen|Sanremo|Junior Eurovision)\s*\d{0,4})\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingEventRegex();

    [GeneratedRegex(@"^(?:Eurovision|ESC|Melodifestivalen|Sanremo|Junior Eurovision)\s*\d{0,4}$", RegexOptions.IgnoreCase)]
    private static partial Regex EventOnlyRegex();

    [GeneratedRegex(@"(\p{L})(\d)")]
    private static partial Regex LetterDigitRegex();

    [GeneratedRegex(@"\s*\[mbid-(?<id>[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\]")]
    private static partial Regex MbidRegex();

    [GeneratedRegex(@"(\p{Ll})(\p{Lu})")]
    private static partial Regex CamelBoundaryRegex();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex MultiSpaceRegex();
}
