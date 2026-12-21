using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.MusicVideos.Naming;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MusicVideos.Providers;

/// <summary>
/// Replaces a music video's title after a refresh, but only while the title is still exactly its
/// file name. Jellyfin names a music video after its file, and its NFO saver then writes that raw
/// name into the <c>.nfo</c>; the NFO reader runs before any fetcher, so a fetcher can't replace it
/// on a normal refresh. A title anyone has typed, in Jellyfin or in the <c>.nfo</c>, is never the
/// file name, so it is never touched. Locked items and locked titles are left alone, and it only
/// acts in libraries where this plugin is turned on as a metadata fetcher.
/// </summary>
public class FileNameTitleFixer : ICustomMetadataProvider<MusicVideo>
{
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<FileNameTitleFixer> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="FileNameTitleFixer"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="logger">The logger.</param>
    public FileNameTitleFixer(ILibraryManager libraryManager, ILogger<FileNameTitleFixer> logger)
    {
        _libraryManager = libraryManager;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => Plugin.PluginName + " (file-name titles)";

    /// <inheritdoc />
    public Task<ItemUpdateType> FetchAsync(MusicVideo item, MetadataRefreshOptions options, CancellationToken cancellationToken)
    {
        var matchedYear = !string.IsNullOrEmpty(item.Path) && MusicVideoMetadataProvider.MatchedYears.TryRemove(item.Path, out var y) ? y : (int?)null;
        if (string.IsNullOrEmpty(item.Path) || item.IsLocked || !IsEnabled(_libraryManager.GetLibraryOptions(item)))
        {
            return Task.FromResult(ItemUpdateType.None);
        }

        var config = Plugin.Instance?.Configuration ?? new Configuration.PluginConfiguration();
        var parsed = NameParser.Parse(
            item.Path,
            LibraryRoots.Find(_libraryManager, item.Path),
            new NameParserOptions { SplitAmpersand = config.SplitAmpersand, SplitCamelCase = config.SplitCamelCase });
        var update = ItemUpdateType.None;

        var title = item.LockedFields.Contains(MetadataField.Name) ? null : NewTitle(item.Name, item.Path, parsed.Title);
        if (title is not null)
        {
            _logger.LogDebug("Title of {Path}: {Old} -> {New}", item.Path, item.Name, title);
            item.Name = title;
            update |= ItemUpdateType.MetadataEdit;
        }

        var year = NewYear(item.ProductionYear, parsed.Year, matchedYear);
        if (year is int ny)
        {
            _logger.LogInformation("Year of {Path}: {Old} -> {New} (first release on MusicBrainz)", item.Path, item.ProductionYear, ny);
            item.ProductionYear = ny;
            item.PremiereDate = new DateTime(ny, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            update |= ItemUpdateType.MetadataEdit;
        }

        return Task.FromResult(update);
    }

    /// <summary>
    /// The year to set, or null to leave it: MusicBrainz's first-release year of a confident match,
    /// when it is earlier than the stored one and the file name carries no year. Jellyfin often fills
    /// a year from the file's date; a video really made years after its song would lose its year too,
    /// which is why a year in the name, or a locked item, always wins.
    /// </summary>
    /// <param name="current">The stored year.</param>
    /// <param name="nameYear">The year in the file name.</param>
    /// <param name="matchedYear">MusicBrainz's year, if this refresh matched.</param>
    /// <returns>The new year, or null.</returns>
    internal static int? NewYear(int? current, int? nameYear, int? matchedYear)
        => nameYear is null && matchedYear is int m && current is int c && m < c ? m : null;

    /// <summary>
    /// The title to set, or null to leave it: only when the current one is the raw file name and
    /// the cleaned one differs.
    /// </summary>
    /// <param name="current">The current title.</param>
    /// <param name="path">The video's path.</param>
    /// <param name="cleaned">The cleaned title from the names.</param>
    /// <returns>The new title, or null.</returns>
    internal static string? NewTitle(string? current, string path, string? cleaned)
    {
        if (string.IsNullOrWhiteSpace(cleaned) || !MusicVideoMetadataProvider.IsRawFileName(current, path))
        {
            return null;
        }

        return string.Equals(current, cleaned, StringComparison.Ordinal) ? null : cleaned;
    }

    /// <summary>
    /// Gets a value indicating whether this plugin is a metadata fetcher for music videos in the
    /// library.
    /// </summary>
    /// <param name="options">The library's options.</param>
    /// <returns>True if it is turned on.</returns>
    internal static bool IsEnabled(LibraryOptions? options)
        => options?.GetTypeOptions(nameof(MusicVideo))?.MetadataFetchers?
            .Contains(Plugin.PluginName, StringComparer.OrdinalIgnoreCase) == true;
}
