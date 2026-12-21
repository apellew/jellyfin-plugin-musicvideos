using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.MusicVideos.Configuration;
using Jellyfin.Plugin.MusicVideos.Naming;
using Jellyfin.Plugin.MusicVideos.Providers;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MusicVideos.Organise;

/// <summary>A user's data for one video, carried over a move.</summary>
/// <param name="UserId">The user.</param>
/// <param name="Played">Whether it was played.</param>
/// <param name="PlayCount">How many times.</param>
/// <param name="LastPlayedDate">When last.</param>
/// <param name="PlaybackPositionTicks">The resume point.</param>
/// <param name="IsFavorite">Whether it is a favourite.</param>
/// <param name="Rating">The user's rating.</param>
public record CarriedUserData(Guid UserId, bool Played, int PlayCount, DateTime? LastPlayedDate, long PlaybackPositionTicks, bool IsFavorite, double? Rating);

/// <summary>One video's move, with its companions and users' data, as kept in the undo file.</summary>
/// <param name="From">The video's old path.</param>
/// <param name="To">Its new path.</param>
/// <param name="LibraryRoot">Its library folder.</param>
/// <param name="Companions">The files and folders that moved with it.</param>
/// <param name="UserData">Each user's data for it.</param>
public record VideoMove(string From, string To, string LibraryRoot, IReadOnlyList<MovedPath> Companions, IReadOnlyList<CarriedUserData> UserData);

/// <summary>The last plan, for the settings page.</summary>
/// <param name="Created">When it was made.</param>
/// <param name="DryRun">True if nothing was moved.</param>
/// <param name="Steps">The steps.</param>
public record OrganisePlanFile(DateTime Created, bool DryRun, IReadOnlyList<OrganiseStep> Steps);

