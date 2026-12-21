using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Jellyfin.Plugin.MusicVideos.Organise;

/// <summary>What the organise task will do with one video.</summary>
public enum OrganiseAction
{
    /// <summary>Already named to the convention.</summary>
    Keep,

    /// <summary>Renamed to the convention.</summary>
    Rename,

    /// <summary>Moved to the "zz ingest-failed" folder for a person to sort out.</summary>
    IngestFailed,

    /// <summary>Left alone: it can't be named with confidence and the ingest-failed folder is off.</summary>
    Skip,

    /// <summary>Left alone: another file is already at the new path, or two videos would get the same one.</summary>
    Conflict,
}

/// <summary>A video as the planner sees it.</summary>
/// <param name="Path">The video's path.</param>
/// <param name="LibraryRoot">The library folder it is in.</param>
/// <param name="Title">Its title in Jellyfin.</param>
/// <param name="Artists">Its artists in Jellyfin.</param>
/// <param name="Year">Its year in Jellyfin.</param>
/// <param name="YearIsTrusted">True if the year came from the name or a MusicBrainz match, not a file date.</param>
/// <param name="Matched">True if it has a MusicBrainz recording id.</param>
public record OrganiseVideo(string Path, string LibraryRoot, string? Title, IReadOnlyList<string> Artists, int? Year, bool YearIsTrusted, bool Matched)
{
    /// <summary>Gets the event tags in its current name, such as "Eurovision 1974", kept in the new one.</summary>
    public IReadOnlyList<string> EventTags { get; init; } = Array.Empty<string>();
}

/// <summary>One step of the plan.</summary>
/// <param name="From">The video's current path.</param>
/// <param name="To">Its new path; the same as <paramref name="From"/> when it stays.</param>
/// <param name="Action">What happens to it.</param>
/// <param name="Reason">Why, for the plan shown to the user.</param>
public record OrganiseStep(string From, string To, OrganiseAction Action, string Reason);

/// <summary>
/// Works out the new name of each video: <c>Artist/Title/Title [year].ext</c> under its library
/// folder. It never touches the disk.
/// </summary>
public static class OrganisePlanner
{
    /// <summary>The folder, directly under the library folder, for videos that can't be named.</summary>
    public const string IngestFailedFolder = "zz ingest-failed";

    /// <summary>
    /// Plans every video.
    /// </summary>
    /// <param name="videos">The videos.</param>
    /// <param name="requireMatch">True in the online modes: a video with no MusicBrainz match can't be named with confidence.</param>
    /// <param name="useIngestFailed">True to move videos that can't be named to the ingest-failed folder.</param>
    /// <param name="exists">Whether a path already exists on disk.</param>
    /// <returns>One step per video, in path order.</returns>
    public static IReadOnlyList<OrganiseStep> Plan(IEnumerable<OrganiseVideo> videos, bool requireMatch, bool useIngestFailed, Func<string, bool> exists)
    {
        var steps = new List<OrganiseStep>();
        foreach (var v in videos.OrderBy(v => v.Path, StringComparer.Ordinal))
        {
            steps.Add(PlanOne(v, requireMatch, useIngestFailed));
        }

        // Two videos aiming at one path, or a path that is already taken by a file that isn't moving away.
        var moving = steps.Where(s => s.Action is OrganiseAction.Rename or OrganiseAction.IngestFailed).ToList();
        var leaving = new HashSet<string>(moving.Select(s => s.From), StringComparer.OrdinalIgnoreCase);
        var clashes = moving.GroupBy(s => s.To, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).SelectMany(g => g).ToHashSet();
        for (var i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            if (s.Action is not (OrganiseAction.Rename or OrganiseAction.IngestFailed))
            {
                continue;
            }

            var sameFile = string.Equals(s.From, s.To, StringComparison.OrdinalIgnoreCase);
            if (clashes.Contains(s))
            {
                steps[i] = s with { To = s.From, Action = OrganiseAction.Conflict, Reason = "another video would get the same name: " + s.To };
            }
            else if (!sameFile && exists(s.To) && !leaving.Contains(s.To))
            {
                steps[i] = s with { To = s.From, Action = OrganiseAction.Conflict, Reason = "a file is already there: " + s.To };
            }
        }

        return steps;
    }

    private static OrganiseStep PlanOne(OrganiseVideo v, bool requireMatch, bool useIngestFailed)
    {
        var root = v.LibraryRoot.TrimEnd('/', '\\');
        var relative = v.Path.Length > root.Length ? v.Path[(root.Length + 1)..] : Path.GetFileName(v.Path);
        var inFailed = relative.StartsWith(IngestFailedFolder + "/", StringComparison.Ordinal)
            || relative.StartsWith(IngestFailedFolder + "\\", StringComparison.Ordinal);

        string? why = null;
        if (v.Artists.Count == 0 || string.IsNullOrWhiteSpace(v.Title))
        {
            why = "no artist or title";
        }
        else if (requireMatch && !v.Matched)
        {
            why = "no MusicBrainz match";
        }

        if (why is not null)
        {
            if (!useIngestFailed || inFailed)
            {
                return new OrganiseStep(v.Path, v.Path, OrganiseAction.Skip, why);
            }

            return new OrganiseStep(v.Path, Join(root, IngestFailedFolder, relative), OrganiseAction.IngestFailed, why);
        }

        var to = Target(v, root);
        return string.Equals(to, v.Path, StringComparison.Ordinal)
            ? new OrganiseStep(v.Path, v.Path, OrganiseAction.Keep, "already named")
            : new OrganiseStep(v.Path, to, OrganiseAction.Rename, inFailed ? "now named; out of " + IngestFailedFolder : "renamed");
    }

    /// <summary>
    /// The conventional path of a video: <c>root/Artist/Title/Title (Event) [year].ext</c>.
    /// </summary>
    /// <param name="v">The video.</param>
    /// <param name="root">Its library folder.</param>
    /// <returns>The path.</returns>
    internal static string Target(OrganiseVideo v, string root)
    {
        var artist = SafeName(string.Join(", ", v.Artists));
        var title = SafeName(v.Title!);
        var file = title + string.Concat(v.EventTags.Select(t => $" ({SafeName(t)})"));
        if (v.Year is int y && v.YearIsTrusted)
        {
            file += $" [{y}]";
        }

        return Join(root, artist, title, file + Path.GetExtension(v.Path));
    }

    /// <summary>
    /// Makes a name safe for a file or folder on any system: no path separators or characters
    /// Windows refuses, and no leading or trailing dots or spaces.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>The safe name, never empty.</returns>
    internal static string SafeName(string name)
    {
        var sb = new StringBuilder(name.Length);
        var text = name.Normalize(NormalizationForm.FormC);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            switch (c)
            {
                case '/' or '\\' or '|':
                    sb.Append('-');
                    break;
                case ':':
                    // "Song: Part 2" reads as "Song - Part 2"; "D:Ream" as "D-Ream".
                    sb.Append(i + 1 < text.Length && text[i + 1] == ' ' ? " -" : "-");
                    break;
                case '"':
                    sb.Append('\'');
                    break;
                case '<' or '>' or '?' or '*':
                    break;
                default:
                    if (!char.IsControl(c))
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        var s = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
        return s.Length == 0 ? "_" : s;
    }

    private static string Join(string root, params string[] parts)
    {
        var sep = root.Contains('\\', StringComparison.Ordinal) && !root.Contains('/', StringComparison.Ordinal) ? '\\' : '/';
        return root + sep + string.Join(sep, parts.Select(p => p.Replace('\\', sep).Replace('/', sep)));
    }
}
