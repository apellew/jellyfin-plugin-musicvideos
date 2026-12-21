using System;
using System.IO;
using System.Linq;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.MusicVideos.Providers;

/// <summary>
/// Finds the library folder a file sits in.
/// </summary>
internal static class LibraryRoots
{
    /// <summary>
    /// Gets the deepest library location that contains <paramref name="path"/>, or null.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="path">The file's path.</param>
    /// <returns>The library folder, or null.</returns>
    public static string? Find(ILibraryManager libraryManager, string path)
    {
        return libraryManager.GetVirtualFolders()
            .SelectMany(f => f.Locations ?? Array.Empty<string>())
            .Select(l => l.TrimEnd('/', '\\'))
            .Where(l => path.StartsWith(l + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || path.StartsWith(l + "/", StringComparison.Ordinal))
            .OrderByDescending(l => l.Length)
            .FirstOrDefault();
    }
}