/// <summary>
/// Renames music videos to the naming convention, and undoes the last run. Used by the two
/// scheduled tasks.
/// </summary>
public class Organiser
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static readonly TimeSpan ScanWait = TimeSpan.FromMinutes(30);

    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IUserDataManager _userDataManager;
    private readonly ILogger<Organiser> _logger;
    private readonly string _dataDir;

    /// <summary>
    /// Initializes a new instance of the <see cref="Organiser"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="userDataManager">The user data manager.</param>
    /// <param name="paths">The server's paths.</param>
    /// <param name="logger">The logger.</param>
    public Organiser(ILibraryManager libraryManager, IUserManager userManager, IUserDataManager userDataManager, IApplicationPaths paths, ILogger<Organiser> logger)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
        _userDataManager = userDataManager;
        _logger = logger;
        _dataDir = Path.Combine(paths.DataPath, "music-video-metadata");
    }

    /// <summary>Gets the path of the last plan.</summary>
    public string PlanPath => Path.Combine(_dataDir, "organise-plan.json");

    private string UndoPath => Path.Combine(_dataDir, "organise-undo.json");

    /// <summary>
    /// Plans the renames and, unless it is a dry run, carries them out.
    /// </summary>
    /// <param name="progress">The progress.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task OrganiseAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        var items = MusicVideos();
        var byPath = items.ToDictionary(i => i.Path, StringComparer.Ordinal);
        var videos = items.Select(i => Describe(i, config)).OfType<OrganiseVideo>().ToList();
        var steps = OrganisePlanner.Plan(videos, config.Mode != MetadataMode.Manual, config.OrganiseIngestFailed, p => File.Exists(p) || Directory.Exists(p));
        var roots = videos.ToDictionary(v => v.Path, v => v.LibraryRoot, StringComparer.Ordinal);

        Directory.CreateDirectory(_dataDir);
        await File.WriteAllTextAsync(PlanPath, JsonSerializer.Serialize(new OrganisePlanFile(DateTime.UtcNow, config.OrganiseDryRun, steps), Json), cancellationToken).ConfigureAwait(false);
        foreach (var g in steps.GroupBy(s => s.Action))
        {
            _logger.LogInformation("Organise{DryRun}: {Count} {Action}", config.OrganiseDryRun ? " (dry run)" : string.Empty, g.Count(), g.Key);
        }

        foreach (var s in steps.Where(s => s.Action is not OrganiseAction.Keep))
        {
            _logger.LogInformation("Organise: {Action} {From} -> {To} ({Reason})", s.Action, s.From, s.To, s.Reason);
        }

        progress.Report(10);
        if (config.OrganiseDryRun)
        {
            progress.Report(100);
            return;
        }

        var moves = new List<VideoMove>();
        var todo = steps.Where(s => s.Action is OrganiseAction.Rename or OrganiseAction.IngestFailed).ToList();
        for (var n = 0; n < todo.Count; n++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var s = todo[n];
            var root = roots[s.From];
            try
            {
                var companions = FileMover.Companions(s.From, s.To, root);
                var userData = Snapshot(byPath[s.From]);
                FileMover.Move(s.From, s.To);
                var moved = new List<MovedPath>();
                foreach (var c in companions)
                {
                    try
                    {
                        FileMover.Move(c.From, c.To);
                        moved.Add(c);
                    }
                    catch (IOException ex)
                    {
                        _logger.LogWarning(ex, "Organise: left {Path} where it was", c.From);
                    }
                }

                FileMover.RemoveEmptyFolders(Path.GetDirectoryName(s.From)!, root);
                moves.Add(new VideoMove(s.From, s.To, root, moved, userData));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Organise: could not move {From}", s.From);
            }

            progress.Report(10 + (60.0 * (n + 1) / Math.Max(1, todo.Count)));
        }

        if (moves.Count == 0)
        {
            progress.Report(100);
            return;
        }

        await File.WriteAllTextAsync(UndoPath, JsonSerializer.Serialize(moves, Json), cancellationToken).ConfigureAwait(false);
        File.Copy(UndoPath, Path.Combine(_dataDir, $"organise-undo-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json"), true);
        _logger.LogInformation("Organise: moved {Count} videos; the undo file is {Path}", moves.Count, UndoPath);

        await RescanAndRestoreAsync(moves.Select(m => (m.To, m.UserData)), progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Moves everything in the last undo file back.
    /// </summary>
    /// <param name="progress">The progress.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task UndoAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (!File.Exists(UndoPath))
        {
            _logger.LogInformation("Organise undo: nothing to undo");
            return;
        }

        var moves = JsonSerializer.Deserialize<List<VideoMove>>(await File.ReadAllTextAsync(UndoPath, cancellationToken).ConfigureAwait(false)) ?? new List<VideoMove>();
        var byPath = MusicVideos().ToDictionary(i => i.Path, StringComparer.Ordinal);
        var restored = new List<(string Path, IReadOnlyList<CarriedUserData> Data)>();
        foreach (var m in moves.AsEnumerable().Reverse())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(m.To) || File.Exists(m.From))
            {
                _logger.LogWarning("Organise undo: skipped {To}: it has gone, or {From} is taken", m.To, m.From);
                continue;
            }

            try
            {
                // What users did since the move, or failing that what they had before it.
                var now = byPath.TryGetValue(m.To, out var item) ? Snapshot(item) : new List<CarriedUserData>();
                var data = now.Count > 0 ? now : m.UserData;
                FileMover.Move(m.To, m.From);
                foreach (var c in m.Companions.Reverse())
                {
                    if ((File.Exists(c.To) || Directory.Exists(c.To)) && !File.Exists(c.From) && !Directory.Exists(c.From))
                    {
                        FileMover.Move(c.To, c.From);
                    }
                }

                FileMover.RemoveEmptyFolders(Path.GetDirectoryName(m.To)!, m.LibraryRoot);
                restored.Add((m.From, data));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Organise undo: could not move {To} back", m.To);
            }
        }

        File.Move(UndoPath, UndoPath + $".undone-{DateTime.UtcNow:yyyyMMdd-HHmmss}");
        _logger.LogInformation("Organise undo: moved {Count} videos back", restored.Count);
        progress.Report(70);
        await RescanAndRestoreAsync(restored, progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Whether a year can go into a file name: it is the year in the current name, or this plugin set it
    /// from a MusicBrainz match (the plugin dates a year to 1 January). A year Jellyfin took from a file
    /// date would otherwise be written into the name for good.
    /// </summary>
    /// <param name="year">The video's year.</param>
    /// <param name="nameYear">The year in its current name.</param>
    /// <param name="matched">Whether it has a MusicBrainz match.</param>
    /// <param name="premiere">Its premiere date.</param>
    /// <returns>True if trusted.</returns>
    internal static bool YearIsTrusted(int? year, int? nameYear, bool matched, DateTime? premiere)
        => year is not null
            && (year == nameYear || (matched && premiere is DateTime p && p.Year == year && p.Month == 1 && p.Day == 1));

    /// <summary>
    /// The artists in the order the current name gives them, when it names the same ones: Jellyfin
    /// doesn't keep the order of an item's artists.
    /// </summary>
    /// <param name="artists">The item's artists.</param>
    /// <param name="named">The artists in its current name.</param>
    /// <returns>The artists to use.</returns>
    internal static IReadOnlyList<string> ArtistOrder(IReadOnlyList<string> artists, IReadOnlyList<string> named)
    {
        var a = new HashSet<string>(artists, StringComparer.OrdinalIgnoreCase);
        return a.Count == named.Count && named.All(a.Contains) ? named : artists;
    }

    private List<MusicVideo> MusicVideos()
    {
        return _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = new[] { BaseItemKind.MusicVideo },
            Recursive = true,
            IsVirtualItem = false,
        })
        .OfType<MusicVideo>()
        .Where(i => !string.IsNullOrEmpty(i.Path) && FileNameTitleFixer.IsEnabled(_libraryManager.GetLibraryOptions(i)))
        .GroupBy(i => i.Path, StringComparer.Ordinal)
        .Select(g => g.First())
        .ToList();
    }

    private OrganiseVideo? Describe(MusicVideo item, PluginConfiguration config)
    {
        var root = LibraryRoots.Find(_libraryManager, item.Path);
        if (root is null)
        {
            return null;
        }

        var parsed = NameParser.Parse(item.Path, root, new NameParserOptions { SplitAmpersand = config.SplitAmpersand, SplitCamelCase = config.SplitCamelCase });
        var matched = !string.IsNullOrEmpty(item.GetProviderId("MusicBrainzRecording"));
        return new OrganiseVideo(item.Path, root, item.Name, ArtistOrder(item.Artists ?? Array.Empty<string>(), parsed.Artists), item.ProductionYear, YearIsTrusted(item.ProductionYear, parsed.Year, matched, item.PremiereDate), matched)
        {
            EventTags = parsed.Tags,
        };
    }

    private List<CarriedUserData> Snapshot(BaseItem item)
    {
        var list = new List<CarriedUserData>();
        foreach (var user in _userManager.GetUsers())
        {
            var d = _userDataManager.GetUserData(user, item);
            if (d is not null && (d.Played || d.PlayCount > 0 || d.IsFavorite || d.PlaybackPositionTicks > 0 || d.Rating is not null))
            {
                list.Add(new CarriedUserData(user.Id, d.Played, d.PlayCount, d.LastPlayedDate, d.PlaybackPositionTicks, d.IsFavorite, d.Rating));
            }
        }

        return list;
    }

    private async Task RescanAndRestoreAsync(IEnumerable<(string Path, IReadOnlyList<CarriedUserData> Data)> moved, IProgress<double> progress, CancellationToken cancellationToken)
    {
        var pending = moved.Where(m => m.Data.Count > 0).ToList();

        // This only queues the library scan; wait for the moved videos to appear as new items.
        await _libraryManager.ValidateMediaLibrary(new Progress<double>(), cancellationToken).ConfigureAwait(false);
        var started = DateTime.UtcNow;
        var total = Math.Max(1, pending.Count);
        while (pending.Count > 0)
        {
            foreach (var m in pending.ToList())
            {
                if (_libraryManager.FindByPath(m.Path, false) is BaseItem item)
                {
                    Restore(item, m.Data, cancellationToken);
                    pending.Remove(m);
                }
            }

            progress.Report(70 + (30.0 * (total - pending.Count) / total));
            if (pending.Count == 0 || DateTime.UtcNow - started > ScanWait)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
        }

        foreach (var m in pending)
        {
            _logger.LogWarning("Organise: {Path} did not appear in the library in time; its users' data is in the undo file but was not carried over", m.Path);
        }

        progress.Report(100);
    }

    private void Restore(BaseItem item, IReadOnlyList<CarriedUserData> data, CancellationToken cancellationToken)
    {
        foreach (var c in data)
        {
            var user = _userManager.GetUserById(c.UserId);
            var d = user is null ? null : _userDataManager.GetUserData(user, item);
            if (user is null || d is null)
            {
                continue;
            }

            d.Played = c.Played;
            d.PlayCount = c.PlayCount;
            d.LastPlayedDate = c.LastPlayedDate;
            d.PlaybackPositionTicks = c.PlaybackPositionTicks;
            d.IsFavorite = c.IsFavorite;
            d.Rating = c.Rating;
            _userDataManager.SaveUserData(user, item, d, UserDataSaveReason.Import, cancellationToken);
        }
    }
}
