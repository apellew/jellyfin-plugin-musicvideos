using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Jellyfin.Plugin.MusicVideos.Organise;

/// <summary>One file or folder moved, for the undo file.</summary>
/// <param name="From">Where it was.</param>
/// <param name="To">Where it went.</param>
public record MovedPath(string From, string To);

/// <summary>
/// Moves a video with everything that belongs to it: files beside it that start with its name
/// (<c>Title.nfo</c>, <c>Title-poster.jpg</c>, <c>Title.en.srt</c>, a <c>Title.trickplay</c> folder),
/// and, when the video has a folder to itself, that folder's artwork (<c>poster.jpg</c>,
/// <c>fanart.jpg</c> and the like).
/// </summary>
public static class FileMover
{
    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".mpg", ".mpeg", ".ts", ".m2ts", ".mts", ".flv", ".ogv", ".3gp", ".vob", ".divx", ".xvid", ".iso",
    };

    private static readonly HashSet<string> FolderArt = new(StringComparer.OrdinalIgnoreCase)
    {
        "poster", "folder", "cover", "default", "movie", "fanart", "backdrop", "background", "art", "landscape", "thumb", "banner", "logo", "clearlogo", "clearart", "disc", "cdart", "discart",
    };

    /// <summary>Gets a value indicating whether a file name is a video.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for a video.</returns>
    public static bool IsVideo(string path) => VideoExtensions.Contains(Path.GetExtension(path));

    /// <summary>
    /// The files and folders that move with a video, and where each goes.
    /// </summary>
    /// <param name="from">The video's path.</param>
    /// <param name="to">Its new path.</param>
    /// <param name="libraryRoot">The library folder.</param>
    /// <returns>Each companion's old and new path.</returns>
    public static IReadOnlyList<MovedPath> Companions(string from, string to, string libraryRoot)
    {
        var dir = Path.GetDirectoryName(from)!;
        var newDir = Path.GetDirectoryName(to)!;
        var stem = Path.GetFileNameWithoutExtension(from);
        var newStem = Path.GetFileNameWithoutExtension(to);
        var result = new List<MovedPath>();
        if (!Directory.Exists(dir))
        {
            return result;
        }

        var entries = Directory.EnumerateFileSystemEntries(dir).ToList();

        // Another video here whose name starts with this one's ("Africa" and "Africa-Live") owns its own files.
        var longerStems = entries.Where(e => File.Exists(e) && IsVideo(e) && !string.Equals(e, from, StringComparison.Ordinal))
            .Select(Path.GetFileNameWithoutExtension)
            .Where(s => s!.Length > stem.Length && s.StartsWith(stem, StringComparison.Ordinal))
            .ToList();
        foreach (var e in entries)
        {
            var name = Path.GetFileName(e);
            if (string.Equals(e, from, StringComparison.Ordinal) || IsVideo(e)
                || longerStems.Any(s => name.StartsWith(s!, StringComparison.Ordinal)))
            {
                continue;
            }

            if (name.Length > stem.Length
                && name.StartsWith(stem, StringComparison.Ordinal)
                && name[stem.Length] is '.' or '-')
            {
                result.Add(new MovedPath(e, Path.Combine(newDir, newStem + name[stem.Length..])));
            }
        }

        // Folder artwork moves only when the video has the folder to itself, below an artist folder.
        var depth = Path.GetRelativePath(libraryRoot, dir).Split('/', '\\').Length;
        var videosHere = entries.Count(e => File.Exists(e) && IsVideo(e));
        if (depth >= 2 && videosHere == 1 && !string.Equals(dir, newDir, StringComparison.Ordinal))
        {
            foreach (var e in entries.Where(File.Exists))
            {
                if (FolderArt.Contains(Path.GetFileNameWithoutExtension(e)) && result.All(m => m.From != e))
                {
                    result.Add(new MovedPath(e, Path.Combine(newDir, Path.GetFileName(e))));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Moves a file or folder, creating the folder it goes into. A change of case alone goes through a
    /// temporary name, for file systems that ignore case.
    /// </summary>
    /// <param name="from">The old path.</param>
    /// <param name="to">The new path.</param>
    public static void Move(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        var isDir = Directory.Exists(from);
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
        {
            var temp = from + ".organise-" + Guid.NewGuid().ToString("N")[..8];
            MoveOne(from, temp, isDir);
            from = temp;
        }
        else if (File.Exists(to) || Directory.Exists(to))
        {
            throw new IOException("Already there: " + to);
        }

        MoveOne(from, to, isDir);
    }

    /// <summary>
    /// Removes the empty folders left behind, from <paramref name="dir"/> up to (not including) the
    /// library folder.
    /// </summary>
    /// <param name="dir">The folder a video left.</param>
    /// <param name="libraryRoot">The library folder.</param>
    public static void RemoveEmptyFolders(string dir, string libraryRoot)
    {
        var root = libraryRoot.TrimEnd('/', '\\');
        while (dir.Length > root.Length && dir.StartsWith(root, StringComparison.Ordinal) && Directory.Exists(dir)
            && !Directory.EnumerateFileSystemEntries(dir).Any())
        {
            Directory.Delete(dir);
            dir = Path.GetDirectoryName(dir)!;
        }
    }

    private static void MoveOne(string from, string to, bool isDir)
    {
        if (isDir)
        {
            Directory.Move(from, to);
        }
        else
        {
            File.Move(from, to);
        }
    }
}
